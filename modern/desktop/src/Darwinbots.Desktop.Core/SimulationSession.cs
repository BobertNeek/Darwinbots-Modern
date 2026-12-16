using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;

namespace Darwinbots.Desktop.Core;

public sealed class SimulationSession : IAsyncDisposable
{
    private readonly IEngineClient _engine;
    private readonly BlockingCollection<SessionCommand> _commands = new();
    private readonly Thread _worker;
    private bool _disposed;
    private volatile bool _deferSnapshotPublication;
    private readonly Stopwatch _performanceClock = Stopwatch.StartNew();
    private ulong? _lastPublishedTick;
    private EngineCapabilities? _computeCapabilities;
    private string? _capabilitiesBackend;
    private float[]? _pendingPlayerBotPointer;
    private float[]? _appliedPlayerBotPointer;

    public SimulationSession(IEngineClient engine)
    {
        _engine = engine;
        _worker = new Thread(ProcessCommands)
        {
            IsBackground = true,
            Name = "Darwinbots simulation",
        };
        _worker.Start();
    }

    public EngineSnapshot LatestSnapshot { get; private set; } = EngineSnapshot.Empty;

    public event Action<EngineSnapshot>? SnapshotPublished;

    public Task RefreshSnapshotAsync(CancellationToken cancellationToken = default) =>
        Enqueue(_ => { }, cancellationToken);

    public Task StepAsync(uint count = 1, CancellationToken cancellationToken = default) =>
        Enqueue(engine =>
        {
            ApplyPlayerBotPointer(engine);
            engine.Tick(count);
        }, cancellationToken, measureTicks: true);

    public Task SetPlayerBotTargetsAsync(OrganismKey? focus, IReadOnlyList<OrganismKey> highlights,
        CancellationToken cancellationToken = default)
    {
        var targets = highlights.ToArray();
        return Enqueue(engine => engine.SetPlayerBotTargets(focus, targets), cancellationToken);
    }

    public void SetPlayerBotPointer(float[]? position)
    {
        if (position is not null) ValidatePosition(position);
        Volatile.Write(ref _pendingPlayerBotPointer, position?.ToArray());
    }

    private void ApplyPlayerBotPointer(IEngineClient engine)
    {
        // Pointer motion can outpace the simulation worker. Apply its latest
        // position just before ticking, including a pending button release.
        var position = Volatile.Read(ref _pendingPlayerBotPointer);
        if (ReferenceEquals(_appliedPlayerBotPointer, position))
            return;
        engine.SetPlayerBotPointer(position);
        _appliedPlayerBotPointer = position;
    }

    public Task StepAsync(uint count, NativeRedrawCadence nativeRedraw, CancellationToken cancellationToken = default) =>
        Enqueue(engine =>
        {
            ApplyPlayerBotPointer(engine);
            engine.Tick(count, nativeRedraw);
        }, cancellationToken, measureTicks: true,
            viewportFrame: snapshot => DesktopControlRules.IsViewportFrameDue(nativeRedraw, snapshot));

    // The caller holds its advance gate across the tick, checkpoint and redraw.
    // Checkpoint logic can read LatestSnapshot before the rendered state is published.
    public async Task<(ulong Tick, ulong Advanced)> AdvanceWithNativeRedrawAsync(
        Func<Task<(ulong Tick, ulong Advanced)>> advance, Func<EngineSnapshot, bool>? frameIsDue = null,
        bool afterContinuousCycle = false)
    {
        ArgumentNullException.ThrowIfNull(advance);
        _deferSnapshotPublication = true;
        var previousTick = LatestSnapshot.Tick;
        try
        {
            var progress = await advance().ConfigureAwait(false);
            var snapshot = LatestSnapshot;
            var presentFrame = (!afterContinuousCycle || snapshot.Tick != previousTick)
                && (frameIsDue?.Invoke(snapshot) ?? true);
            var redrawNative = presentFrame && snapshot.NativeCycle.HasValue;
            await Enqueue(engine =>
            {
                if (redrawNative)
                    engine.RedrawNative(afterContinuousCycle);
            }, CancellationToken.None, completesNativeStep: true, viewportFrame: _ => presentFrame).ConfigureAwait(false);
            return progress;
        }
        finally { _deferSnapshotPublication = false; }
    }

    public Task StepRecordingDeathsAsync(
        uint count, Action<IReadOnlyList<DeathRecordSnapshot>> onCommitted, CancellationToken cancellationToken = default) =>
        StepRecordingDeathsAsync(count, 100, onCommitted, cancellationToken);

    public Task StepRecordingDeathsAsync(uint count, int weightPercent,
        Action<IReadOnlyList<DeathRecordSnapshot>> onCommitted, CancellationToken cancellationToken = default,
        NativeRedrawCadence? nativeRedraw = null) =>
        Enqueue(engine =>
        {
            ApplyPlayerBotPointer(engine);
            engine.TickRecordingDeaths(count, weightPercent, onCommitted, nativeRedraw);
        }, cancellationToken, measureTicks: true,
            viewportFrame: nativeRedraw is { } scheduled ? snapshot => DesktopControlRules.IsViewportFrameDue(scheduled, snapshot) : null);

    public Task StepRequiringNativeRepopulationSourceAsync(IReadOnlyList<ulong> cancelledLineages, int weightPercent,
        Action<IReadOnlyList<DeathRecordSnapshot>>? onCommitted, CancellationToken cancellationToken = default,
        NativeRedrawCadence? nativeRedraw = null) =>
        Enqueue(engine =>
        {
            ApplyPlayerBotPointer(engine);
            if (onCommitted is null)
                engine.Tick(1, requireNativeRepopulationSource: true, cancelledLineages, nativeRedraw);
            else
                engine.TickRecordingDeaths(1, weightPercent, cancelledLineages, onCommitted, nativeRedraw);
        }, cancellationToken, measureTicks: true,
            viewportFrame: nativeRedraw is { } scheduled ? snapshot => DesktopControlRules.IsViewportFrameDue(scheduled, snapshot) : null);

    public Task StepRecordingGraphsAsync(uint count, Action<IReadOnlyList<NativeGraphRecordingSample>> onCommitted,
        bool requireNativeRepopulationSource = false, IReadOnlyList<ulong>? cancelledLineages = null,
        CancellationToken cancellationToken = default, int weightPercent = 100,
        Action<IReadOnlyList<DeathRecordSnapshot>>? onDeathsCommitted = null,
        NativeRedrawCadence? nativeRedraw = null)
    {
        ArgumentNullException.ThrowIfNull(onCommitted);
        var cancellations = cancelledLineages?.ToArray() ?? [];
        return Enqueue(engine =>
        {
            ApplyPlayerBotPointer(engine);
            engine.TickRecordingGraphs(count, onCommitted, requireNativeRepopulationSource, cancellations, weightPercent, onDeathsCommitted, nativeRedraw);
        }, cancellationToken, measureTicks: true,
            viewportFrame: nativeRedraw is { } scheduled ? snapshot => DesktopControlRules.IsViewportFrameDue(scheduled, snapshot) : null);
    }

    public async Task<NativeGraphRecordingSample?> ReadNativeGraphSampleAsync(CancellationToken cancellationToken = default)
    {
        NativeGraphRecordingSample? sample = null;
        await Enqueue(engine => sample = engine.ReadNativeGraphSample(), cancellationToken, publishSnapshot: false)
            .ConfigureAwait(false);
        return sample;
    }

    public async Task<NativeGraphRecordingSample?> ReadNativeGraphResetSampleAsync(CancellationToken cancellationToken = default)
    {
        NativeGraphRecordingSample? sample = null;
        await Enqueue(engine => sample = engine.ReadNativeGraphResetSample(), cancellationToken, publishSnapshot: false)
            .ConfigureAwait(false);
        return sample;
    }

    public async Task<NativeGraphRecordingSample?> FeedNativeGraphSampleAsync(GraphSamplingSettings settings,
        bool dueOnly = false, CancellationToken cancellationToken = default)
    {
        NativeGraphRecordingSample? sample = null;
        await Enqueue(engine => sample = engine.FeedNativeGraphSample(settings, dueOnly), cancellationToken, publishSnapshot: false)
            .ConfigureAwait(false);
        return sample;
    }

    public Task StepRecordingDeathsAsync(uint count,
        Action<IReadOnlyList<DeathRecordSnapshot>> onCommitted, NativeRedrawCadence nativeRedraw,
        CancellationToken cancellationToken = default) =>
        Enqueue(engine =>
        {
            ApplyPlayerBotPointer(engine);
            engine.TickRecordingDeaths(count, onCommitted, nativeRedraw);
        }, cancellationToken, measureTicks: true,
            viewportFrame: snapshot => DesktopControlRules.IsViewportFrameDue(nativeRedraw, snapshot));

    public async Task<IReadOnlyList<NativeConsoleActivationFrame>> StepWatchingNativeConsolesAsync(
        IReadOnlyList<OrganismKey> focuses, bool requireNativeRepopulationSource, IReadOnlyList<ulong> cancelledLineages,
        CancellationToken cancellationToken = default,
        int weightPercent = 100, Action<IReadOnlyList<DeathRecordSnapshot>>? onDeathsCommitted = null,
        Action<IReadOnlyList<NativeGraphRecordingSample>>? onGraphSamplesCommitted = null,
        NativeRedrawCadence? nativeRedraw = null)
    {
        IReadOnlyList<NativeConsoleActivationFrame> reports = [];
        await Enqueue(engine =>
        {
            ApplyPlayerBotPointer(engine);
            reports = engine.TickWatchingNativeConsoles(focuses, requireNativeRepopulationSource, cancelledLineages,
                weightPercent, onDeathsCommitted, onGraphSamplesCommitted, nativeRedraw);
        }, cancellationToken, measureTicks: true,
            viewportFrame: nativeRedraw is { } scheduled ? snapshot => DesktopControlRules.IsViewportFrameDue(scheduled, snapshot) : null)
            .ConfigureAwait(false);
        return reports;
    }

    public async Task<OrganismKey?> FindBestRobotAsync(bool energyWeighting, CancellationToken cancellationToken = default)
        => await FindBestRobotAsync(energyWeighting ? 100 : 0, cancellationToken).ConfigureAwait(false);

    public async Task<OrganismKey?> FindBestRobotAsync(int weightPercent, CancellationToken cancellationToken = default)
    {
        OrganismKey? result = null;
        await Enqueue(engine => result = engine.FindBestRobot(weightPercent), cancellationToken).ConfigureAwait(false);
        return result;
    }
    public async Task<RobotSelectionResult> SelectBestRobotAsync(int fallbackWeight, CancellationToken cancellationToken = default)
    {
        RobotSelectionResult result = new(null, false);
        await Enqueue(engine => result = engine.SelectBestRobot(fallbackWeight), cancellationToken).ConfigureAwait(false);
        return result;
    }

    public Task UpdateRecognitionFudgingAsync(int mode, CancellationToken cancellationToken = default) =>
        Enqueue(engine => engine.UpdateRecognitionFudging(mode), cancellationToken);

    public Task UpdateDisqualificationRulesAsync(int level, CancellationToken cancellationToken = default) =>
        Enqueue(engine => engine.UpdateDisqualificationRules(level), cancellationToken);

    public Task UpdateMainRulesAsync(GlobalMainSettings settings, CancellationToken cancellationToken = default) =>
        Enqueue(engine => engine.UpdateMainRules(settings), cancellationToken);

    public Task UpdateAdvancedMutationSettingsAsync(GlobalAdvancedMutationSettings settings, GlobalMainSettings main,
        CancellationToken cancellationToken = default) =>
        Enqueue(engine => engine.UpdateAdvancedMutationSettings(settings, main), cancellationToken);

    public Task UpdateCostSettingsAsync(GlobalSimulationCostSettings settings, CancellationToken cancellationToken = default) =>
        Enqueue(engine => engine.UpdateCostSettings(settings), cancellationToken);

    public Task SetGlobalCostMultiplierAsync(double multiplier, CancellationToken cancellationToken = default) =>
        Enqueue(engine =>
        {
            var configuration = engine.ReadConfiguration()
                ?? throw new InvalidOperationException("The simulation's current costs are unavailable.");
            engine.UpdateCostSettings(configuration.Costs with { GlobalMultiplier = multiplier });
        }, cancellationToken);

    public Task UpdateCostSettingsAsync(GlobalSimulationCostSettings? settings, Db2CostPreset? preset,
        CancellationToken cancellationToken = default) =>
        Enqueue(engine => engine.UpdateCostSettings(settings, preset), cancellationToken);

    public async Task<DnaImportReport> ImportDnaAsync(
        string dna,
        float[]? position = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dna);
        DnaImportReport? report = null;
        await Enqueue(engine => report = engine.ImportDna(dna, position), cancellationToken).ConfigureAwait(false);
        return report ?? DnaImportReport.Compatible;
    }

    public async Task<int> ImportOrganismAsync(
        ReadOnlyMemory<byte> payload,
        CancellationToken cancellationToken = default)
    {
        if (payload.IsEmpty) throw new ArgumentException("Organism interchange payload is empty.", nameof(payload));
        var imported = 0;
        await Enqueue(engine => imported = engine.ImportOrganism(payload), cancellationToken).ConfigureAwait(false);
        return imported;
    }

    public async Task<DnaImportReport> ImportSpeciesAsync(SpeciesImport species, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(species);
        species.Validate();
        DnaImportReport? report = null;
        await Enqueue(engine => report = engine.ImportSpecies(species), cancellationToken).ConfigureAwait(false);
        return report ?? DnaImportReport.Compatible;
    }

    public async Task<IReadOnlyList<DnaImportReport>> ImportSpeciesBatchAsync(
        IReadOnlyList<SpeciesImport> species, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(species);
        var requested = species.ToArray();
        if (requested.Length == 0) return [];
        IReadOnlyList<DnaImportReport> reports = [];
        await Enqueue(engine => reports = engine.ImportSpeciesBatch(requested), cancellationToken).ConfigureAwait(false);
        return reports;
    }

    public async Task<DnaImportReport> InsertSpeciesAtAsync(
        SpeciesImport species,
        float[] position,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(species);
        species.Validate();
        ValidatePosition(position);
        DnaImportReport? report = null;
        float[] requestedPosition = [.. position];
        await Enqueue(engine => report = engine.InsertSpeciesAt(species, requestedPosition), cancellationToken)
            .ConfigureAwait(false);
        return report ?? DnaImportReport.Compatible;
    }

    public Task RemoveAsync(uint slot, uint generation, CancellationToken cancellationToken = default) =>
        Enqueue(engine => engine.Remove(slot, generation), cancellationToken);

    public Task RemoveManyAsync(IReadOnlyList<OrganismKey> organisms, CancellationToken cancellationToken = default) =>
        RemoveManyAsync(organisms, false, cancellationToken);

    public Task RemoveManyAsync(IReadOnlyList<OrganismKey> organisms, bool suppressDeathPoffs, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(organisms);
        if (organisms.Count == 0)
            throw new ArgumentException("At least one organism is required.", nameof(organisms));
        OrganismKey[] stableOrganisms = [.. organisms];
        return Enqueue(engine => engine.RemoveMany(stableOrganisms, suppressDeathPoffs), cancellationToken);
    }

    public async Task<(EngineSnapshot Snapshot, IReadOnlyDictionary<OrganismKey, string> Dna)> RemoveWithDnaAsync(
        IReadOnlyList<OrganismKey> organisms,
        bool suppressDeathPoffs,
        bool excludeVegetables,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(organisms);
        if (organisms.Count == 0)
            throw new ArgumentException("At least one organism is required.", nameof(organisms));
        var stableKeys = organisms.ToArray();
        var snapshot = EngineSnapshot.Empty;
        var dna = new Dictionary<OrganismKey, string>();
        await Enqueue(engine =>
        {
            // Read the still-live state and remove it at one session boundary.
            snapshot = engine.Snapshot();
            dna = CaptureSelectedDna(engine, snapshot, stableKeys, excludeVegetables);
            RemoveSelected(engine, stableKeys, suppressDeathPoffs);
        }, cancellationToken).ConfigureAwait(false);
        return (snapshot, dna);
    }

    public async Task<IReadOnlyList<DeathRecordSnapshot>> RemoveRecordingDeathsAsync(
        IReadOnlyList<OrganismKey> organisms, bool suppressDeathPoffs, bool excludeVegetables,
        int weightPercent, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(organisms);
        if (organisms.Count == 0)
            throw new ArgumentException("At least one organism is required.", nameof(organisms));
        var stableKeys = organisms.ToArray();
        IReadOnlyList<DeathRecordSnapshot> records = [];
        await Enqueue(engine =>
        {
            if (engine.RemoveRecordingDeaths(stableKeys, suppressDeathPoffs, excludeVegetables, weightPercent) is { } native)
            {
                records = native;
                return;
            }
            var snapshot = engine.Snapshot();
            var dna = CaptureSelectedDna(engine, snapshot, stableKeys, excludeVegetables);
            records = Db2GenomeRecordFile.ProjectLiving(snapshot, dna).ToArray();
            RemoveSelected(engine, stableKeys, suppressDeathPoffs);
        }, cancellationToken).ConfigureAwait(false);
        return records;
    }

    private static Dictionary<OrganismKey, string> CaptureSelectedDna(IEngineClient engine, EngineSnapshot snapshot,
        IReadOnlyList<OrganismKey> keys, bool excludeVegetables)
    {
        var dna = new Dictionary<OrganismKey, string>();
        foreach (var key in keys)
        {
            var robot = snapshot.Organisms.FirstOrDefault(value => value.Slot == key.Slot && value.Generation == key.Generation)
                ?? throw new InvalidDataException("A selected robot is no longer available.");
            if (robot.DnaLength == 1 || (excludeVegetables && robot.Vegetable)) continue;
            var source = engine.ExportDna(key.Slot, key.Generation);
            if (!string.IsNullOrWhiteSpace(source)) dna[key] = source;
        }
        return dna;
    }

    private static void RemoveSelected(IEngineClient engine, OrganismKey[] keys, bool suppressDeathPoffs)
    {
        if (keys.Length == 1 && !suppressDeathPoffs)
            engine.Remove(keys[0].Slot, keys[0].Generation);
        else
            engine.RemoveMany(keys, suppressDeathPoffs);
    }

    public Task SetDeathPoffsEnabledAsync(bool enabled, CancellationToken cancellationToken = default) =>
        Enqueue(engine => engine.SetDeathPoffsEnabled(enabled), cancellationToken);

    public async Task<(EngineSnapshot Snapshot, IReadOnlyDictionary<OrganismKey, string> Dna)> CaptureLivingGenomeRecordsAsync(
        CancellationToken cancellationToken = default)
    {
        var snapshot = EngineSnapshot.Empty;
        var dna = new Dictionary<OrganismKey, string>();
        await Enqueue(engine =>
        {
            snapshot = engine.Snapshot();
            foreach (var robot in snapshot.Organisms)
                dna[new OrganismKey(robot.Slot, robot.Generation)] = engine.ExportDna(robot.Slot, robot.Generation);
        }, cancellationToken).ConfigureAwait(false);
        return (snapshot, dna);
    }

    public async Task<GenomeRecordCapture> CaptureLivingSnpAsync(int weightPercent, CancellationToken cancellationToken = default)
    {
        GenomeRecordCapture capture = new(0, []);
        await Enqueue(engine =>
        {
            if (engine.CaptureLivingSnp(weightPercent) is { } native)
            {
                capture = native;
                return;
            }
            var snapshot = engine.Snapshot();
            var dna = new Dictionary<OrganismKey, string>();
            foreach (var robot in snapshot.Organisms)
            {
                if (robot.DnaLength == 1) continue;
                dna[new OrganismKey(robot.Slot, robot.Generation)] = engine.ExportDna(robot.Slot, robot.Generation);
            }
            capture = new(snapshot.Tick, Db2GenomeRecordFile.ProjectLiving(snapshot, dna).ToArray());
        }, cancellationToken).ConfigureAwait(false);
        return capture;
    }

    public Task MoveAsync(uint slot, uint generation, float[] position, CancellationToken cancellationToken = default) =>
        Enqueue(engine => engine.Move(slot, generation, position), cancellationToken);

    public Task DragHighlightedRobotsAsync(HighlightedRobotDrag drag) =>
        Enqueue(engine => engine.DragHighlightedRobots(drag), CancellationToken.None);

    public async Task<OrganismKey> CloneAsync(uint slot, uint generation, float[] position, CancellationToken cancellationToken = default)
    {
        OrganismKey? result = null;
        await Enqueue(engine => result = engine.CloneOrganism(slot, generation, position), cancellationToken).ConfigureAwait(false);
        return result ?? throw new InvalidDataException("Engine returned no clone ID.");
    }

    public async Task<OrganismKey> CloneWithDnaAsync(
        uint slot,
        uint generation,
        float[] position,
        string dna,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dna);
        OrganismKey? result = null;
        await Enqueue(engine => result = engine.CloneOrganismWithDna(slot, generation, position, dna), cancellationToken)
            .ConfigureAwait(false);
        return result ?? throw new InvalidDataException("Engine returned no clone ID.");
    }

    public Task ReplaceDnaAsync(uint slot, uint generation, string dna, CancellationToken cancellationToken = default) =>
        Enqueue(engine => engine.ReplaceDna(slot, generation, dna), cancellationToken);

    public async Task<int> TagOrganismsByNameAsync(
        string founderName, string tag, CancellationToken cancellationToken = default)
    {
        var count = 0;
        await Enqueue(engine => count = engine.TagOrganismsByName(founderName, tag), cancellationToken)
            .ConfigureAwait(false);
        return count;
    }

    public async Task<string> ReadRobotTagAsync(OrganismKey focus, CancellationToken cancellationToken = default)
    {
        string? description = null;
        await Enqueue(engine => description = engine.ReadRobotTag(focus), cancellationToken,
            publishSnapshot: false).ConfigureAwait(false);
        return description ?? throw new InvalidDataException("Engine returned no robot description.");
    }

    public async Task<string> SetRobotTagAsync(OrganismKey focus, string tag, CancellationToken cancellationToken = default)
    {
        string? description = null;
        await Enqueue(engine => description = engine.SetRobotTag(focus, tag), cancellationToken).ConfigureAwait(false);
        return description ?? throw new InvalidDataException("Engine returned no robot description.");
    }

    public async Task<bool> RenameRobotFounderAsync(OrganismKey robot, string name,
        CancellationToken cancellationToken = default)
    {
        var renamed = false;
        await Enqueue(engine => renamed = engine.RenameRobotFounder(robot.Slot, robot.Generation, name), cancellationToken)
            .ConfigureAwait(false);
        return renamed;
    }

    public async Task<string> ExportDnaAsync(uint slot, uint generation, CancellationToken cancellationToken = default)
    {
        string? result = null;
        await Enqueue(engine => result = engine.ExportDna(slot, generation), cancellationToken).ConfigureAwait(false);
        return result ?? throw new InvalidDataException("Engine returned no DNA.");
    }

    public async Task<string> ReadRobotDnaAsync(OrganismKey focus, uint? markerPosition = null,
        CancellationToken cancellationToken = default)
    {
        string? result = null;
        await Enqueue(engine => result = engine.ReadRobotDna(focus.Slot, focus.Generation, markerPosition),
            cancellationToken, publishSnapshot: false).ConfigureAwait(false);
        return result ?? throw new InvalidDataException("Engine returned no Robot Info DNA.");
    }

    public async Task<DnaParentComparison> CompareLiveParentDnaAsync(DnaCellIdentity cell,
        CancellationToken cancellationToken = default)
    {
        DnaParentComparison? result = null;
        await Enqueue(engine => result = engine.CompareLiveParentDna(cell), cancellationToken, publishSnapshot: false)
            .ConfigureAwait(false);
        return result ?? throw new InvalidDataException("The engine returned no parent DNA comparison.");
    }

    public Task<Db2RobotFile> ExportRobotFileAsync(uint slot, uint generation, CancellationToken cancellationToken = default) =>
        ExportRobotFileAsync(slot, generation, originalFileFormat: false, cancellationToken);

    public Task<Db2RobotFile> ExportOriginalRobotFileAsync(uint slot, uint generation, CancellationToken cancellationToken = default) =>
        ExportRobotFileAsync(slot, generation, originalFileFormat: true, cancellationToken);

    private async Task<Db2RobotFile> ExportRobotFileAsync(
        uint slot, uint generation, bool originalFileFormat, CancellationToken cancellationToken)
    {
        Db2RobotFile? result = null;
        await Enqueue(engine =>
        {
            var dna = originalFileFormat
                ? engine.ExportOriginalDnaFile(slot, generation)
                : engine.ExportDna(slot, generation);
            var robot = engine.Snapshot().Organisms.SingleOrDefault(value => value.Slot == slot && value.Generation == generation)
                ?? throw new InvalidDataException("The selected robot is no longer available.");
            result = new Db2RobotFile(dna, robot.MutationProfile);
        }, cancellationToken).ConfigureAwait(false);
        return result ?? throw new InvalidDataException("Engine returned no robot DNA file.");
    }

    public async Task<string> ExportSpeciesTemplateDnaAsync(uint species, CancellationToken cancellationToken = default)
    {
        string? result = null;
        await Enqueue(engine => result = engine.ExportSpeciesTemplateDna(species), cancellationToken).ConfigureAwait(false);
        return result ?? throw new InvalidDataException("Engine returned no startup species DNA.");
    }

    public async Task<IReadOnlyList<OrganismKey>> ListLegacyOrganismGroupAsync(OrganismKey seed)
    {
        IReadOnlyList<OrganismKey> members = [];
        await Enqueue(engine => members = engine.ListLegacyOrganismGroup(seed), CancellationToken.None)
            .ConfigureAwait(false);
        return members;
    }

    public async Task<byte[]> ExportOrganismGroupAsync(IReadOnlyList<OrganismKey> organisms, CancellationToken cancellationToken = default)
    {
        var captured = organisms.ToArray();
        byte[]? bytes = null;
        await Enqueue(engine => bytes = engine.ExportOrganismGroup(captured), cancellationToken).ConfigureAwait(false);
        return bytes ?? throw new InvalidDataException("Engine returned no organism group.");
    }

    public async Task<OrganismKey> ReproduceAsync(
        uint firstSlot, uint firstGeneration, uint? secondSlot, uint? secondGeneration,
        float[] position, CancellationToken cancellationToken = default)
    {
        OrganismKey? result = null;
        await Enqueue(engine => result = engine.Reproduce(firstSlot, firstGeneration, secondSlot, secondGeneration, position), cancellationToken).ConfigureAwait(false);
        return result ?? throw new InvalidDataException("Engine returned no child ID.");
    }

    public async Task<OrganismKey> ReproduceAsync(
        ManualReproductionRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        request.Validate();
        OrganismKey? result = null;
        await Enqueue(engine => result = engine.Reproduce(request), cancellationToken).ConfigureAwait(false);
        return result ?? throw new InvalidDataException("Engine returned no child ID.");
    }

    public async Task<OrganismKey?> ReproduceNativeRobotInfoAsync(OrganismKey parent)
    {
        OrganismKey? child = null;
        // The engine command applies the original same-cycle redraw.
        await Enqueue(engine => child = engine.ReproduceNativeRobotInfo(parent), CancellationToken.None)
            .ConfigureAwait(false);
        return child;
    }

    public Task SwitchBackendAsync(string backend, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(backend);
        return Enqueue(engine =>
        {
            engine.SwitchBackend(backend);
            _capabilitiesBackend = null;
        }, cancellationToken);
    }

    public Task SetGpuTurboModeAsync(bool enabled, CancellationToken cancellationToken = default) =>
        Enqueue(engine =>
        {
            engine.SetGpuTurboMode(enabled);
            _capabilitiesBackend = null;
        }, cancellationToken);

    public Task<OrganismKey?[]> SwitchTurboAndTrackAsync(bool enabled, IReadOnlyList<OrganismKey> track,
        CancellationToken cancellationToken = default)
    {
        var keys = track.ToArray();
        return EnqueueValue(engine =>
        {
            var translated = engine.SetGpuTurboModeAndTrack(enabled, keys);
            _capabilitiesBackend = null;
            return translated;
        }, cancellationToken);
    }

    public Task AddObstacleAsync(ObstacleSnapshot obstacle, CancellationToken cancellationToken = default) =>
        Enqueue(engine => engine.AddObstacle(obstacle), cancellationToken);

    public Task<uint> AddBiomeZoneAsync(BiomeZoneSnapshot zone, CancellationToken cancellationToken = default) =>
        EnqueueValue(engine => engine.AddBiomeZone(zone), cancellationToken);

    public Task<bool> RemoveBiomeZoneAsync(uint id, CancellationToken cancellationToken = default) =>
        EnqueueValue(engine => engine.RemoveBiomeZone(id), cancellationToken);

    public Task ClearBiomeZonesAsync(CancellationToken cancellationToken = default) =>
        Enqueue(engine => engine.ClearBiomeZones(), cancellationToken);

    public Task<int> ApplyMutagenBrushAsync(float[] center, float radius, uint intensity = 2, CancellationToken cancellationToken = default) =>
        EnqueueValue(engine => engine.ApplyMutagenBrush(center, radius, intensity), cancellationToken);

    public Task<int> DropNutrientPelletAsync(float[] position, int energy = 3_500, uint count = 3, CancellationToken cancellationToken = default) =>
        EnqueueValue(engine => engine.DropNutrientPellet(position, energy, count), cancellationToken);

    public Task<LineageObservatorySnapshot> ReadLineageObservatoryAsync(CancellationToken cancellationToken = default) =>
        EnqueueValue(engine => engine.ReadLineageObservatory(), cancellationToken, publishSnapshot: false);

    public Task RestoreLineageMilestoneAsync(ulong milestoneId, CancellationToken cancellationToken = default) =>
        Enqueue(engine => engine.RestoreLineageMilestone(milestoneId), cancellationToken);

    private async Task<T> EnqueueValue<T>(Func<IEngineClient, T> action, CancellationToken cancellationToken, bool publishSnapshot = true)
    {
        T result = default!;
        await Enqueue(engine => result = action(engine), cancellationToken, publishSnapshot: publishSnapshot).ConfigureAwait(false);
        return result;
    }

    public Task AddTrashCompactorAsync(ObstacleSnapshot left, ObstacleSnapshot right, CancellationToken cancellationToken = default) =>
        Enqueue(engine => engine.AddTrashCompactor(left, right), cancellationToken);

    public async Task<int?> AddNativeRandomObstaclesAsync(
        int count,
        ShapeCreationDimensions dimensions,
        CancellationToken cancellationToken = default)
    {
        int? added = null;
        await Enqueue(engine => added = engine.AddNativeRandomObstacles(count, dimensions), cancellationToken).ConfigureAwait(false);
        return added;
    }

    public async Task<int?> AddNativeCenteredObstacleAsync(
        ShapeCreationDimensions dimensions,
        CancellationToken cancellationToken = default)
    {
        int? added = null;
        await Enqueue(engine => added = engine.AddNativeCenteredObstacle(dimensions), cancellationToken).ConfigureAwait(false);
        return added;
    }

    public async Task<(int Added, Db2ShapeDriftOptions Drift)?> AddNativePolarIceAsync(CancellationToken cancellationToken = default)
    {
        (int Added, Db2ShapeDriftOptions Drift)? result = null;
        await Enqueue(engine => result = engine.AddNativePolarIce(), cancellationToken).ConfigureAwait(false);
        return result;
    }

    public async Task<int?> AddNativeSimpleMazeAsync(bool horizontal, MazeDimensions dimensions, CancellationToken cancellationToken = default)
    {
        int? result = null;
        await Enqueue(engine => result = engine.AddNativeSimpleMaze(horizontal, dimensions), cancellationToken).ConfigureAwait(false);
        return result;
    }

    public async Task<int?> AddNativePatternMazeAsync(MazePreset pattern, MazeDimensions dimensions, CancellationToken cancellationToken = default)
    {
        int? result = null;
        await Enqueue(engine => result = engine.AddNativePatternMaze(pattern, dimensions), cancellationToken).ConfigureAwait(false);
        return result;
    }

    public async Task<Db2ShapeDriftOptions?> SetShapeDriftAsync(
        bool? horizontal, bool? vertical, short? rate, CancellationToken cancellationToken = default)
    {
        Db2ShapeDriftOptions? settings = null;
        await Enqueue(engine => settings = engine.SetShapeDrift(horizontal, vertical, rate), cancellationToken).ConfigureAwait(false);
        return settings;
    }

    public Task UpdateObstacleAsync(ObstacleSnapshot obstacle, CancellationToken cancellationToken = default) =>
        Enqueue(engine => engine.UpdateObstacle(obstacle), cancellationToken);

    public Task RemoveObstacleAsync(uint id, CancellationToken cancellationToken = default) =>
        Enqueue(engine => engine.RemoveObstacle(id), cancellationToken);

    public Task RemoveObstaclesAsync(IReadOnlyList<uint> ids, CancellationToken cancellationToken = default) =>
        Enqueue(engine => engine.RemoveObstacles(ids), cancellationToken);

    public async Task<int?> RemoveNativeRandomObstaclesAsync(CancellationToken cancellationToken = default)
    {
        int? removed = null;
        await Enqueue(engine => removed = engine.RemoveNativeRandomObstacles(), cancellationToken).ConfigureAwait(false);
        return removed;
    }

    public Task AddTeleporterAsync(TeleporterSnapshot teleporter, CancellationToken cancellationToken = default) =>
        Enqueue(engine => engine.AddTeleporter(teleporter), cancellationToken);

    public Task AddNativeTeleporterAsync(NativeTeleporterOptions options, CancellationToken cancellationToken = default) =>
        Enqueue(engine => engine.AddNativeTeleporter(options), cancellationToken);

    public Task DragNativeTeleporterAsync(uint id, float[] center, CancellationToken cancellationToken = default) =>
        Enqueue(engine => engine.DragNativeTeleporter(id, center), cancellationToken);

    public Task UpdateTeleporterAsync(TeleporterSnapshot teleporter, CancellationToken cancellationToken = default) =>
        Enqueue(engine => engine.UpdateTeleporter(teleporter), cancellationToken);

    public Task RemoveTeleporterAsync(uint id, CancellationToken cancellationToken = default) =>
        Enqueue(engine => engine.RemoveTeleporter(id), cancellationToken);

    public Task AddFileTeleporterAsync(FileTeleporterSnapshot teleporter, CancellationToken cancellationToken = default) =>
        Enqueue(engine => engine.AddFileTeleporter(teleporter), cancellationToken);

    public Task UpdateFileTeleporterAsync(FileTeleporterSnapshot teleporter, CancellationToken cancellationToken = default) =>
        Enqueue(engine => engine.UpdateFileTeleporter(teleporter), cancellationToken);

    public Task RemoveFileTeleporterAsync(uint id, CancellationToken cancellationToken = default) =>
        Enqueue(engine => engine.RemoveFileTeleporter(id), cancellationToken);

    public Task RemoveTeleportersAsync(IReadOnlyList<uint> teleporterIds, IReadOnlyList<uint> fileTeleporterIds,
        CancellationToken cancellationToken = default) =>
        Enqueue(engine => engine.RemoveTeleporters(teleporterIds, fileTeleporterIds), cancellationToken);

    public Task SetBrownianMotionAsync(float value, CancellationToken cancellationToken = default) =>
        Enqueue(engine => engine.SetBrownianMotion(value), cancellationToken);

    public Task UpdateMutationSettingsAsync(MutationSettingsUpdate update, CancellationToken cancellationToken = default) =>
        Enqueue(engine => engine.UpdateMutationSettings(update), cancellationToken);

    public Task UpdateGlobalMutationSettingsAsync(MutationSettingsUpdate update, GlobalAdvancedMutationSettings? advanced,
        GlobalMainSettings main, CancellationToken cancellationToken = default) =>
        Enqueue(engine => engine.UpdateGlobalMutationSettings(update, advanced, main), cancellationToken);

    public Task UpdateOrganismMutationProfileAsync(
        uint slot,
        uint generation,
        MutationProfileUpdate profile,
        CancellationToken cancellationToken = default) =>
        Enqueue(engine => engine.UpdateOrganismMutationProfile(slot, generation, profile), cancellationToken);

    public Task SetShotDecayAsync(bool energy, bool doNotDecay, CancellationToken cancellationToken = default) =>
        Enqueue(engine => engine.SetShotDecay(energy, doNotDecay), cancellationToken);

    public Task SetTiesEnabledAsync(bool enabled, CancellationToken cancellationToken = default) =>
        Enqueue(engine => engine.SetTiesEnabled(enabled), cancellationToken);

    public Task UpdateSpeciesSettingsAsync(IReadOnlyList<SpeciesImport> species, CancellationToken cancellationToken = default) =>
        Enqueue(engine => engine.UpdateSpeciesSettings(species), cancellationToken);

    public Task SetSpeciesColorAsync(uint species, uint color, CancellationToken cancellationToken = default) =>
        Enqueue(engine => engine.SetSpeciesColor(species, color), cancellationToken);

    public Task SetOrganismColorAsync(uint slot, uint generation, uint color, CancellationToken cancellationToken = default) =>
        Enqueue(engine => engine.SetOrganismColor(slot, generation, color), cancellationToken);

    public Task MakeNewSpeciesAsync(uint slot, uint generation, string name, uint color, CancellationToken cancellationToken = default) =>
        Enqueue(engine => engine.MakeNewSpecies(slot, generation, name, color), cancellationToken);

    public async Task<string> ForkRobotAndDescendantsAsync(uint slot, uint generation, CancellationToken cancellationToken = default)
    {
        var name = string.Empty;
        await Enqueue(engine => name = engine.ForkRobotAndDescendants(slot, generation), cancellationToken).ConfigureAwait(false);
        return name;
    }

    public Task UpdateLegacyRestrictionsAsync(bool robotFixingAllowed, bool asexualReproductionAllowed, CancellationToken cancellationToken = default) =>
        Enqueue(engine => engine.UpdateLegacyRestrictions(robotFixingAllowed, asexualReproductionAllowed), cancellationToken);

    public Task ConfigurePlayerBotAsync(PlayerBotConfig config, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(config);
        foreach (var binding in config.Bindings) binding.Validate();
        return Enqueue(engine => engine.ConfigurePlayerBot(config), cancellationToken);
    }

    public Task SetPlayerBotKeyAsync(OrganismKey focus, int keyCode, bool pressed, CancellationToken cancellationToken = default)
    {
        if (keyCode is < 0 or > 65_535)
            throw new ArgumentOutOfRangeException(nameof(keyCode));
        return Enqueue(engine => engine.SetPlayerBotKey(focus.Slot, focus.Generation, keyCode, pressed), cancellationToken);
    }

    public Task SetPlayerBotKeyStateAsync(int keyCode, bool pressed, CancellationToken cancellationToken = default)
    {
        if (keyCode is < 0 or > 65_535)
            throw new ArgumentOutOfRangeException(nameof(keyCode));
        return Enqueue(engine => engine.SetPlayerBotKeyState(keyCode, pressed), cancellationToken);
    }

    public Task SetOrganismMemoryAsync(uint slot, uint generation, ushort address, int value, CancellationToken cancellationToken = default) =>
        Enqueue(engine => engine.SetOrganismMemory(slot, generation, address, value), cancellationToken);

    internal async Task<ushort> SetNamedOrganismMemoryAsync(
        OrganismKey focus, string name, int value, CancellationToken cancellationToken, Action? validate = null)
    {
        ushort address = 0;
        await Enqueue(engine =>
        {
            validate?.Invoke();
            address = engine.ResolveMemoryAddress(name, focus);
            validate?.Invoke();
            engine.SetOrganismMemory(focus.Slot, focus.Generation, address, value);
        }, cancellationToken).ConfigureAwait(false);
        return address;
    }

    internal async Task<(ushort Address, int Value)> ReadNamedOrganismMemoryAsync(
        OrganismKey focus, string name, CancellationToken cancellationToken, Action? validate = null)
    {
        (ushort Address, int Value) result = default;
        await Enqueue(engine =>
        {
            validate?.Invoke();
            var address = engine.ResolveMemoryAddress(name, focus);
            var organism = engine.Snapshot().Organisms.FirstOrDefault(candidate =>
                candidate.Slot == focus.Slot && candidate.Generation == focus.Generation)
                ?? throw new InvalidOperationException("The focused robot is no longer live.");
            var cell = organism.Memory.FirstOrDefault(candidate => candidate.Address == address);
            result = (address, cell?.Value ?? 0);
        }, cancellationToken).ConfigureAwait(false);
        return result;
    }

    public async Task<ushort> ResolveMemoryAddressAsync(string name, CancellationToken cancellationToken = default)
    {
        ushort address = 0;
        await Enqueue(engine => address = engine.ResolveMemoryAddress(name), cancellationToken).ConfigureAwait(false);
        return address;
    }

    public Task ExecuteRobotsAsync(CancellationToken cancellationToken = default) => ExecuteRobotsAsync(cancellationToken, null);

    internal Task ExecuteRobotsAsync(CancellationToken cancellationToken, Action? validate) =>
        Enqueue(engine =>
        {
            validate?.Invoke();
            engine.ExecuteRobots();
        }, cancellationToken);

    public Task SetOrganismEnergyAsync(uint slot, uint generation, int energy, CancellationToken cancellationToken = default) =>
        SetOrganismEnergyAsync(slot, generation, energy, cancellationToken, null);

    internal Task SetOrganismEnergyAsync(uint slot, uint generation, int energy, CancellationToken cancellationToken, Action? validate) =>
        Enqueue(engine =>
        {
            validate?.Invoke();
            engine.SetOrganismEnergy(slot, generation, energy);
        }, cancellationToken);

    internal Task SetNativeConsoleEnergyAsync(OrganismKey focus, float energy, CancellationToken cancellationToken, Action? validate) =>
        Enqueue(engine =>
        {
            validate?.Invoke();
            engine.SetNativeConsoleEnergy(focus, energy);
        }, cancellationToken);

    public Task UpdateRestrictionOptionsAsync(RestrictionOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        return Enqueue(engine => engine.UpdateRestrictionOptions(options), cancellationToken);
    }

    public Task ApplyNativeRestrictionOverwritesAsync(RestrictionOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        return Enqueue(engine => engine.ApplyNativeRestrictionOverwrites(options), cancellationToken);
    }

    public Task ConfigureLocalModeAsync(LocalModeConfig config, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(config);
        return Enqueue(engine => engine.ConfigureLocalMode(config), cancellationToken);
    }

    public Task StartLocalModeAsync(CancellationToken cancellationToken = default) =>
        Enqueue(engine => engine.StartLocalMode(), cancellationToken);

    public Task RestartLocalModeAsync(CancellationToken cancellationToken = default) =>
        Enqueue(engine => engine.RestartLocalMode(), cancellationToken);

    public Task SetOrdinaryRestartAsync(bool enabled, CancellationToken cancellationToken = default) =>
        Enqueue(engine => engine.SetOrdinaryRestart(enabled), cancellationToken);

    public Task FinishOrdinaryRestartAsync(CancellationToken cancellationToken = default) =>
        Enqueue(engine => engine.FinishOrdinaryRestart(), cancellationToken);

    public Task ResumeRestartModeAsync(CancellationToken cancellationToken = default) =>
        Enqueue(engine => engine.ResumeRestartMode(), cancellationToken);

    public Task ClearRestartModeHidingAsync(CancellationToken cancellationToken = default) =>
        Enqueue(engine => engine.ClearRestartModeHiding(), cancellationToken);

    public Task AdjudicateLocalRoundAsync(uint? winner, string reason, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        return Enqueue(engine => engine.AdjudicateLocalRound(winner, reason), cancellationToken);
    }

    public Task SetOrganismAimAsync(uint slot, uint generation, int aim, CancellationToken cancellationToken = default) =>
        Enqueue(engine => engine.SetOrganismAim(slot, generation, aim), cancellationToken);

    public Task ConfigureGraphSamplingAsync(GraphSamplingSettings settings, CancellationToken cancellationToken = default) =>
        Enqueue(engine => engine.ConfigureGraphSampling(settings), cancellationToken);

    public Task ConfigureNativePostDnaMemoryWatchAsync(ulong requestId, OrganismKey? focus, bool captureMemory) =>
        Enqueue(engine => engine.ConfigureNativePostDnaMemoryWatch(requestId, focus, captureMemory), CancellationToken.None);

    public async Task<NativeGraphRecordingState?> ReadNativeGraphRecordingAsync(CancellationToken cancellationToken = default)
    {
        NativeGraphRecordingState? recording = null;
        await Enqueue(engine => recording = engine.ReadNativeGraphRecording(), cancellationToken, publishSnapshot: false)
            .ConfigureAwait(false);
        return recording;
    }

    public Task UpdateNativeGraphRecordingAsync(string? runStamp, IReadOnlyList<NativeGraphRecordingRow> graphs,
        CancellationToken cancellationToken = default) =>
        Enqueue(engine => engine.UpdateNativeGraphRecording(runStamp, graphs), cancellationToken, publishSnapshot: false);

    public async Task<NativeGraphLayoutState?> ReadNativeGraphLayoutAsync(CancellationToken cancellationToken = default)
    {
        NativeGraphLayoutState? layout = null;
        await Enqueue(engine => layout = engine.ReadNativeGraphLayout(), cancellationToken, publishSnapshot: false)
            .ConfigureAwait(false);
        return layout;
    }

    public Task UpdateNativeGraphLayoutAsync(IReadOnlyList<NativeGraphLayoutRow> graphs,
        IReadOnlyList<NativeGraphCustomQuery>? customQueries = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(graphs);
        var stableGraphs = graphs.ToArray();
        var stableQueries = customQueries?.ToArray();
        return Enqueue(engine => engine.UpdateNativeGraphLayout(stableGraphs, stableQueries), cancellationToken,
            publishSnapshot: false);
    }
    public Task ConfigureGeneActivationWatchAsync(ulong watchId, bool enabled, OrganismKey? focus) =>
        Enqueue(engine => engine.ConfigureGeneActivationWatch(watchId, enabled, focus), CancellationToken.None);

    public Task UpdateEnvironmentAsync(EnvironmentUpdate update, CancellationToken cancellationToken = default) =>
        Enqueue(engine => engine.UpdateEnvironment(update), cancellationToken);

    public Task AcceptNativeAdvancedSettingsAsync(EnvironmentUpdate? environment, MutationSettingsUpdate? mutation,
        GlobalSimulationCostSettings? costs, Db2CostPreset? preset, CancellationToken cancellationToken = default) =>
        Enqueue(engine => engine.AcceptNativeAdvancedSettings(environment, mutation, costs, preset), cancellationToken);

    public Task UpdateLiveSettingsAsync(EnvironmentUpdate environment, MutationSettingsUpdate mutation,
        GlobalSimulationCostSettings? costs = null, CancellationToken cancellationToken = default) =>
        Enqueue(engine => engine.UpdateLiveSettings(environment, mutation, costs), cancellationToken);

    public Task UpdateLiveSettingsAsync(EnvironmentUpdate environment, MutationSettingsUpdate mutation,
        GlobalSimulationCostSettings? costs, Db2CostPreset? preset, CancellationToken cancellationToken = default) =>
        Enqueue(engine => engine.UpdateLiveSettings(environment, mutation, costs, preset), cancellationToken);

    public async Task<WorldConfiguration?> ReadConfigurationAsync(CancellationToken cancellationToken = default)
    {
        WorldConfiguration? configuration = null;
        await Enqueue(engine => configuration = engine.ReadConfiguration(), cancellationToken).ConfigureAwait(false);
        return configuration;
    }

    public async Task<byte[]> SaveAsync(CancellationToken cancellationToken = default)
    {
        byte[]? save = null;
        await Enqueue(engine =>
        {
            if (LatestSnapshot.GpuTurboActive) engine.SyncGpuTurbo();
            save = engine.Save();
        }, cancellationToken).ConfigureAwait(false);
        return save ?? throw new InvalidDataException("Engine returned no save data.");
    }

    public async Task<AutosaveCapture> CaptureAutosaveAsync(CancellationToken cancellationToken = default) =>
        new(await SaveAsync(cancellationToken).ConfigureAwait(false), _engine is NativeEngineClient);

    public async Task<string> ReadRobotTagReportAsync(CancellationToken cancellationToken = default)
    {
        string? report = null;
        await Enqueue(engine => report = engine.ReadRobotTagReport(), cancellationToken).ConfigureAwait(false);
        return report ?? throw new InvalidDataException("Engine returned no robot tag information.");
    }

    public async Task<uint?> ReadNativeSetupUniformStateAsync()
    {
        uint? state = null;
        await Enqueue(engine => state = engine.ReadNativeSetupUniformState(), CancellationToken.None, publishSnapshot: false)
            .ConfigureAwait(false);
        return state;
    }

    public async Task<NativeSpeciesAppearance?> StageNativeSpeciesAppearanceAsync(string filename, string dna, bool useOldColors)
    {
        NativeSpeciesAppearance? appearance = null;
        await Enqueue(engine => appearance = engine.StageNativeSpeciesAppearance(filename, dna, useOldColors),
            CancellationToken.None, publishSnapshot: false).ConfigureAwait(false);
        return appearance;
    }

    public async Task<byte[]> SaveWithoutRestartModeAsync(CancellationToken cancellationToken = default)
    {
        byte[]? save = null;
        await Enqueue(engine =>
        {
            if (LatestSnapshot.GpuTurboActive) engine.SyncGpuTurbo();
            save = engine.SaveWithoutRestartMode();
        }, cancellationToken).ConfigureAwait(false);
        return save ?? throw new InvalidDataException("Engine returned no save data.");
    }

    public Task<(DesktopSettings Settings, byte[] Simulation)> CaptureLastExitAsync(
        WorldSetupOptions startup, CancellationToken cancellationToken = default) =>
        CaptureLastExitAsync(startup, false, cancellationToken);

    public async Task<(DesktopSettings Settings, byte[] Simulation)> CaptureLastExitAsync(
        WorldSetupOptions startup, bool stopRestartMode, CancellationToken cancellationToken = default)
    {
        (DesktopSettings, byte[])? captured = null;
        await Enqueue(engine =>
        {
            if (LatestSnapshot.GpuTurboActive) engine.SyncGpuTurbo();
            var configuration = engine.ReadConfiguration()
                ?? throw new InvalidOperationException("Live simulation settings are unavailable.");
            var settings = DesktopSettings.FromLiveWorld(startup, configuration, engine.Snapshot());
            captured = (settings, stopRestartMode ? engine.SaveWithoutRestartMode() : engine.Save());
        }, cancellationToken).ConfigureAwait(false);
        return captured ?? throw new InvalidDataException("Engine returned no last-exit data.");
    }

    public async Task<float?> ReadNativeGaussianSpareAsync(CancellationToken cancellationToken = default)
    {
        float? spare = null;
        await Enqueue(engine => spare = engine.ReadNativeGaussianSpare(), cancellationToken).ConfigureAwait(false);
        return spare;
    }

    public async Task<(float? GaussianSpare, byte SunChange)> ReadNativeProcessContextAsync(CancellationToken cancellationToken = default)
    {
        (float? GaussianSpare, byte SunChange) context = default;
        await Enqueue(engine => context = (engine.ReadNativeGaussianSpare(), engine.ReadNativeSunChange()), cancellationToken).ConfigureAwait(false);
        return context;
    }

    public async Task<bool?> ToggleNativeSunAsync(CancellationToken cancellationToken = default)
    {
        bool? enabled = null;
        await Enqueue(engine => enabled = engine.ToggleNativeSun(), cancellationToken).ConfigureAwait(false);
        return enabled;
    }

    public async Task<NativeProcessStateSnapshot> ReadNativeProcessStateAsync(CancellationToken cancellationToken = default)
    {
        NativeProcessStateSnapshot? context = null;
        await Enqueue(engine => context = new NativeProcessStateSnapshot(
            engine.ReadNativeGaussianSpare(), engine.ReadNativeSunChange(), engine.ReadNativeProcessCaches()),
            cancellationToken).ConfigureAwait(false);
        return context ?? throw new InvalidDataException("Engine returned no native process state.");
    }

    public async Task<byte[]> SaveLegacyAsync(CancellationToken cancellationToken = default)
    {
        byte[]? save = null;
        await Enqueue(engine =>
        {
            if (LatestSnapshot.GpuTurboActive) engine.SyncGpuTurbo();
            save = engine.SaveLegacy();
        }, cancellationToken).ConfigureAwait(false);
        return save ?? throw new InvalidDataException("Engine returned no legacy save data.");
    }

    public async Task<byte[]> SaveWithoutMutationsAsync(CancellationToken cancellationToken = default)
    {
        byte[]? save = null;
        await Enqueue(engine =>
        {
            if (LatestSnapshot.GpuTurboActive) engine.SyncGpuTurbo();
            save = engine.SaveWithoutMutations();
        }, cancellationToken).ConfigureAwait(false);
        return save ?? throw new InvalidDataException("Engine returned no mutation-free save data.");
    }

    public async Task<byte[]> SaveLegacyWithoutMutationDetailsAsync(CancellationToken cancellationToken = default)
    {
        byte[]? save = null;
        await Enqueue(engine =>
        {
            if (LatestSnapshot.GpuTurboActive) engine.SyncGpuTurbo();
            save = engine.SaveLegacyWithoutMutationDetails();
        }, cancellationToken).ConfigureAwait(false);
        return save ?? throw new InvalidDataException("Engine returned no legacy save data.");
    }

    public Task<int> CaptureNativeLoadSeedAsync(bool generateSeed, CancellationToken cancellationToken = default) =>
        CaptureNativeLoadSeedAsync(generateSeed, recordMetadata: false, cancellationToken);

    public Task<int> BeginNativeMenuLoadAsync(bool generateSeed, CancellationToken cancellationToken = default) =>
        CaptureNativeLoadSeedAsync(generateSeed, recordMetadata: true, cancellationToken);

    private async Task<int> CaptureNativeLoadSeedAsync(bool generateSeed, bool recordMetadata,
        CancellationToken cancellationToken)
    {
        var seed = 0;
        await Enqueue(engine =>
        {
            seed = engine.CaptureNativeLoadSeed(generateSeed);
            if (generateSeed && recordMetadata) engine.SetNativeSeedMetadata(seed);
        }, cancellationToken, publishSnapshot: false).ConfigureAwait(false);
        return seed;
    }

    public Task LoadWithNativeSeedAsync(byte[] save, int seed, CancellationToken cancellationToken = default) =>
        LoadWithNativeRestartSourcesAsync(save, null, cancellationToken, seed);

    public Task LoadAsync(byte[] save, CancellationToken cancellationToken = default) =>
        LoadWithNativeRestartSourcesAsync(save, null, cancellationToken);

    public async Task<bool> HasUnresolvedNativeRepopulationSourcesAsync(CancellationToken cancellationToken = default)
    {
        var unresolved = false;
        await Enqueue(engine => unresolved = engine.HasUnresolvedNativeRepopulationSources(),
            cancellationToken, publishSnapshot: false).ConfigureAwait(false);
        return unresolved;
    }

    public async Task<bool> BindNativeRepopulationSourceAsync(NativeRestartBinding source, CancellationToken cancellationToken = default)
    {
        var bound = 0;
        await Enqueue(engine => bound = engine.BindNativeRestartSources([source], preserveExisting: true),
            cancellationToken, publishSnapshot: false).ConfigureAwait(false);
        return bound == 1;
    }

    public Task LoadWithNativeRestartSourcesAsync(byte[] save, Func<NativeRestartSource, string?>? resolveSource,
        CancellationToken cancellationToken = default, int nativeSeed = 0) =>
        LoadCoreAsync(save, resolveSource, cancellationToken, nativeSeed, recovering: false);

    public Task LoadNurseryAttemptAsync(byte[] checkpoint, string sha256, string dna,
        CancellationToken cancellationToken = default) =>
        LoadCampaignAttemptAsync("nursery", checkpoint, sha256, dna, cancellationToken);

    public Task LoadCampaignAttemptAsync(string scenario, byte[] checkpoint, string sha256, string dna,
        CancellationToken cancellationToken = default) =>
        LoadCampaignWorldAsync(native => native.LoadCampaignAttempt(scenario, checkpoint, sha256, dna), cancellationToken);

    public Task ContinueCampaignAttemptAsync(CancellationToken cancellationToken = default) =>
        LoadCampaignWorldAsync(native => native.ContinueCampaignAttempt(null), cancellationToken);

    public Task RefitCampaignAttemptAsync(string dna, CancellationToken cancellationToken = default) =>
        LoadCampaignWorldAsync(native => native.ContinueCampaignAttempt(dna), cancellationToken);

    public Task ManageDividedFenAsync(DividedFenAction action, CancellationToken cancellationToken = default) =>
        Enqueue(engine =>
        {
            if (engine is not NativeEngineClient native)
                throw new InvalidOperationException("The Divided Fen requires the native CPU engine.");
            native.ManageDividedFen(action);
        }, cancellationToken);

    private Task LoadCampaignWorldAsync(Action<NativeEngineClient> load, CancellationToken cancellationToken) => Enqueue(engine =>
    {
        if (engine is not NativeEngineClient native)
            throw new InvalidOperationException("Campaign missions require the native CPU engine.");
        load(native);
        ResetLoadedWorld();
    }, cancellationToken);

    public async Task<AutosaveCapture?> LoadRecoveryArtifactAsync(byte[] save, Func<NativeRestartSource, string?> resolveSource,
        CancellationToken cancellationToken)
    {
        await LoadCoreAsync(save, resolveSource, cancellationToken, 0, recovering: true).ConfigureAwait(false);
        return _engine is NativeEngineClient && save.AsSpan().StartsWith("DB3S"u8) ? new(save, true) : null;
    }

    private Task LoadCoreAsync(byte[] save, Func<NativeRestartSource, string?>? resolveSource,
        CancellationToken cancellationToken, int nativeSeed, bool recovering)
    {
        ArgumentNullException.ThrowIfNull(save);
        return Enqueue(engine =>
        {
            if (recovering && engine is NativeEngineClient native) native.LoadRecoveryArtifact(save);
            else if (nativeSeed != 0 && !save.AsSpan().StartsWith("DB3S"u8)) engine.LoadWithNativeSeed(save, nativeSeed);
            else engine.Load(save);
            ResetLoadedWorld();
            // Modern checkpoints already contain their original source bindings.
            if (resolveSource is not null && !save.AsSpan().StartsWith("DB3S"u8))
            {
                var restart = engine.ReadNativeRestartSources();
                if (restart.Requested || restart.Sources.Count > 0)
                {
                    var bindings = new List<NativeRestartBinding>();
                    foreach (var source in restart.Sources)
                        if (resolveSource(source) is { } dna)
                            bindings.Add(new(source.LineageId, dna));
                    engine.BindNativeRestartSources(bindings);
                }
            }
        }, cancellationToken);
    }

    private void ResetLoadedWorld()
    {
        _capabilitiesBackend = null;
        _appliedPlayerBotPointer = null;
        SetPlayerBotPointer(null);
    }

    private Task Enqueue(Action<IEngineClient> action, CancellationToken cancellationToken, bool measureTicks = false,
        bool publishSnapshot = true, bool completesNativeStep = false, Func<EngineSnapshot, bool>? viewportFrame = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var command = new SessionCommand(action, completion, cancellationToken, measureTicks, publishSnapshot, completesNativeStep, viewportFrame);
        _commands.Add(command, cancellationToken);
        return completion.Task;
    }

    private static void ValidatePosition(float[] position)
    {
        ArgumentNullException.ThrowIfNull(position);
        if (position.Length != 2 || position.Any(value => !float.IsFinite(value)))
            throw new ArgumentException("World position must contain two finite coordinates.", nameof(position));
    }

    private void ProcessCommands()
    {
        foreach (var command in _commands.GetConsumingEnumerable())
        {
            if (command.CancellationToken.IsCancellationRequested)
            {
                command.Completion.TrySetCanceled(command.CancellationToken);
                continue;
            }

            try
            {
                var started = command.MeasureTicks ? Stopwatch.GetTimestamp() : 0;
                command.Action(_engine);
                var tickCommandMilliseconds = command.MeasureTicks
                    ? Stopwatch.GetElapsedTime(started).TotalMilliseconds : (double?)null;
                if (!command.PublishSnapshot)
                {
                    command.Completion.TrySetResult();
                    continue;
                }

                var snapshot = _engine.Snapshot();
                var elapsed = _performanceClock.Elapsed.TotalSeconds;
                // Re-read only at startup, load, switch or an actual fallback.
                // A diagnostic failure must not stop the simulation or change rates.
                if (!string.Equals(_capabilitiesBackend, snapshot.Backend, StringComparison.OrdinalIgnoreCase))
                {
                    _capabilitiesBackend = snapshot.Backend;
                    try { _computeCapabilities = _engine.Capabilities(); }
                    catch (Exception error) when (error is InvalidOperationException or NotSupportedException or JsonException
                        or InvalidDataException or EntryPointNotFoundException)
                    {
                        _computeCapabilities = null;
                    }
                }
                var advanced = command.MeasureTicks && _lastPublishedTick is { } previous && snapshot.Tick >= previous
                    ? snapshot.Tick - previous
                    : 0;
                var tickMilliseconds = advanced > 0 ? tickCommandMilliseconds / advanced
                    : command.CompletesNativeStep && LatestSnapshot.Tick == snapshot.Tick
                        ? LatestSnapshot.SimTickMilliseconds : null;
                snapshot = snapshot with
                {
                    ComputeCapabilities = _computeCapabilities,
                    SimTickMilliseconds = tickMilliseconds,
                    TicksPerSecond = elapsed <= 0 ? snapshot.TicksPerSecond
                        : _deferSnapshotPublication && !command.MeasureTicks ? LatestSnapshot.TicksPerSecond
                        : advanced / elapsed,
                    SnapshotsPerSecond = elapsed > 0 ? 1.0 / elapsed : snapshot.SnapshotsPerSecond,
                };
                _lastPublishedTick = snapshot.Tick;
                _performanceClock.Restart();
                if (command.ViewportFrame is { } viewportFrame)
                    snapshot = snapshot with { ViewportFrame = viewportFrame(snapshot) };
                LatestSnapshot = snapshot;
                if (command.CompletesNativeStep) _deferSnapshotPublication = false;
                if (!_deferSnapshotPublication) SnapshotPublished?.Invoke(snapshot);
                command.Completion.TrySetResult();
            }
            catch (Exception error)
            {
                command.Completion.TrySetException(error);
            }
        }
    }

    public ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return ValueTask.CompletedTask;
        }

        _disposed = true;
        _commands.CompleteAdding();
        _worker.Join();
        _commands.Dispose();
        _engine.Dispose();
        return ValueTask.CompletedTask;
    }

    private sealed record SessionCommand(
        Action<IEngineClient> Action,
        TaskCompletionSource Completion,
        CancellationToken CancellationToken,
        bool MeasureTicks,
        bool PublishSnapshot, bool CompletesNativeStep, Func<EngineSnapshot, bool>? ViewportFrame);
}
