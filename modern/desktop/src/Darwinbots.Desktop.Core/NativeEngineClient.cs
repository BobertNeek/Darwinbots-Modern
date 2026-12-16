using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace Darwinbots.Desktop.Core;

public sealed partial class NativeEngineClient : IEngineClient
{
    private const string LibraryName = "darwinbots_engine";
    private IntPtr _engine;
    private float _worldWidth;
    private float _worldHeight;
    private SeededSpawnPlacement _spawnPlacement;
    private readonly TimeProvider _clock;
    private bool _sampleRestartClockPerCycle;
    private bool _sampleClassicSkinClock;
    private static readonly JsonSerializerOptions NativeRecordingJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    public NativeEngineClient(WorldSetupOptions options, TimeProvider? timeProvider = null)
    {
        _clock = timeProvider ?? TimeProvider.System;
        if (options.GlobalSettings.Main.NewSeed)
            options = options with { Seed = NativeTimerSeed() };
        _worldWidth = options.WorldWidth;
        _worldHeight = options.WorldHeight;
        _spawnPlacement = new SeededSpawnPlacement(options.Seed);
        ValidatePosition(options.Gravity);
        var bytes = Encoding.UTF8.GetBytes(NativeCommandSerializer.SerializeEngineConfig(options));
        ThrowIfFailed(NativeMethods.EngineCreate(bytes, (nuint)bytes.Length, out _engine), "create engine");
        if (_engine == IntPtr.Zero)
        {
            throw new InvalidOperationException("Native engine creation returned a null handle.");
        }
        try
        {
            if (options.NativeGaussianSpare is { } spare)
                ExecuteBatch(new { version = 1, commands = new[] { new { type = "set_native_gaussian_spare", spare } } }, "inherit native Gaussian spare");
            if (options.NativeSunChange is { } sunChange && !(options.Vegetation.WeatherEnabled || options.Vegetation.SunOnRandom))
                ExecuteBatch(new { version = 1, commands = new[] { new { type = "set_native_sun_change", sun_change = sunChange } } }, "inherit native sun change");
            if (options.NativeProcessCaches is { } caches)
                ExecuteBatch(new { version = 1, commands = new[] { new { type = "set_native_process_caches", caches } } }, "inherit native process caches");
            UpdateMutationSettings(options.MutationSettings);
            SetTiesEnabled(options.TiesEnabled);
            UpdateLegacyRestrictions(options.RobotFixingAllowed, options.AsexualReproductionAllowed);
            foreach (var obstacle in options.Obstacles) { AddObstacle(obstacle); UpdateObstacle(obstacle); }
        }
        catch { Dispose(); throw; }
    }

    public NativeEngineClient(
        string backend = "Auto",
        int capacity = 32_000,
        ulong seed = 1,
        float worldWidth = 16_000f,
        float worldHeight = 12_000f,
        int metabolismCost = 0,
        int vegetableEnergyPerTick = 4,
        int sunlightEnergy = 100,
        float[]? gravity = null,
        float drag = 0f,
        float brownianMotion = 0f,
        int vegetablePopulationCap = 500,
        Db2PhysicsOptions? physics = null,
        Db2ShotOptions? shots = null,
        Db2VegetationOptions? vegetation = null,
        bool autoSpeciation = false,
        float speciationGeneticDistancePercent = 20f,
        bool toroidalWorld = true,
        bool wrapX = true,
        bool wrapY = true,
        GlobalSettings? globalSettings = null,
        TimeProvider? timeProvider = null) : this(new WorldSetupOptions
    {
        Backend = backend,
        PopulationCapacity = capacity,
        Seed = seed,
        WorldWidth = worldWidth,
        WorldHeight = worldHeight,
        MetabolismCost = metabolismCost,
        VegetableEnergyPerTick = vegetableEnergyPerTick,
        SunlightEnergy = sunlightEnergy,
        Gravity = gravity ?? [0f, 0f],
        Drag = drag,
        BrownianMotion = brownianMotion,
        VegetablePopulationCap = vegetablePopulationCap,
        Physics = physics ?? Db2PhysicsOptions.Default,
        Shots = shots ?? Db2ShotOptions.Default,
        Vegetation = vegetation ?? Db2VegetationOptions.Default,
        AutoSpeciation = autoSpeciation,
        SpeciationGeneticDistancePercent = speciationGeneticDistancePercent,
        ToroidalWorld = toroidalWorld,
        WrapX = wrapX,
        WrapY = wrapY,
        GlobalSettings = globalSettings ?? new GlobalSettings(),
    }, timeProvider)
    {
    }

    public string Backend => NativeMethods.EngineBackend(_engine) switch
    {
        0 => "CPU",
        1 => "GPU",
        _ => "UNKNOWN",
    };

    public void Tick(uint count = 1) => Advance(count, 100, null);

    public void Tick(uint count, bool requireNativeRepopulationSource, IReadOnlyList<ulong> cancelledLineages,
        NativeRedrawCadence? nativeRedraw = null) =>
        Advance(count, 100, null, requireNativeRepopulationSource, cancelledLineages, nativeRedraw: nativeRedraw ?? NativeRedrawCadence.Off);

    public void Tick(uint count, NativeRedrawCadence nativeRedraw) => Advance(count, 100, null, nativeRedraw: nativeRedraw);

    public void RedrawNative() => RedrawNative(afterContinuousCycle: false);

    public void RedrawNative(bool afterContinuousCycle) =>
        ExecuteBatch(new { version = 1, commands = new[] { new { type = "native_redraw", after_continuous_cycle = afterContinuousCycle } } },
            "redraw native simulation");

    public void TickRecordingDeaths(uint count, Action<IReadOnlyList<DeathRecordSnapshot>> onCommitted) =>
        TickRecordingDeaths(count, 100, onCommitted);

    public void TickRecordingDeaths(uint count, Action<IReadOnlyList<DeathRecordSnapshot>> onCommitted,
        NativeRedrawCadence nativeRedraw) => Advance(count, 100, onCommitted, nativeRedraw: nativeRedraw);

    public void TickRecordingDeaths(uint count, int weightPercent, Action<IReadOnlyList<DeathRecordSnapshot>> onCommitted,
        NativeRedrawCadence? nativeRedraw = null) =>
        Advance(count, weightPercent, onCommitted, nativeRedraw: nativeRedraw ?? NativeRedrawCadence.Off);

    public void TickRecordingDeaths(uint count, int weightPercent, IReadOnlyList<ulong> cancelledLineages,
        Action<IReadOnlyList<DeathRecordSnapshot>> onCommitted, NativeRedrawCadence? nativeRedraw = null) =>
        Advance(count, weightPercent, onCommitted, requireNativeRepopulationSource: true, cancelledLineages, nativeRedraw: nativeRedraw ?? NativeRedrawCadence.Off);

    public void TickRecordingGraphs(uint count, Action<IReadOnlyList<NativeGraphRecordingSample>> onCommitted,
        bool requireNativeRepopulationSource, IReadOnlyList<ulong> cancelledLineages,
        int weightPercent = 100, Action<IReadOnlyList<DeathRecordSnapshot>>? onDeathsCommitted = null,
        NativeRedrawCadence? nativeRedraw = null)
    {
        ArgumentNullException.ThrowIfNull(onCommitted);
        Advance(count, weightPercent, onDeathsCommitted, requireNativeRepopulationSource, cancelledLineages, onCommitted, nativeRedraw ?? NativeRedrawCadence.Off);
    }

    public NativeGraphRecordingSample? ReadNativeGraphSample() => ReadNativeGraphSample("read_native_graph_sample");

    public NativeGraphRecordingSample? ReadNativeGraphResetSample() => ReadNativeGraphSample("read_native_graph_reset_sample");

    private NativeGraphRecordingSample? ReadNativeGraphSample(string command)
    {
        EnsureAlive();
        var result = ExecuteBatchForResult(
            new { version = 1, commands = new[] { new { type = command } } },
            "sample original graphs").GetProperty("results")[0];
        return result.Deserialize<NativeGraphRecordingSample>(NativeRecordingJson);
    }

    public NativeGraphRecordingSample? FeedNativeGraphSample(GraphSamplingSettings settings, bool dueOnly = false)
    {
        EnsureAlive();
        var command = new
        {
            type = "feed_native_graph_sample",
            selective = settings.Selective,
            generational = settings.Generational,
            slow = settings.Slow,
            due_only = dueOnly,
        };
        var result = ExecuteBatchForResult(new { version = 1, commands = new[] { command } },
            "feed original graphs").GetProperty("results")[0];
        return result.Deserialize<NativeGraphRecordingSample>(NativeRecordingJson);
    }

    public IReadOnlyList<NativeConsoleActivationFrame> TickWatchingNativeConsoles(IReadOnlyList<OrganismKey> focuses,
        bool requireNativeRepopulationSource, IReadOnlyList<ulong> cancelledLineages,
        int weightPercent = 100, Action<IReadOnlyList<DeathRecordSnapshot>>? onDeathsCommitted = null,
        Action<IReadOnlyList<NativeGraphRecordingSample>>? onGraphSamplesCommitted = null,
        NativeRedrawCadence? nativeRedraw = null) =>
        Advance(1, weightPercent, onDeathsCommitted, requireNativeRepopulationSource, cancelledLineages,
            onGraphSamplesCommitted, nativeRedraw ?? NativeRedrawCadence.Off, focuses);

    private IReadOnlyList<NativeConsoleActivationFrame> Advance(uint count, int weightPercent, Action<IReadOnlyList<DeathRecordSnapshot>>? onDeathsCommitted,
        bool requireNativeRepopulationSource = false, IReadOnlyList<ulong>? cancelledLineages = null,
        Action<IReadOnlyList<NativeGraphRecordingSample>>? onGraphSamplesCommitted = null,
        NativeRedrawCadence nativeRedraw = NativeRedrawCadence.Off,
        IReadOnlyList<OrganismKey>? consoleFocuses = null)
    {
        EnsureAlive();
        if (count == 0) return [];
        if (requireNativeRepopulationSource && count != 1)
            throw new ArgumentOutOfRangeException(nameof(count), "Missing native sources must be resolved one cycle at a time.");
        if (_sampleRestartClockPerCycle && count is > 1 and <= 1_000_000)
        {
            // External league/staged restarts take a new Timer sample for each
            // original cycle. Each successful cycle commits before the next begins.
            for (uint cycle = 0; cycle < count; cycle++)
                Advance(1, weightPercent, onDeathsCommitted, requireNativeRepopulationSource, cancelledLineages, onGraphSamplesCommitted, nativeRedraw);
            return [];
        }
        var cadence = nativeRedraw switch
        {
            NativeRedrawCadence.Off => "off",
            NativeRedrawCadence.EveryCycle => "every_cycle",
            NativeRedrawCadence.EveryTenthCycle => "every_tenth_cycle",
            _ => throw new ArgumentOutOfRangeException(nameof(nativeRedraw)),
        };
        var command = new
        {
            type = "tick",
            count,
            capture_deaths = onDeathsCommitted is not null,
            native_redraw = cadence,
            recording_weight = weightPercent,
            require_native_repopulation_source = requireNativeRepopulationSource,
            cancelled_native_repopulation_lineages = cancelledLineages ?? [],
            capture_graph_samples = onGraphSamplesCommitted is not null,
            console_focuses = consoleFocuses?.Select(focus => new { slot = focus.Slot, generation = focus.Generation }).ToArray() ?? [],
        };
        var batch = new { version = 1, commands = new object[] { NativeRestartSeedCommand(), command } };
        if (onDeathsCommitted is null && onGraphSamplesCommitted is null && consoleFocuses is not { Count: > 0 })
        {
            ExecuteBatch(batch, "advance simulation");
            return [];
        }
        var result = ExecuteBatchForResult(batch, "advance simulation with recording").GetProperty("results")[1];
        if (onDeathsCommitted is not null &&
            result.GetProperty("death_records").Deserialize<DeathRecordSnapshot[]>(NativeRecordingJson) is { Length: > 0 } records)
            onDeathsCommitted(records);
        if (onGraphSamplesCommitted is not null &&
            result.GetProperty("graph_samples").Deserialize<NativeGraphRecordingSample[]>(NativeRecordingJson) is { Length: > 0 } samples)
            onGraphSamplesCommitted(samples);
        return consoleFocuses is { Count: > 0 } && result.TryGetProperty("console_activations", out var activations)
            ? activations.Deserialize<NativeConsoleActivationFrame[]>(NativeRecordingJson) ?? []
            : [];
    }

    public GenomeRecordCapture CaptureLivingSnp(int weightPercent)
    {
        var result = ExecuteBatchForResult(new
        {
            version = 1,
            commands = new[] { new { type = "capture_living_genome_records", weight_percent = weightPercent } },
        }, "capture living snapshot records");
        return new(result.GetProperty("tick").GetUInt64(), ReadGenomeRecords(result));
    }

    public IReadOnlyList<DeathRecordSnapshot> RemoveRecordingDeaths(
        IReadOnlyList<OrganismKey> organisms, bool suppressDeathPoffs, bool excludeVegetables, int weightPercent)
    {
        ArgumentNullException.ThrowIfNull(organisms);
        if (organisms.Count == 0)
            throw new ArgumentException("At least one organism is required.", nameof(organisms));
        var result = ExecuteBatchForResult(new
        {
            version = 1,
            commands = new[] { new
            {
                type = "remove_many",
                organisms = organisms.Select(key => new { slot = key.Slot, generation = key.Generation }).ToArray(),
                suppress_death_poffs = suppressDeathPoffs,
                recording_weight = weightPercent,
                exclude_repopulating = excludeVegetables,
            } },
        }, "remove organisms with death records");
        return ReadGenomeRecords(result);
    }

    private static DeathRecordSnapshot[] ReadGenomeRecords(JsonElement result) =>
        result.GetProperty("results")[0].Deserialize<DeathRecordSnapshot[]>(NativeRecordingJson)
        ?? throw new InvalidDataException("The native genome record result is missing.");

    public DnaImportReport ImportDna(string dna, float[]? position = null)
    {
        EnsureAlive();
        ArgumentException.ThrowIfNullOrWhiteSpace(dna);
        var result = ExecuteBatchForResult(
            new { version = 1, commands = new[] { new { type = "import_dna", dna, position } } },
            "import DNA");
        return ReadImportReport(result.GetProperty("results")[0]);
    }

    public int ImportOrganism(ReadOnlyMemory<byte> payload)
    {
        EnsureAlive();
        if (payload.IsEmpty) throw new ArgumentException("Organism interchange payload is empty.", nameof(payload));
        var result = ExecuteBatchForResult(new
        {
            version = 1,
            // System.Text.Json encodes byte[] as base64. The native Vec<u8>
            // command contract requires a JSON sequence of byte values.
            commands = new[] { new { type = "import_organism", payload = payload.ToArray().Select(value => (int)value).ToArray() } },
        }, "import organism");
        return result.GetProperty("results")[0].GetProperty("count").GetInt32();
    }

    public DnaImportReport ImportSpecies(SpeciesImport species) => ImportSpeciesBatch([species])[0];

    public IReadOnlyList<DnaImportReport> ImportSpeciesBatch(IReadOnlyList<SpeciesImport> species)
    {
        EnsureAlive();
        ArgumentNullException.ThrowIfNull(species);
        if (species.Count == 0) return [];
        foreach (var entry in species)
        {
            ArgumentNullException.ThrowIfNull(entry);
            entry.Validate();
        }
        // A rejected engine batch must not affect where the next import spawns.
        var spawnPlacement = _spawnPlacement.Fork();
        var result = ExecuteBatchForResult(new
        {
            version = 1,
            commands = species.Select(entry => new
            {
                type = "import_species",
                comment = entry.Comment,
                dna = entry.Dna,
                name = entry.Name,
                vegetable = entry.Vegetable,
                color = entry.Color,
                initial_count = entry.InitialCount,
                minimum_population = entry.MinimumPopulation,
                reseed = entry.Reseed,
                mutation_rate = entry.MutationRate,
                mutation_profile = entry.MutationProfile is null ? null : NativeCommandSerializer.MutationProfile(entry.MutationProfile),
                initial_energy = entry.InitialEnergy,
                placement = new
                {
                    mode = entry.Placement.Mode.ToString().ToLowerInvariant(),
                    left = entry.Placement.Left, right = entry.Placement.Right,
                    top = entry.Placement.Top, bottom = entry.Placement.Bottom,
                    x = entry.Placement.X,
                    y = entry.Placement.Y,
                },
                skin = entry.Skin.Select(point => new { radius = point.Radius, angle = point.Angle }).ToArray(),
                restrictions = SpeciesRestrictions(entry.Restrictions),
                positions = spawnPlacement.Next(entry, _worldWidth, _worldHeight),
            }).ToArray(),
        }, "import species");
        _spawnPlacement = spawnPlacement;
        return result.GetProperty("results").EnumerateArray().Select(ReadImportReport).ToArray();
    }

    public void UpdateSpeciesSettings(IReadOnlyList<SpeciesImport> species)
    {
        ArgumentNullException.ThrowIfNull(species);
        foreach (var entry in species) entry.Validate();
        ExecuteBatch(new
        {
            version = 1,
            commands = new[] { new
            {
                type = "update_species_settings",
                species = species.Select(entry => new
                {
                    species_id = entry.SpeciesId, comment = entry.Comment,
                    name = entry.Name, dna = entry.Dna, vegetable = entry.Vegetable,
                    color = entry.Color, minimum_population = entry.MinimumPopulation,
                    reseed = entry.Reseed, mutation_rate = entry.MutationRate,
                    mutation_profile = entry.MutationProfile is null ? null : NativeCommandSerializer.MutationProfile(entry.MutationProfile),
                    initial_energy = entry.InitialEnergy, initial_count = entry.InitialCount,
                    placement_bounds = new[] { entry.Placement.Left, entry.Placement.Right, entry.Placement.Top, entry.Placement.Bottom },
                    skin = entry.Skin.Select(point => new { radius = point.Radius, angle = point.Angle }).ToArray(),
                    custom_skin = true,
                    restrictions = SpeciesRestrictions(entry.Restrictions),
                }).ToArray(),
            } },
        }, "update species settings");
    }

    public DnaImportReport InsertSpeciesAt(SpeciesImport species, float[] position)
    {
        EnsureAlive();
        ArgumentNullException.ThrowIfNull(species);
        species.Validate();
        ValidatePosition(position);
        var result = ExecuteBatchForResult(new
        {
            version = 1,
            commands = new[]
            {
                new
                {
                    type = "insert_species",
                    name = species.Name,
                    dna = species.Dna,
                    position,
                    initial_energy = species.InitialEnergy,
                },
            },
        }, "insert species");
        return ReadImportReport(result.GetProperty("results")[0]);
    }

    private static DnaImportReport ReadImportReport(JsonElement value)
    {
        if (!value.TryGetProperty("compatibility_warnings", out var warnings)) return DnaImportReport.Compatible;
        return new DnaImportReport(warnings.EnumerateArray().Select(item => item.GetString() ?? string.Empty)
            .Where(item => item.Length > 0).ToArray());
    }

    private static object SpeciesRestrictions(SpeciesRestrictionSettings value) => new
    {
        kill_multibot = value.KillMultibot,
        kill_disqualified = value.KillDisqualified,
        fixed_in_place = value.FixedInPlace,
        disable_vision = value.DisableVision,
        disable_dna = value.DisableDna,
        disable_movement = value.DisableMovement,
        disable_reproduction = value.DisableReproduction,
        virus_immune = value.VirusImmune,
        disable_mutations = value.DisableMutations,
        disable_chloroplasts = value.DisableChloroplasts,
    };

    public void Remove(uint slot, uint generation)
    {
        EnsureAlive();
        ExecuteBatch(new
        {
            version = 1,
            commands = new[] { new { type = "remove", slot, generation } },
        }, "remove organism");
    }

    public void RemoveMany(IReadOnlyList<OrganismKey> organisms) => RemoveMany(organisms, false);

    public void RemoveMany(IReadOnlyList<OrganismKey> organisms, bool suppressDeathPoffs)
    {
        ArgumentNullException.ThrowIfNull(organisms);
        if (organisms.Count == 0)
            throw new ArgumentException("At least one organism is required.", nameof(organisms));
        EnsureAlive();
        ExecuteBatch(NativeCommandSerializer.CreateRemoveManyBatch(organisms, suppressDeathPoffs), "remove organisms");
    }

    public void SetDeathPoffsEnabled(bool enabled) => ExecuteBatch(
        NativeCommandSerializer.CreateDeathPoffsBatch(enabled), "change death-particle creation");

    public void Move(uint slot, uint generation, float[] position)
    {
        ValidatePosition(position);
        ExecuteBatch(new { version = 1, commands = new[] { new { type = "move_organism", slot, generation, position } } }, "move organism");
    }

    public void DragHighlightedRobots(HighlightedRobotDrag drag) => ExecuteBatch(new
    {
        version = 1,
        commands = new[] { new
        {
            type = "drag_highlighted_robots",
            anchor = OrganismPayload(drag.Anchor),
            grabbed = OrganismPayload(drag.Grabbed),
            placements = drag.Placements.Select(placement => new
            {
                id = OrganismPayload(placement.Key),
                position = new[] { placement.X, placement.Y },
            }).ToArray(),
        } },
    }, "drag highlighted robots");

    public OrganismKey CloneOrganism(uint slot, uint generation, float[] position)
    {
        ValidatePosition(position);
        var result = ExecuteBatchForResult(new { version = 1, commands = new[] { new { type = "clone_organism", slot, generation, position } } }, "clone organism");
        return ReadKey(result.GetProperty("results")[0]);
    }

    public OrganismKey CloneOrganismWithDna(uint slot, uint generation, float[] position, string dna)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dna);
        ValidatePosition(position);
        var result = ExecuteBatchForResult(new
        {
            version = 1,
            commands = new[] { new { type = "clone_organism", slot, generation, position, dna } },
        }, "clone with edited DNA");
        return ReadKey(result.GetProperty("results")[0]);
    }

    public void ReplaceDna(uint slot, uint generation, string dna)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dna);
        ExecuteBatch(new { version = 1, commands = new[] { new { type = "replace_dna", slot, generation, dna } } }, "replace DNA");
    }

    public int TagOrganismsByName(string founderName, string tag)
    {
        ArgumentException.ThrowIfNullOrEmpty(founderName);
        ArgumentNullException.ThrowIfNull(tag);
        var result = ExecuteBatchForResult(new
        {
            version = 1,
            commands = new[] { new { type = "tag_organisms_by_name", founder_name = founderName, tag } },
        }, "tag robots by founder name");
        return result.GetProperty("results")[0].GetProperty("count").GetInt32();
    }

    public string ReadRobotTag(OrganismKey focus)
    {
        var result = ExecuteBatchForResult(new
        {
            version = 1,
            commands = new[] { new { type = "read_robot_tag", slot = focus.Slot, generation = focus.Generation } },
        }, "read robot description");
        return result.GetProperty("results")[0].GetString()
            ?? throw new InvalidDataException("Native engine returned no robot description.");
    }

    public string SetRobotTag(OrganismKey focus, string tag)
    {
        ArgumentNullException.ThrowIfNull(tag);
        var result = ExecuteBatchForResult(new
        {
            version = 1,
            commands = new[] { new { type = "set_robot_tag", slot = focus.Slot, generation = focus.Generation, tag } },
        }, "set robot description");
        return result.GetProperty("results")[0].GetString()
            ?? throw new InvalidDataException("Native engine returned no robot description.");
    }

    public string ExportDna(uint slot, uint generation) => ExportDna(slot, generation, originalFileFormat: false);

    public string ExportOriginalDnaFile(uint slot, uint generation) => ExportDna(slot, generation, originalFileFormat: true);

    private string ExportDna(uint slot, uint generation, bool originalFileFormat)
    {
        var result = ExecuteBatchForResult(new
        {
            version = 1,
            commands = new[] { new { type = "export_dna", slot, generation, original_file_format = originalFileFormat } },
        }, "export DNA");
        return result.GetProperty("results")[0].GetProperty("dna").GetString()
            ?? throw new InvalidDataException("Native engine returned empty DNA.");
    }

    public string ReadRobotDna(uint slot, uint generation, uint? markerPosition = null)
    {
        var result = ExecuteBatchForResult(new
        {
            version = 1,
            commands = new[] { new { type = "read_robot_dna", slot, generation, marker_position = markerPosition } },
        }, "read Robot Info DNA");
        return result.GetProperty("results")[0].GetProperty("dna").GetString()
            ?? throw new InvalidDataException("Native engine returned no Robot Info DNA.");
    }

    public DnaParentComparison CompareLiveParentDna(DnaCellIdentity cell)
    {
        var result = ExecuteBatchForResult(new
        {
            version = 1,
            commands = new[] { new {
                type = "compare_live_parent_dna", slot = cell.Key.Slot, generation = cell.Key.Generation,
                absolute_id = cell.AbsoluteId, simulation_id = cell.SimulationId,
            } },
        }, "compare live parent DNA");
        return DnaParentComparison.Read(result.GetProperty("results")[0]);
    }

    public string ExportSpeciesTemplateDna(uint species)
    {
        var result = ExecuteBatchForResult(new
        {
            version = 1,
            commands = new[] { new { type = "export_species_template_dna", species } },
        }, "export startup species DNA");
        return result.GetProperty("results")[0].GetProperty("dna").GetString()
            ?? throw new InvalidDataException("Native engine returned no startup species DNA.");
    }

    public IReadOnlyList<OrganismKey> ListLegacyOrganismGroup(OrganismKey seed)
    {
        var result = ExecuteBatchForResult(new
        {
            version = 1,
            commands = new[] { new { type = "list_legacy_organism_group", slot = seed.Slot, generation = seed.Generation } },
        }, "resolve organism group");
        return result.GetProperty("results")[0].EnumerateArray().Select(ReadKey).ToArray();
    }

    public byte[] ExportOrganismGroup(IReadOnlyList<OrganismKey> organisms)
    {
        ArgumentNullException.ThrowIfNull(organisms);
        if (organisms.Count is < 1 or > 50 || organisms.Distinct().Count() != organisms.Count)
            throw new ArgumentException("A Darwinbots 2 organism must contain 1 to 50 distinct robots.", nameof(organisms));
        var result = ExecuteBatchForResult(new
        {
            version = 1,
            commands = new[] { new { type = "export_organism_group", organisms = organisms.Select(key => new { slot = key.Slot, generation = key.Generation }).ToArray() } },
        }, "export organism group");
        return result.GetProperty("results")[0].GetProperty("payload").EnumerateArray().Select(value => value.GetByte()).ToArray();
    }

    public OrganismKey Reproduce(uint firstSlot, uint firstGeneration, uint? secondSlot, uint? secondGeneration, float[] position)
    {
        ValidatePosition(position);
        var result = ExecuteBatchForResult(new
        {
            version = 1,
            commands = new[] { new { type = "manual_reproduce", first_slot = firstSlot, first_generation = firstGeneration, second_slot = secondSlot, second_generation = secondGeneration, position } },
        }, "manually reproduce organism");
        return ReadKey(result.GetProperty("results")[0]);
    }

    public OrganismKey Reproduce(ManualReproductionRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        request.Validate();
        var result = ExecuteBatchForResult(NativeCommandSerializer.CreateManualReproductionBatch(request), "manually reproduce organism");
        return ReadKey(result.GetProperty("results")[0]);
    }

    public OrganismKey? ReproduceNativeRobotInfo(OrganismKey parent)
    {
        var result = ExecuteBatchForResult(new
        {
            version = 1,
            commands = new[] { new { type = "reproduce_native_robot_info", slot = parent.Slot, generation = parent.Generation } },
        }, "reproduce from native Robot Info").GetProperty("results")[0];
        return result.ValueKind == JsonValueKind.Null ? null : ReadKey(result);
    }

    public void SwitchBackend(string backend)
    {
        EnsureAlive();
        if (!new[] { "Auto", "Cpu", "Gpu" }.Contains(backend, StringComparer.OrdinalIgnoreCase))
            throw new ArgumentException($"Unknown backend '{backend}'.", nameof(backend));
        ExecuteBatch(new { version = 1, commands = new[] { new { type = "switch_backend", backend } } }, "switch backend");
    }

    public void SetGpuTurboMode(bool enabled) => SetGpuTurboModeAndTrack(enabled, []);

    public OrganismKey?[] SetGpuTurboModeAndTrack(bool enabled, IReadOnlyList<OrganismKey> track)
    {
        EnsureAlive();
        var result = ExecuteBatchForResult(new
        {
            version = 1,
            commands = new[] { new { type = "set_gpu_turbo_mode", enabled, track = track.Select(key => OrganismPayload(key)) } },
        }, enabled ? "enable GPU Turbo Mode" : "disable GPU Turbo Mode");
        return result.GetProperty("results")[0].GetProperty("tracked").EnumerateArray()
            .Select(key => key.ValueKind == JsonValueKind.Null ? (OrganismKey?)null : ReadKey(key)).ToArray();
    }

    public void SyncGpuTurbo()
    {
        EnsureAlive();
        ExecuteBatch(
            new { version = 1, commands = new[] { new { type = "sync_gpu_turbo" } } },
            "sync GPU Turbo state to CPU");
    }

    public void AddObstacle(ObstacleSnapshot obstacle)
    {
        ArgumentNullException.ThrowIfNull(obstacle);
        ValidatePosition(obstacle.Minimum);
        ValidatePosition(obstacle.Maximum);
        ExecuteBatch(new { version = 1, commands = new[] { new { type = "add_obstacle", id = obstacle.Id, minimum = obstacle.Minimum, maximum = obstacle.Maximum } } }, "add obstacle");
    }

    public void AddTrashCompactor(ObstacleSnapshot left, ObstacleSnapshot right)
    {
        static object Wall(ObstacleSnapshot shape) => new
        {
            id = shape.Id,
            minimum = shape.Minimum,
            maximum = shape.Maximum,
            drift = shape.Drift,
        };
        ExecuteBatch(new
        {
            version = 1,
            commands = new[] { new { type = "add_trash_compactor", left = Wall(left), right = Wall(right) } },
        }, "add trash compactor");
    }

    public int? AddNativeRandomObstacles(int count, ShapeCreationDimensions? dimensions = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        var size = dimensions ?? ShapeCreationDimensions.Default;
        var result = ExecuteBatchForResult(new
        {
            version = 1,
            commands = new[]
            {
                new
                {
                    type = "add_native_random_obstacles",
                    count,
                    dimensions_permille = new[] { size.WidthPermille, size.HeightPermille },
                },
            },
        }, "add native random obstacles").GetProperty("results")[0];
        return result.ValueKind == JsonValueKind.Null ? null : result.GetInt32();
    }

    public int? AddNativeCenteredObstacle(ShapeCreationDimensions dimensions)
    {
        var result = ExecuteBatchForResult(new
        {
            version = 1,
            commands = new[]
            {
                new
                {
                    type = "add_native_centered_obstacle",
                    dimensions_permille = new[] { dimensions.WidthPermille, dimensions.HeightPermille },
                },
            },
        }, "add native centered obstacle").GetProperty("results")[0];
        return result.ValueKind == JsonValueKind.Null ? null : result.GetInt32();
    }

    public (int Added, Db2ShapeDriftOptions Drift)? AddNativePolarIce()
    {
        var result = ExecuteBatchForResult(new
        {
            version = 1,
            commands = new[] { new { type = "add_native_polar_ice" } },
        }, "add native Polar Ice maze").GetProperty("results")[0];
        return result.ValueKind == JsonValueKind.Null ? null :
            (result.GetProperty("added").GetInt32(), ReadShapeDrift(result.GetProperty("drift")));
    }

    public int? AddNativeSimpleMaze(bool horizontal, MazeDimensions dimensions)
    {
        var result = ExecuteBatchForResult(new
        {
            version = 1,
            commands = new[]
            {
                new { type = "add_native_simple_maze", horizontal, corridor = dimensions.CorridorWidth, thickness = dimensions.WallThickness },
            },
        }, "add native maze").GetProperty("results")[0];
        return result.ValueKind == JsonValueKind.Null ? null : result.GetInt32();
    }

    public int? AddNativePatternMaze(MazePreset pattern, MazeDimensions dimensions)
    {
        var name = pattern switch
        {
            MazePreset.Spiral => "spiral",
            MazePreset.Checkerboard => "checkerboard",
            _ => throw new ArgumentOutOfRangeException(nameof(pattern)),
        };
        var result = ExecuteBatchForResult(new
        {
            version = 1,
            commands = new[]
            {
                new { type = "add_native_pattern_maze", pattern = name, corridor = dimensions.CorridorWidth, thickness = dimensions.WallThickness },
            },
        }, "add native maze").GetProperty("results")[0];
        return result.ValueKind == JsonValueKind.Null ? null : result.GetInt32();
    }

    public Db2ShapeDriftOptions? SetShapeDrift(bool? horizontal, bool? vertical, short? rate)
    {
        var result = ExecuteBatchForResult(new
        {
            version = 1,
            commands = new[] { new { type = "set_shape_drift", horizontal, vertical, rate } },
        }, "set shape drift").GetProperty("results")[0];
        return result.ValueKind == JsonValueKind.Null ? null : ReadShapeDrift(result);
    }

    private static Db2ShapeDriftOptions ReadShapeDrift(JsonElement value) => new(
        value.GetProperty("horizontal").GetBoolean(),
        value.GetProperty("vertical").GetBoolean(),
        value.GetProperty("rate").GetInt16());

    public void UpdateObstacle(ObstacleSnapshot obstacle)
    {
        ArgumentNullException.ThrowIfNull(obstacle);
        ValidatePosition(obstacle.Minimum);
        ValidatePosition(obstacle.Maximum);
        if (!float.IsFinite(obstacle.Opacity) || obstacle.Opacity is < 0 or > 1)
            throw new ArgumentOutOfRangeException(nameof(obstacle));
        if (obstacle.Drift is not { Length: 2 } || obstacle.Drift.Any(value => !float.IsFinite(value)))
            throw new ArgumentException("Obstacle drift must contain two finite values.", nameof(obstacle));
        ExecuteBatch(new
        {
            version = 1,
            commands = new[]
            {
                new
                {
                    type = "update_obstacle",
                    obstacle = new
                    {
                        id = obstacle.Id,
                        minimum = obstacle.Minimum,
                        maximum = obstacle.Maximum,
                        color = obstacle.Color,
                        opacity = obstacle.Opacity,
                        drift = obstacle.Drift,
                        vision_policy = obstacle.VisionPolicy,
                        shot_policy = obstacle.ShotPolicy,
                    },
                },
            },
        }, "update obstacle");
    }

    public void RemoveObstacle(uint id) => ExecuteBatch(
        new { version = 1, commands = new[] { new { type = "remove_obstacle", id } } }, "remove obstacle");

    public void RemoveObstacles(IReadOnlyList<uint> ids) => ExecuteBatch(
        new { version = 1, commands = ids.Select(id => new { type = "remove_obstacle", id }).ToArray() },
        "remove obstacles");

    public int? RemoveNativeRandomObstacles()
    {
        var result = ExecuteBatchForResult(
            new { version = 1, commands = new[] { new { type = "remove_native_random_obstacles" } } },
            "remove native random obstacles").GetProperty("results")[0];
        return result.ValueKind == JsonValueKind.Null ? null : result.GetInt32();
    }

    public void AddTeleporter(TeleporterSnapshot teleporter)
    {
        ValidateTeleporter(teleporter);
        ExecuteBatch(new
        {
            version = 1,
            commands = new[] { TeleporterPayload("add_teleporter", teleporter) },
        }, "add teleporter");
    }

    public void AddNativeTeleporter(NativeTeleporterOptions options) => ExecuteBatch(new
    {
        version = 1,
        commands = new[]
        {
            new
            {
                type = "add_native_teleporter",
                options = new
                {
                    kind = options.Kind.ToString().ToLowerInvariant(),
                    size = options.Size,
                    path = options.Path,
                    fixed_position = options.FixedPosition,
                    filters = new
                    {
                        teleport_vegetables = options.Filters.TeleportVegetables,
                        teleport_corpses = options.Filters.TeleportCorpses,
                        teleport_heterotrophs = options.Filters.TeleportHeterotrophs,
                    },
                    poll_interval = options.PollInterval,
                    capacity = options.Capacity,
                },
            },
        },
    }, "add original teleporter");

    public void DragNativeTeleporter(uint id, float[] center) => ExecuteBatch(
        new { version = 1, commands = new[] { new { type = "drag_native_teleporter", id, center } } }, "drag original teleporter");

    public void UpdateTeleporter(TeleporterSnapshot teleporter)
    {
        ValidateTeleporter(teleporter);
        ExecuteBatch(new
        {
            version = 1,
            commands = new[] { TeleporterPayload("update_teleporter", teleporter) },
        }, "update teleporter");
    }

    public void RemoveTeleporter(uint id) => ExecuteBatch(
        new { version = 1, commands = new[] { new { type = "remove_teleporter", id } } }, "remove teleporter");

    private static object TeleporterPayload(string command, TeleporterSnapshot teleporter)
    {
        var mode = teleporter.Mode.Trim().ToLowerInvariant();
        return new
        {
            type = command,
            id = teleporter.Id,
            center = teleporter.Center,
            radius = teleporter.Radius,
            destination = teleporter.Destination,
            random_destination = teleporter.RandomDestination,
            width = teleporter.Width ?? teleporter.Radius * 2f,
            height = teleporter.Height ?? teleporter.Radius * 2f,
            color = teleporter.Color,
            velocity = teleporter.Velocity,
            path = teleporter.Path,
            inbound_path = teleporter.InboundPath,
            outbound_path = teleporter.OutboundPath,
            inbound = mode == "inbound" || (mode == "intrasim" && teleporter.Local && teleporter.Inbound),
            outbound = mode == "outbound",
            local = mode == "intrasim",
            internet = mode == "internet",
            drift_horizontal = teleporter.DriftHorizontal,
            drift_vertical = teleporter.DriftVertical,
            fixed_position = teleporter.FixedPosition,
            highlight = teleporter.Highlight,
            filters = new
            {
                teleport_vegetables = teleporter.TeleportVegetables,
                teleport_corpses = teleporter.TeleportCorpses,
                teleport_heterotrophs = teleporter.TeleportHeterotrophs,
            },
            respect_shapes = teleporter.RespectShapes,
            sent = teleporter.Sent,
            received = teleporter.Received,
            poll_interval = teleporter.PollInterval,
            capacity = teleporter.Capacity,
            poll_countdown = teleporter.PollCountdown,
            backflow_limit = teleporter.BackflowLimit,
        };
    }

    private static void ValidateTeleporter(TeleporterSnapshot teleporter)
    {
        ArgumentNullException.ThrowIfNull(teleporter);
        ValidatePosition(teleporter.Center);
        ValidatePosition(teleporter.Destination);
        if (!float.IsFinite(teleporter.Radius) || teleporter.Radius <= 0)
            throw new ArgumentOutOfRangeException(nameof(teleporter));
        if (teleporter.Width is { } width && (!float.IsFinite(width) || width <= 0)
            || teleporter.Height is { } height && (!float.IsFinite(height) || height <= 0))
            throw new ArgumentOutOfRangeException(nameof(teleporter), "Teleporter dimensions must be finite and positive.");
        if (teleporter.PollInterval == 0 || teleporter.Capacity <= 0)
            throw new ArgumentOutOfRangeException(nameof(teleporter));
        if (teleporter.Internet || teleporter.Mode.Trim().ToLowerInvariant() is not ("intrasim" or "inbound" or "outbound"))
            throw new ArgumentException("Only local and file teleporters can be edited.", nameof(teleporter));
    }

    public void AddFileTeleporter(FileTeleporterSnapshot teleporter)
    {
        teleporter = ValidateFileTeleporter(teleporter);
        ExecuteBatch(new
        {
            version = 1,
            commands = new[] { new { type = "add_file_teleporter", teleporter = FileTeleporterPayload(teleporter) } },
        }, "add file teleporter");
    }

    public void UpdateFileTeleporter(FileTeleporterSnapshot teleporter)
    {
        teleporter = ValidateFileTeleporter(teleporter);
        ExecuteBatch(new
        {
            version = 1,
            commands = new[] { new { type = "update_file_teleporter", teleporter = FileTeleporterPayload(teleporter) } },
        }, "update file teleporter");
    }

    public void RemoveFileTeleporter(uint id) => ExecuteBatch(
        new { version = 1, commands = new[] { new { type = "remove_file_teleporter", id } } }, "remove file teleporter");

    public void RemoveTeleporters(IReadOnlyList<uint> teleporterIds, IReadOnlyList<uint> fileTeleporterIds) => ExecuteBatch(
        new
        {
            version = 1,
            commands = teleporterIds.Select(id => new { type = "remove_teleporter", id })
                .Concat(fileTeleporterIds.Select(id => new { type = "remove_file_teleporter", id })).ToArray(),
        }, "remove teleporters");

    private static object FileTeleporterPayload(FileTeleporterSnapshot teleporter) => new
    {
        id = teleporter.Id,
        center = teleporter.Center,
        radius = teleporter.Radius,
        inbound_path = teleporter.InboundPath,
        outbound_path = teleporter.OutboundPath,
        poll_interval = teleporter.PollInterval,
        poll_countdown = teleporter.PollCountdown,
        capacity = teleporter.Capacity,
        filters = new
        {
            teleport_vegetables = teleporter.Filters.TeleportVegetables,
            teleport_corpses = teleporter.Filters.TeleportCorpses,
            teleport_heterotrophs = teleporter.Filters.TeleportHeterotrophs,
        },
        sent = teleporter.Sent,
        received = teleporter.Received,
    };

    private static FileTeleporterSnapshot ValidateFileTeleporter(FileTeleporterSnapshot teleporter)
    {
        ArgumentNullException.ThrowIfNull(teleporter);
        ValidatePosition(teleporter.Center);
        if (!float.IsFinite(teleporter.Radius) || teleporter.Radius <= 0)
            throw new ArgumentOutOfRangeException(nameof(teleporter));
        if (string.IsNullOrWhiteSpace(teleporter.InboundPath) && string.IsNullOrWhiteSpace(teleporter.OutboundPath))
            throw new ArgumentException("A file teleporter needs an inbound or outbound path.", nameof(teleporter));
        if (teleporter.PollInterval == 0 || teleporter.Capacity <= 0)
            throw new ArgumentOutOfRangeException(nameof(teleporter));
        var paths = FileTeleporterPaths.Create(teleporter.InboundPath, teleporter.OutboundPath);
        paths.ValidateExistingDirectories();
        return teleporter with
        {
            InboundPath = paths.InboundDirectory,
            OutboundPath = paths.OutboundDirectory,
        };
    }

    public void SetBrownianMotion(float value)
    {
        if (!float.IsFinite(value) || value < 0) throw new ArgumentOutOfRangeException(nameof(value));
        ExecuteBatch(new { version = 1, commands = new[] { new { type = "set_brownian_motion", value } } }, "set Brownian motion");
    }

    public ushort ResolveMemoryAddress(string name) => ResolveMemoryAddress(name, focus: null);

    public ushort ResolveMemoryAddress(string name, OrganismKey focus) =>
        ResolveMemoryAddress(name, (OrganismKey?)focus);

    private ushort ResolveMemoryAddress(string name, OrganismKey? focus)
    {
        var robot = focus is { } key ? new { slot = key.Slot, generation = key.Generation } : null;
        var result = ExecuteBatchForResult(new
        {
            version = 1,
            commands = new[] { new { type = "resolve_memory_address", name, focus = robot } },
        }, "resolve memory address");
        return result.GetProperty("results")[0].GetProperty("address").GetUInt16();
    }

    public void ExecuteRobots() => ExecuteBatch(new { version = 1, commands = new[] { new { type = "execute_robots" } } }, "execute robots");
    public OrganismKey? FindBestRobot(bool energyWeighting)
        => FindBestRobot(energyWeighting ? 100 : 0);

    public OrganismKey? FindBestRobot(int weightPercent)
    {
        if (weightPercent is < 0 or > 200) throw new ArgumentOutOfRangeException(nameof(weightPercent));
        var value = ExecuteBatchForResult(new { version = 1, commands = new[] { new { type = "find_best_robot", weight_percent = weightPercent } } }, "find best robot")
            .GetProperty("results")[0];
        return value.ValueKind == JsonValueKind.Null ? null : ReadKey(value);
    }
    public RobotSelectionResult SelectBestRobot(int fallbackWeight)
    {
        EnsureAlive();
        if (fallbackWeight is < 0 or > 200) throw new ArgumentOutOfRangeException(nameof(fallbackWeight));
        var mode = Snapshot().LocalMode;
        var canRestart = mode.Status == LocalModeStatus.Running
            && mode.Kind == LocalModeKind.Zerobot && mode.Evolution?.Phase == "evolving";
        // Sample the same Single Timer/Long seed as automatic staged restarts,
        // but the engine stores/uses it only when this action actually restarts.
        ulong? restartSeed = canRestart ? NativeTimerSeed() : null;
        var value = ExecuteBatchForResult(new { version = 1, commands = new[] {
            new { type = "select_best_robot", weight_percent = fallbackWeight, restart_seed = restartSeed }
        } }, "select best robot").GetProperty("results")[0];
        var selected = value.GetProperty("selected");
        return new(selected.ValueKind == JsonValueKind.Null ? null : ReadKey(selected), value.GetProperty("restarted").GetBoolean())
        {
            EffectiveWeight = value.GetProperty("effective_weight").GetUInt16(),
        };
    }

    public void UpdateRecognitionFudging(int mode)
    {
        if (mode is < 0 or > 2) throw new ArgumentOutOfRangeException(nameof(mode));
        ExecuteBatch(new { version = 1, commands = new[] { new { type = "update_recognition_fudging", mode } } }, "update recognition fudging");
    }
    public void UpdateDisqualificationRules(int level)
    {
        if (level is < 0 or > 2) throw new ArgumentOutOfRangeException(nameof(level));
        ExecuteBatch(new { version = 1, commands = new[] { new { type = "update_disqualification_rules", level } } }, "update disqualification rules");
    }
    public void UpdateAdvancedMutationSettings(GlobalAdvancedMutationSettings settings, GlobalMainSettings main) =>
        ExecuteBatch(new { version = 1, commands = new[] { new {
            type = "update_advanced_mutation_settings", settings = NativeCommandSerializer.AdvancedMutation(settings, main),
        } } }, "update advanced mutation settings");

    public void UpdateMainRules(GlobalMainSettings settings) => ExecuteBatch(new { version = 1, commands = new[]
    {
        new { type = "update_main_rules", body_cutoff = settings.BodyCutoff, greedy_reproduction = settings.GreedyEnforcement },
    } }, "update global main rules");

    public void UpdateCostSettings(GlobalSimulationCostSettings settings) =>
        UpdateCostSettings(settings, null);

    public void UpdateCostSettings(GlobalSimulationCostSettings? settings, Db2CostPreset? preset)
    {
        if (settings is null && preset is null) return;
        ExecuteBatch(new { version = 1, commands = new[] { NativeCommandSerializer.CostSettingsCommand(settings, preset) } },
            "update simulation costs");
    }

    public void UpdateMutationSettings(MutationSettingsUpdate update) =>
        ApplyMutationSettings(update, null, null);

    public void UpdateGlobalMutationSettings(MutationSettingsUpdate update, GlobalAdvancedMutationSettings? advanced, GlobalMainSettings main) =>
        ApplyMutationSettings(update, advanced, main);

    private void ApplyMutationSettings(MutationSettingsUpdate update, GlobalAdvancedMutationSettings? advanced, GlobalMainSettings? main)
    {
        ValidateMutationSettings(update);
        ExecuteBatch(NativeCommandSerializer.CreateMutationSettingsBatch(update, advanced, main), "update mutation settings");
    }

    private static void ValidateMutationSettings(MutationSettingsUpdate update)
    {
        ArgumentNullException.ThrowIfNull(update);
        if (!float.IsFinite(update.GlobalMultiplier) || update.GlobalMultiplier is < 0 or > 100)
            throw new ArgumentOutOfRangeException(nameof(update));
        if (update.SpeciesRates.Any(value => !float.IsFinite(value.Rate) || value.Rate is < 0 or > 100))
            throw new ArgumentOutOfRangeException(nameof(update));
    }

    public void UpdateOrganismMutationProfile(uint slot, uint generation, MutationProfileUpdate profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ExecuteBatch(
            NativeCommandSerializer.CreateOrganismMutationProfileBatch(
                new OrganismKey(slot, generation), profile),
            "update organism mutation profile");
    }

    public void SetShotDecay(bool energy, bool doNotDecay) => ExecuteBatch(
        new { version = 1, commands = new[] { new { type = "set_shot_decay", energy, do_not_decay = doNotDecay } } },
        "update shot decay");

    public void SetTiesEnabled(bool enabled) => ExecuteBatch(
        new { version = 1, commands = new[] { new { type = "set_ties_enabled", enabled } } },
        "update tie policy");

    public void SetSpeciesColor(uint species, uint color) => ExecuteBatch(
        NativeCommandSerializer.CreateSpeciesColorBatch(species, color),
        "change species color");

    public void SetOrganismColor(uint slot, uint generation, uint color) => ExecuteBatch(
        new { version = 1, commands = new[] { new { type = "set_organism_color", slot, generation, color } } },
        "change robot color");

    public void MakeNewSpecies(uint slot, uint generation, string name, uint color)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ExecuteBatch(new { version = 1, commands = new[] { new { type = "make_new_species", slot, generation, name, color } } }, "make new species");
    }

    public string ForkRobotAndDescendants(uint slot, uint generation) => ExecuteBatchForResult(
        new { version = 1, commands = new[] { new { type = "fork_robot_and_descendants", slot, generation } } },
        "fork robot and descendants").GetProperty("results")[0].GetProperty("name").GetString()
        ?? throw new InvalidDataException("Native engine returned an empty founder name.");
    public bool RenameRobotFounder(uint slot, uint generation, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return ExecuteBatchForResult(
            new { version = 1, commands = new[] { new { type = "rename_robot_founder", slot, generation, name } } },
            "rename saved robot").GetProperty("results")[0].GetBoolean();
    }

    public void UpdateLegacyRestrictions(bool robotFixingAllowed, bool asexualReproductionAllowed) => ExecuteBatch(
        new { version = 1, commands = new[] { new { type = "update_legacy_restrictions", robot_fixing_allowed = robotFixingAllowed, asexual_reproduction_allowed = asexualReproductionAllowed } } },
        "update legacy restrictions");

    public void ConfigurePlayerBot(PlayerBotConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        foreach (var binding in config.Bindings) binding.Validate();
        ExecuteBatch(new
        {
            version = 1,
            commands = new[]
            {
                new
                {
                    type = "configure_player_bot",
                    enabled = config.Enabled,
                    focus = OrganismPayload(config.Focus),
                    bindings = config.Bindings.Select(binding => new
                    {
                        key = binding.KeyCode,
                        memory_address = binding.MemoryAddress,
                        value = binding.Value,
                        invert = binding.Invert,
                    }).ToArray(),
                },
            },
        }, "configure PlayerBot");
    }

    public void SetPlayerBotKey(uint slot, uint generation, int keyCode, bool pressed)
    {
        if (keyCode is < 0 or > 65_535)
            throw new ArgumentOutOfRangeException(nameof(keyCode));
        ExecuteBatch(new
        {
            version = 1,
            commands = new[] { new { type = "set_player_bot_key", slot, generation, key = keyCode, pressed } },
        }, "update PlayerBot key state");
    }

    public void SetPlayerBotKeyState(int keyCode, bool pressed)
    {
        if (keyCode is < 0 or > 65_535)
            throw new ArgumentOutOfRangeException(nameof(keyCode));
        ExecuteBatch(new
        {
            version = 1,
            commands = new[] { new { type = "set_player_bot_key_state", key = keyCode, pressed } },
        }, "update PlayerBot key state");
    }

    public void SetPlayerBotTargets(OrganismKey? focus, IReadOnlyList<OrganismKey> highlights)
    {
        ExecuteBatch(new
        {
            version = 1,
            commands = new[] { new
            {
                type = "set_player_bot_targets",
                focus = focus is { } key ? new { slot = key.Slot, generation = key.Generation } : null,
                highlights = highlights.Select(value => new { slot = value.Slot, generation = value.Generation }).ToArray(),
            } },
        }, "update PlayerBot targets");
    }

    public void SetPlayerBotPointer(float[]? position)
    {
        if (position is not null) ValidatePosition(position);
        ExecuteBatch(new
        {
            version = 1,
            commands = new[] { new { type = "set_player_bot_pointer", position } },
        }, "update PlayerBot pointer");
    }

    public void SetOrganismMemory(uint slot, uint generation, ushort address, int value) => ExecuteBatch(
        new
        {
            version = 1,
            commands = new[] { new { type = "set_organism_memory", slot, generation, address, value } },
        }, "set organism memory");

    public void SetOrganismEnergy(uint slot, uint generation, int energy) => ExecuteBatch(
        new
        {
            version = 1,
            commands = new[] { new { type = "set_organism_energy", slot, generation, energy } },
        }, "set organism energy");

    public void SetNativeConsoleEnergy(OrganismKey focus, float energy) => ExecuteBatch(
        new
        {
            version = 1,
            commands = new[]
            {
                new { type = "set_native_console_energy", slot = focus.Slot, generation = focus.Generation, energy },
            },
        }, "set native console energy");

    public void UpdateRestrictionOptions(RestrictionOptions options) =>
        SendRestrictionOptions(options, "update_restriction_options", "update restriction options");

    public void ApplyNativeRestrictionOverwrites(RestrictionOptions options) =>
        SendRestrictionOptions(options, "apply_native_restriction_overwrites", "apply native restriction overwrites");

    private void SendRestrictionOptions(RestrictionOptions options, string command, string operation) => ExecuteBatch(
        new
        {
            version = 1,
            commands = new[]
            {
                new
                {
                    type = command,
                    options = new
                    {
                        non_repopulating = RestrictionColumnPayload(options.NonRepopulating),
                        repopulating = RestrictionColumnPayload(options.Repopulating),
                    },
                },
            },
        }, operation);

    public void ConfigureLocalMode(LocalModeConfig config)
    {
        EnsureAlive();
        ArgumentNullException.ThrowIfNull(config);
        ExecuteBatch(new
        {
            version = 1,
            commands = new[]
            {
                new
                {
                    type = "configure_local_mode",
                    config = new
                    {
                        kind = ModeKindName(config.Kind),
                        preset = PresetName(config.Preset),
                        workflow = config.Workflow == LeagueWorkflow.PopulationSeeding
                            ? "population_seeding" : config.Workflow.ToString().ToLowerInvariant(),
                        entrant_order = config.EntrantOrder,
                        initial_ladder = config.InitialLadder,
                        seeding_opponent = config.Workflow == LeagueWorkflow.PopulationSeeding ? null : config.SeedingOpponent,
                        finish_with_ladder = config.FinishWithLadder,
                        staged_evolution = config.StagedEvolution is { } evolution ? new {
                            mode = evolution.Mode switch { EvolutionMode.Eco => "eco", EvolutionMode.Zerobot => "zerobot", _ => "simple_survival" },
                            source_dna = evolution.SourceDna, reduction_unit = evolution.ReductionUnit,
                            source_mutation_profile = evolution.SourceMutationProfile is null ? null : NativeCommandSerializer.MutationProfile(evolution.SourceMutationProfile),
                            cycle_length = evolution.CycleLength, normalize_dna_size = evolution.NormalizeDnaSize,
                            zerobot_initial_dna_length = evolution.ZerobotInitialDnaLength,
                            auto_graphs = evolution.AutoGraphs, fitness_weight = evolution.FitnessWeight,
                        } : null,
                        minimum_rounds = config.MinimumRounds,
                        maximum_rounds = config.MaximumRounds,
                        maximum_cycles = config.MaximumCycles,
                        maximum_population = config.MaximumPopulation,
                        restart_on_extinction = config.RestartOnExtinction,
                        energy_handicap = config.EnergyHandicap,
                        source_species = config.SourceSpecies,
                        selection_population_weight = config.SelectionPopulationWeight,
                        selection_energy_weight = config.SelectionEnergyWeight,
                        restrictions = new
                        {
                            prohibit_information_shots = config.Restrictions.ProhibitInformationShots,
                            prohibit_viruses = config.Restrictions.ProhibitViruses,
                            prohibit_sexual_reproduction = config.Restrictions.ProhibitSexualReproduction,
                            prohibit_cross_species_tie_transfer = config.Restrictions.ProhibitCrossSpeciesTieTransfer,
                            robot_fixing_allowed = config.Restrictions.RobotFixingAllowed,
                            asexual_reproduction_allowed = config.Restrictions.AsexualReproductionAllowed,
                        },
                    },
                },
            },
        }, "configure local mode");
        UpdateRestartClockPolicy(Snapshot().LocalMode);
    }

    public void StartLocalMode() => ExecuteBatch(
        new { version = 1, commands = new object[] { NativeRestartSeedCommand(), new { type = "start_local_mode" } } },
        "start local mode");

    public void RestartLocalMode() => ExecuteBatch(
        new { version = 1, commands = new object[] { NativeRestartSeedCommand(), new { type = "restart_local_mode" } } },
        "restart local mode");

    public void SetOrdinaryRestart(bool enabled) => ExecuteBatch(
        new { version = 1, commands = new[] { new { type = "set_ordinary_restart", enabled } } },
        "update ordinary simulation restart");

    public void FinishOrdinaryRestart() => ExecuteBatch(
        new { version = 1, commands = new[] { new { type = "finish_ordinary_restart" } } },
        "restart ordinary simulation");

    public NativeRestartSources ReadNativeRestartSources()
    {
        EnsureAlive();
        var result = ExecuteBatchForResult(
            new { version = 1, commands = new[] { new { type = "read_native_restart_sources" } } },
            "read original restart sources").GetProperty("results")[0];
        var sources = result.GetProperty("sources").EnumerateArray().Select(source => new NativeRestartSource(
            source.GetProperty("lineage_id").GetUInt64(),
            source.GetProperty("filename").GetString() ?? string.Empty,
            source.GetProperty("directory").GetString() ?? string.Empty)).ToArray();
        return new(result.GetProperty("requested").GetBoolean(), sources);
    }

    public bool HasUnresolvedNativeRepopulationSources()
    {
        EnsureAlive();
        return ExecuteBatchForResult(new { version = 1, commands = new[] { new { type = "has_unresolved_native_repopulation_sources" } } },
            "check original repopulation sources").GetProperty("results")[0].GetBoolean();
    }

    public int BindNativeRestartSources(IReadOnlyList<NativeRestartBinding> sources) =>
        BindNativeRestartSources(sources, preserveExisting: false);

    public int BindNativeRestartSources(IReadOnlyList<NativeRestartBinding> sources, bool preserveExisting)
    {
        EnsureAlive();
        var result = ExecuteBatchForResult(new
        {
            version = 1,
            commands = new[]
            {
                new
                {
                    type = "bind_native_restart_sources",
                    preserve_existing = preserveExisting,
                    sources,
                },
            },
        }, "bind original restart sources");
        return result.GetProperty("results")[0].GetInt32();
    }

    public void ResumeRestartMode() => ExecuteBatch(
        new { version = 1, commands = new object[] { NativeRestartSeedCommand(), new { type = "resume_restart_mode" } } },
        "resume restart mode");

    public void ClearRestartModeHiding() => ExecuteBatch(
        new { version = 1, commands = new[] { new { type = "clear_restart_mode_hiding" } } },
        "clear restart mode hiding");

    public void AdjudicateLocalRound(uint? winner, string reason)
    {
        EnsureAlive();
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        ExecuteBatch(new
        {
            version = 1,
            commands = new object[] { NativeRestartSeedCommand(), new { type = "adjudicate_local_round", winner, reason } },
        }, "adjudicate local round");
    }

    public void SetOrganismAim(uint slot, uint generation, int aim) => ExecuteBatch(
        new { version = 1, commands = new[] { new { type = "set_organism_aim", slot, generation, aim } } },
        "set organism aim");

    public void ConfigureNativePostDnaMemoryWatch(ulong requestId, OrganismKey? focus, bool captureMemory) => ExecuteBatch(new
    {
        version = 1,
        commands = new[] { new
        {
            type = "configure_native_post_dna_memory_watch", request_id = requestId,
            focus = OrganismPayload(focus), capture_memory = captureMemory,
        } },
    }, "configure post-DNA memory");

    public void ConfigureGeneActivationWatch(ulong watchId, bool enabled, OrganismKey? focus) => ExecuteBatch(new
    {
        version = 1,
        commands = new[] { new { type = "configure_gene_activation_watch", watch_id = watchId, enabled, focus = OrganismPayload(focus) } },
    }, "configure gene activations");

    public void ConfigureGraphSampling(GraphSamplingSettings settings) => ExecuteBatch(new
    {
        version = 1,
        commands = new[] { new { type = "configure_graph_sampling", settings = new
        {
            selective = settings.Selective,
            generational = settings.Generational,
            slow = settings.Slow,
        } } },
    }, "configure graph sampling");

    public NativeGraphRecordingState ReadNativeGraphRecording()
    {
        EnsureAlive();
        var result = ExecuteBatchForResult(
            new { version = 1, commands = new[] { new { type = "read_native_graph_recording" } } },
            "read original graph recording").GetProperty("results")[0];
        var graphs = result.GetProperty("graphs").EnumerateArray().Select(row => new NativeGraphRecordingRow(
            row.GetProperty("graph_index").GetInt32(),
            row.GetProperty("enabled").GetBoolean(),
            row.GetProperty("counter").GetInt32())).ToArray();
        return new(result.GetProperty("run_stamp").GetString() ?? string.Empty, graphs);
    }

    public void UpdateNativeGraphRecording(string? runStamp, IReadOnlyList<NativeGraphRecordingRow> graphs)
    {
        EnsureAlive();
        ArgumentNullException.ThrowIfNull(graphs);
        ExecuteBatch(new
        {
            version = 1,
            commands = new[] { new
            {
                type = "update_native_graph_recording",
                run_stamp = runStamp,
                graphs = graphs.Select(row => new
                {
                    graph_index = row.GraphIndex, enabled = row.Enabled, counter = row.Counter,
                }).ToArray(),
            } },
        }, "update original graph recording");
    }

    public NativeGraphLayoutState ReadNativeGraphLayout()
    {
        EnsureAlive();
        var result = ExecuteBatchForResult(
            new { version = 1, commands = new[] { new { type = "read_native_graph_layout" } } },
            "read original graph layout").GetProperty("results")[0];
        return result.Deserialize<NativeGraphLayoutState>(NativeRecordingJson)
            ?? throw new InvalidDataException("The original graph layout result is missing.");
    }

    public void UpdateNativeGraphLayout(IReadOnlyList<NativeGraphLayoutRow> graphs,
        IReadOnlyList<NativeGraphCustomQuery>? customQueries = null)
    {
        EnsureAlive();
        ArgumentNullException.ThrowIfNull(graphs);
        ExecuteBatch(new
        {
            version = 1,
            commands = new[] { new
            {
                type = "update_native_graph_layout",
                graphs = graphs.Select(row => new
                {
                    graph_index = row.GraphIndex, visible = row.Visible, left = row.Left, top = row.Top,
                }).ToArray(),
                custom_queries = customQueries?.Select(query => new { slot = query.Slot, expression = query.Expression }).ToArray() ?? [],
            } },
        }, "update original graph layout");
    }

    public void UpdateEnvironment(EnvironmentUpdate update)
    {
        ArgumentNullException.ThrowIfNull(update);
        ValidatePosition(update.Gravity);
        ExecuteBatch(NativeCommandSerializer.CreateEnvironmentBatch(update), "update environment");
        if (update.FieldSize is not null) CacheWorldDimensions(Snapshot());
    }

    public void UpdateLiveSettings(EnvironmentUpdate environment, MutationSettingsUpdate mutation) =>
        UpdateLiveSettings(environment, mutation, null, null);

    public void UpdateLiveSettings(EnvironmentUpdate environment, MutationSettingsUpdate mutation, GlobalSimulationCostSettings? costs) =>
        UpdateLiveSettings(environment, mutation, costs, null);

    public void UpdateLiveSettings(EnvironmentUpdate environment, MutationSettingsUpdate mutation,
        GlobalSimulationCostSettings? costs, Db2CostPreset? preset)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ValidatePosition(environment.Gravity);
        ValidateMutationSettings(mutation);
        ExecuteBatch(NativeCommandSerializer.CreateLiveSettingsBatch(environment, mutation, costs, preset), "update live settings");
        if (environment.FieldSize is not null) CacheWorldDimensions(Snapshot());
    }

    public void AcceptNativeAdvancedSettings(EnvironmentUpdate? environment, MutationSettingsUpdate? mutation,
        GlobalSimulationCostSettings? costs, Db2CostPreset? preset)
    {
        if (environment is not null) ValidatePosition(environment.Gravity);
        if (mutation is not null) ValidateMutationSettings(mutation);
        ExecuteBatch(NativeCommandSerializer.CreateLiveSettingsBatch(environment, mutation, costs, preset, acceptNativeDaylight: true),
            "apply native advanced settings");
        if (environment?.FieldSize is not null) CacheWorldDimensions(Snapshot());
    }

    private static OrganismKey ReadKey(JsonElement value) => new(
        value.GetProperty("slot").GetUInt32(),
        value.GetProperty("generation").GetUInt32());

    private static void ValidatePosition(float[] position)
    {
        ArgumentNullException.ThrowIfNull(position);
        if (position.Length != 2 || position.Any(value => !float.IsFinite(value)))
            throw new ArgumentException("Position must contain two finite coordinates.", nameof(position));
    }

    private static object? OrganismPayload(OrganismKey? key) => key is { } value
        ? new { slot = value.Slot, generation = value.Generation }
        : null;

    private static object RestrictionColumnPayload(RestrictionColumn value) => new
    {
        kill_multibot = value.KillMultibot,
        kill_disqualified = value.KillDisqualified,
        disable_chloroplasts = value.DisableChloroplasts,
        fixed_in_place = value.FixedInPlace,
        disable_vision = value.DisableVision,
        disable_dna = value.DisableDna,
        disable_reproduction = value.DisableReproduction,
        virus_immune = value.VirusImmune,
        disable_mutations = value.DisableMutations,
        disable_movement = value.DisableMovement,
    };

    private static string ModeKindName(LocalModeKind kind) => kind switch
    {
        LocalModeKind.Contest => "contest",
        LocalModeKind.SimpleSurvival => "simple_survival",
        LocalModeKind.EcoSurvival => "eco_survival",
        LocalModeKind.Zerobot => "zerobot",
        _ => "league",
    };

    private static string PresetName(LeaguePreset preset) => preset switch
    {
        LeaguePreset.F2 => "f2",
        LeaguePreset.F3 => "f3",
        LeaguePreset.Multibot => "multibot",
        LeaguePreset.ShortBot => "short_bot",
        LeaguePreset.SingleGene => "single_gene",
        LeaguePreset.SingleStore => "single_store",
        _ => "f1",
    };

    public WorldConfiguration ReadConfiguration()
    {
        EnsureAlive();
        var buffer = new NativeBuffer();
        ThrowIfFailed(NativeMethods.EngineConfigurationJson(_engine, ref buffer), "read world configuration");
        try { return NativeConfigurationParser.Parse(CopyBuffer(buffer)); }
        finally { NativeMethods.BufferFree(ref buffer); }
    }

    public EngineCapabilities Capabilities()
    {
        EnsureAlive();
        var buffer = new NativeBuffer();
        ThrowIfFailed(NativeMethods.EngineCapabilitiesJson(_engine, ref buffer), "read capabilities");
        try { return EngineCapabilities.FromJson(CopyBuffer(buffer)); }
        finally { NativeMethods.BufferFree(ref buffer); }
    }

    public string ReadRobotTagReport()
    {
        var result = ExecuteBatchForResult(new
        {
            version = 1,
            commands = new[] { new { type = "read_robot_tag_report" } },
        }, "read robot tag information");
        return result.GetProperty("results")[0].GetString()
            ?? throw new InvalidDataException("Native engine returned no robot tag information.");
    }

    public uint? ReadNativeSetupUniformState()
    {
        EnsureAlive();
        var state = NativeMethods.EngineNativeSetupUniformState(_engine);
        return state < 0 ? null : (uint)state;
    }

    public NativeSpeciesAppearance? StageNativeSpeciesAppearance(string filename, string dna, bool useOldColors)
    {
        EnsureAlive();
        return ReadStagedAppearance(_engine, filename, dna, useOldColors, null, _clock);
    }

    public static NativeSpeciesAppearance? StageNativeSetupAppearance(string filename, string dna, bool useOldColors,
        uint? uniformState = null, TimeProvider? timeProvider = null) =>
        ReadStagedAppearance(IntPtr.Zero, filename, dna, useOldColors, uniformState, timeProvider ?? TimeProvider.System);

    private static NativeSpeciesAppearance? ReadStagedAppearance(IntPtr engine, string filename, string dna, bool useOldColors,
        uint? uniformState, TimeProvider clock)
    {
        if (filename.Replace(".txt", string.Empty, StringComparison.Ordinal).Length == 0) return null;
        byte[] name;
        try { name = LegacyDnaText.Encode(filename); }
        catch (InvalidDataException) { return null; }

        var request = JsonSerializer.SerializeToUtf8Bytes(new
        {
            filename = name.Select(value => (int)value).ToArray(),
            dna,
            use_old_colors = useOldColors,
            cold_uniform_state = uniformState,
        });
        Exception? timerError = null;
        NativeSetupTimer callback = () =>
        {
            try { return (float)clock.GetLocalNow().TimeOfDay.TotalSeconds; }
            catch (Exception error)
            {
                timerError = error;
                return float.NaN;
            }
        };
        var buffer = new NativeBuffer();
        try
        {
            var status = NativeMethods.EngineStageNativeSpeciesAppearance(engine, request, (nuint)request.Length,
                Marshal.GetFunctionPointerForDelegate(callback), ref buffer);
            if (timerError is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(timerError).Throw();
            ThrowIfFailed(status, "stage native species appearance");
            var draft = JsonSerializer.Deserialize<NativeSpeciesAppearanceWire>(CopyBuffer(buffer), NativeAppearanceJson);
            if (draft is null) return null;
            if (draft.Skin is not { Length: 8 }) throw new InvalidDataException("Native species appearance has an invalid skin.");
            var points = new SkinPointSnapshot[4];
            for (var i = 0; i < points.Length; i++)
                points[i] = new SkinPointSnapshot(draft.Skin[2 * i] / 60f, 314 - 2 * draft.Skin[2 * i + 1]);
            return new NativeSpeciesAppearance(draft.Argb, points, draft.UniformState);
        }
        finally
        {
            GC.KeepAlive(callback);
            NativeMethods.BufferFree(ref buffer);
        }
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate float NativeSetupTimer();

    private static readonly JsonSerializerOptions NativeAppearanceJson = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    private sealed record NativeSpeciesAppearanceWire(uint Argb, short[] Skin, uint UniformState);

    public float? ReadNativeGaussianSpare()
    {
        EnsureAlive();
        var result = ExecuteBatchForResult(
            new { version = 1, commands = new[] { new { type = "read_native_gaussian_spare" } } },
            "read native Gaussian spare").GetProperty("results")[0];
        return result.ValueKind == JsonValueKind.Null ? null : result.GetSingle();
    }

    public byte ReadNativeSunChange()
    {
        EnsureAlive();
        return ExecuteBatchForResult(
            new { version = 1, commands = new[] { new { type = "read_native_sun_change" } } },
            "read native sun change").GetProperty("results")[0].GetByte();
    }

    public bool? ToggleNativeSun()
    {
        EnsureAlive();
        var result = ExecuteBatchForResult(
            new { version = 1, commands = new[] { new { type = "toggle_native_sun" } } },
            "toggle native sun").GetProperty("results")[0];
        return result.ValueKind == JsonValueKind.Null ? null : result.GetBoolean();
    }

    public NativeProcessCachesSnapshot ReadNativeProcessCaches()
    {
        EnsureAlive();
        var result = ExecuteBatchForResult(
            new { version = 1, commands = new[] { new { type = "read_native_process_caches" } } },
            "read native process caches").GetProperty("results")[0];
        return result.Deserialize<NativeProcessCachesSnapshot>()
            ?? throw new InvalidDataException("The native engine returned no process caches.");
    }

    public byte[] Save()
    {
        EnsureAlive();
        var buffer = new NativeBuffer();
        ThrowIfFailed(NativeMethods.EngineSave(_engine, ref buffer), "save simulation");
        try { return CopyBuffer(buffer); }
        finally { NativeMethods.BufferFree(ref buffer); }
    }

    public byte[] SaveWithoutRestartMode()
    {
        EnsureAlive();
        var buffer = new NativeBuffer();
        ThrowIfFailed(NativeMethods.EngineSaveWithoutRestartMode(_engine, ref buffer), "save simulation without restart mode");
        try { return CopyBuffer(buffer); }
        finally { NativeMethods.BufferFree(ref buffer); }
    }

    public byte[] SaveLegacy()
    {
        EnsureAlive();
        var buffer = new NativeBuffer();
        ThrowIfFailed(NativeMethods.EngineSaveLegacy(_engine, ref buffer), "save legacy simulation");
        try { return CopyBuffer(buffer); }
        finally { NativeMethods.BufferFree(ref buffer); }
    }

    public byte[] SaveWithoutMutations()
    {
        EnsureAlive();
        var buffer = new NativeBuffer();
        ThrowIfFailed(NativeMethods.EngineSaveWithoutMutations(_engine, ref buffer), "save simulation without mutations");
        try { return CopyBuffer(buffer); }
        finally { NativeMethods.BufferFree(ref buffer); }
    }

    public byte[] SaveLegacyWithoutMutationDetails()
    {
        EnsureAlive();
        var buffer = new NativeBuffer();
        ThrowIfFailed(NativeMethods.EngineSaveLegacyWithoutMutationDetails(_engine, ref buffer), "save legacy simulation without mutation details");
        try { return CopyBuffer(buffer); }
        finally { NativeMethods.BufferFree(ref buffer); }
    }

    public int CaptureNativeLoadSeed(bool generateSeed)
    {
        EnsureAlive();
        return generateSeed ? (int)NativeTimerSeed() : unchecked((int)ReadConfiguration().Seed.GetValueOrDefault());
    }

    public void SetNativeSeedMetadata(int seed)
    {
        EnsureAlive();
        ThrowIfFailed(NativeMethods.EngineSetNativeSeedMetadata(_engine, seed), "set native load seed");
    }

    public void Load(byte[] save) => LoadWithNativeSeed(save, 0);

    internal void LoadCampaignAttempt(string scenario, byte[] checkpoint, string sha256, string dna)
    {
        var command = new
        {
            type = "load_campaign_attempt",
            scenario,
            checkpoint = Array.ConvertAll(checkpoint, value => (int)value),
            sha256,
            dna,
        };
        ExecuteBatch(new { version = 1, commands = new[] { command } }, "start campaign mission");
        RefreshLoadedWorld();
    }

    internal void ContinueCampaignAttempt(string? dna)
    {
        ExecuteBatch(new { version = 1, commands = new[] { new { type = "continue_campaign_attempt", dna } } },
            "continue campaign mission");
        RefreshLoadedWorld();
    }

    internal void ManageDividedFen(DividedFenAction action)
    {
        var donor = action.Donor is { } cell ? new { slot = cell.Slot, generation = cell.Generation } : null;
        var command = new
        {
            type = "manage_divided_fen",
            action = new { kind = action.Kind, donor, route = action.Route, bank = action.Bank },
        };
        ExecuteBatch(new { version = 1, commands = new[] { command } }, "manage the Divided Fen");
    }

    public void LoadWithNativeSeed(byte[] save, int seed) => Load(save, seed, recovering: false);

    internal void LoadRecoveryArtifact(byte[] save) => Load(save, 0, recovering: true);

    private void Load(byte[] save, int seed, bool recovering)
    {
        EnsureAlive();
        ArgumentNullException.ThrowIfNull(save);
        if (save.Length == 0)
        {
            if (recovering) throw new RecoveryArtifactRejectedException("Save data is empty.");
            throw new InvalidDataException("Save data is empty.");
        }
        var status = seed == 0
            ? NativeMethods.EngineLoad(_engine, save, (nuint)save.Length)
            : NativeMethods.EngineLoadWithNativeSeed(_engine, save, (nuint)save.Length, seed);
        ThrowIfFailed(status, "load simulation", classifyRejectedRecovery: recovering);
        RefreshLoadedWorld();
    }

    private void RefreshLoadedWorld()
    {
        var loaded = Snapshot();
        CacheWorldDimensions(loaded);
        UpdateRestartClockPolicy(loaded.LocalMode);
    }

    private void CacheWorldDimensions(EngineSnapshot snapshot)
    {
        _worldWidth = snapshot.WorldSize[0];
        _worldHeight = snapshot.WorldSize[1];
    }

    public EngineSnapshot Snapshot()
    {
        EnsureAlive();
        var buffer = new NativeBuffer();
        var start = Stopwatch.GetTimestamp();
        ThrowIfFailed(NativeMethods.EngineSnapshotJson(_engine, ref buffer), "read snapshot");
        try
        {
            if (buffer.Data == IntPtr.Zero || buffer.Length == 0)
            {
                throw new InvalidDataException("Native engine returned an empty snapshot buffer.");
            }
            var bytes = new byte[checked((int)buffer.Length)];
            Marshal.Copy(buffer.Data, bytes, 0, bytes.Length);
            var transferMilliseconds = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            return NativeSnapshotParser.Parse(bytes, Backend) with { FfiTransferMilliseconds = transferMilliseconds };
        }
        finally
        {
            NativeMethods.BufferFree(ref buffer);
        }
    }

    public void Dispose()
    {
        if (_engine == IntPtr.Zero)
        {
            return;
        }
        NativeMethods.EngineDestroy(_engine);
        _engine = IntPtr.Zero;
        GC.SuppressFinalize(this);
    }

    private void EnsureAlive() => ObjectDisposedException.ThrowIf(_engine == IntPtr.Zero, this);

    private ulong NativeTimerSeed()
    {
        // VB6 Timer is a Single; assignment of Timer * 100 to Long rounds ties to even.
        float seconds = (float)_clock.GetLocalNow().TimeOfDay.TotalSeconds;
        return (ulong)Math.Round(seconds * 100f, MidpointRounding.ToEven);
    }

    private object NativeRestartSeedCommand()
    {
        // Keep the existing seed rounding and first clock read. AssignSkin's
        // parameterless Randomize also needs the original, unrounded Single.
        float seconds = (float)_clock.GetLocalNow().TimeOfDay.TotalSeconds;
        var seed = (ulong)Math.Round(seconds * 100f, MidpointRounding.ToEven);
        return _sampleClassicSkinClock
            ? new { type = "set_native_restart_seed", seed, skin_timer_seconds = new[] {
                seconds, (float)_clock.GetLocalNow().TimeOfDay.TotalSeconds } }
            : new { type = "set_native_restart_seed", seed };
    }

    private void UpdateRestartClockPolicy(LocalModeSnapshot mode)
    {
        _sampleRestartClockPerCycle = mode.Evolution is not null
            || mode.Configuration is { Workflow: not LeagueWorkflow.Direct };
        _sampleClassicSkinClock = mode.Configuration?.Workflow == LeagueWorkflow.PopulationSeeding;
    }

    private void ExecuteBatch(object batch, string operation)
    {
        _ = ExecuteBatchForResult(batch, operation);
    }

    private JsonElement ExecuteBatchForResult(object batch, string operation)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(batch);
        var buffer = new NativeBuffer();
        ThrowIfFailed(NativeMethods.EngineCommandBatch(_engine, bytes, (nuint)bytes.Length, ref buffer), operation);
        try
        {
            using var document = JsonDocument.Parse(CopyBuffer(buffer));
            return document.RootElement.Clone();
        }
        finally { NativeMethods.BufferFree(ref buffer); }
    }

    private static byte[] CopyBuffer(NativeBuffer buffer)
    {
        if (buffer.Data == IntPtr.Zero || buffer.Length == 0)
        {
            throw new InvalidDataException("Native engine returned an empty owned buffer.");
        }
        var bytes = new byte[checked((int)buffer.Length)];
        Marshal.Copy(buffer.Data, bytes, 0, bytes.Length);
        return bytes;
    }

    public uint AddBiomeZone(BiomeZoneSnapshot zone)
    {
        EnsureAlive();
        ArgumentNullException.ThrowIfNull(zone);
        object kindPayload = zone.Kind switch
        {
            "thermal_vent" => new { kind = "thermal_vent", energy_per_tick = zone.EnergyPerTick > 0 ? zone.EnergyPerTick : 24f },
            "fluid_current" => new { kind = "fluid_current", force = zone.Force is { Length: 2 } ? zone.Force : new[] { 1.6f, 0f } },
            "viscosity_zone" => new { kind = "viscosity_zone", drag_multiplier = Math.Max(1f, zone.DragMultiplier) },
            "toxin_pocket" => new { kind = "toxin_pocket", damage_per_tick = Math.Max(0, zone.DamagePerTick), waste_per_tick = Math.Max(0, zone.WastePerTick) },
            _ => new { kind = "light_zone", intensity = zone.Intensity > 0 ? zone.Intensity : 1.2f },
        };
        var result = ExecuteBatchForResult(new
        {
            version = 1,
            commands = new[]
            {
                new
                {
                    type = "add_biome_zone",
                    zone = new
                    {
                        id = zone.Id,
                        label = zone.Label,
                        center = zone.Center,
                        radius = zone.Radius,
                        color = zone.Color,
                        zone = kindPayload,
                    },
                },
            },
        }, "add biome zone");
        return result.GetProperty("results")[0].GetProperty("id").GetUInt32();
    }

    public bool RemoveBiomeZone(uint id)
    {
        EnsureAlive();
        var result = ExecuteBatchForResult(new
        {
            version = 1,
            commands = new[] { new { type = "remove_biome_zone", id } },
        }, "remove biome zone");
        return result.GetProperty("results")[0].GetProperty("removed").GetBoolean();
    }

    public void ClearBiomeZones()
    {
        EnsureAlive();
        ExecuteBatch(new
        {
            version = 1,
            commands = new[] { new { type = "clear_biome_zones" } },
        }, "clear biome zones");
    }

    public int ApplyMutagenBrush(float[] center, float radius, uint intensity = 2)
    {
        EnsureAlive();
        ValidatePosition(center);
        var result = ExecuteBatchForResult(new
        {
            version = 1,
            commands = new[]
            {
                new { type = "apply_mutagen_brush", center, radius, intensity },
            },
        }, "apply mutagen brush");
        return result.GetProperty("results")[0].GetProperty("mutated").GetInt32();
    }

    public int DropNutrientPellet(float[] position, int energy = 3_500, uint count = 3)
    {
        EnsureAlive();
        ValidatePosition(position);
        var result = ExecuteBatchForResult(new
        {
            version = 1,
            commands = new[]
            {
                new { type = "drop_nutrient_pellet", position, energy, count },
            },
        }, "drop nutrient pellet");
        return result.GetProperty("results")[0].GetProperty("spawned").GetInt32();
    }

    public LineageObservatorySnapshot ReadLineageObservatory()
    {
        EnsureAlive();
        var result = ExecuteBatchForResult(new
        {
            version = 1,
            commands = new[] { new { type = "read_lineage_observatory" } },
        }, "read lineage observatory");
        var entry = result.GetProperty("results")[0];
        var milestones = new List<LineageMilestoneSnapshot>();
        if (entry.TryGetProperty("milestones", out var msArray) && msArray.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in msArray.EnumerateArray())
            {
                var org = item.GetProperty("organism");
                milestones.Add(new LineageMilestoneSnapshot(
                    item.GetProperty("id").GetUInt64(),
                    item.GetProperty("tick").GetUInt64(),
                    item.GetProperty("lineage_id").GetUInt64(),
                    item.TryGetProperty("parent_lineage_id", out var p) && p.ValueKind == JsonValueKind.Number ? p.GetUInt64() : null,
                    item.GetProperty("species_name").GetString() ?? "Unknown",
                    new OrganismKey(org.GetProperty("slot").GetUInt32(), org.GetProperty("generation").GetUInt32()),
                    item.GetProperty("kind").GetString() ?? "milestone",
                    item.GetProperty("description").GetString() ?? string.Empty,
                    item.GetProperty("mutation_count").GetUInt64(),
                    item.GetProperty("dna_length").GetInt32(),
                    item.GetProperty("has_checkpoint").GetBoolean()));
            }
        }
        var tree = new List<LineageTreeNodeSnapshot>();
        if (entry.TryGetProperty("tree", out var treeArray) && treeArray.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in treeArray.EnumerateArray())
            {
                var kinds = new List<string>();
                if (item.TryGetProperty("milestones", out var kArr) && kArr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var k in kArr.EnumerateArray())
                        if (k.GetString() is { } s) kinds.Add(s);
                }
                tree.Add(new LineageTreeNodeSnapshot(
                    item.GetProperty("lineage_id").GetUInt64(),
                    item.TryGetProperty("parent_lineage_id", out var p) && p.ValueKind == JsonValueKind.Number ? p.GetUInt64() : null,
                    item.GetProperty("species_name").GetString() ?? "Unknown",
                    item.GetProperty("first_tick").GetUInt64(),
                    item.GetProperty("living_count").GetInt32(),
                    item.GetProperty("max_mutations").GetUInt64(),
                    item.GetProperty("sample_dna_length").GetInt32(),
                    kinds));
            }
        }
        return new LineageObservatorySnapshot(milestones, tree);
    }

    public void RestoreLineageMilestone(ulong milestoneId)
    {
        EnsureAlive();
        ExecuteBatch(new
        {
            version = 1,
            commands = new[] { new { type = "restore_lineage_milestone", milestone_id = milestoneId } },
        }, "restore lineage milestone");
    }

    private static void ThrowIfFailed(DbStatus status, string operation, bool classifyRejectedRecovery = false)
    {
        if (status == DbStatus.Ok) return;
        var detail = "No error detail was provided.";
        var buffer = new NativeBuffer();
        if (NativeMethods.LastErrorJson(ref buffer) == DbStatus.Ok && buffer.Data != IntPtr.Zero)
        {
            try
            {
                using var document = JsonDocument.Parse(CopyBuffer(buffer));
                var error = document.RootElement;
                detail = error.GetProperty("message").GetString() ?? detail;
                if (status == DbStatus.EngineError && error.TryGetProperty("code", out var code))
                {
                    if (classifyRejectedRecovery && code.ValueEquals("invalid_save_data"))
                        throw new RecoveryArtifactRejectedException(detail);
                    if (code.ValueEquals("missing_native_repopulation_source")
                        && error.TryGetProperty("lineage_id", out var lineage) && lineage.TryGetUInt64(out var lineageId)
                        && error.TryGetProperty("filename", out var filename) && filename.GetString() is { } name
                        && error.TryGetProperty("directory", out var directory) && directory.GetString() is { } folder)
                        throw new MissingNativeRepopulationSourceException(detail, new(lineageId, name, folder));
                }
            }
            finally { NativeMethods.BufferFree(ref buffer); }
        }
        throw new InvalidOperationException($"Native engine could not {operation}; status {(int)status} ({status}). {detail}");
    }

    private enum DbStatus
    {
        Ok = 0,
        NullPointer = 1,
        InvalidUtf8 = 2,
        InvalidConfig = 3,
        EngineError = 4,
        InvalidCommand = 5,
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeBuffer
    {
        public IntPtr Data;
        public nuint Length;
        public nuint Capacity;
    }

    private static partial class NativeMethods
    {
        [LibraryImport(LibraryName, EntryPoint = "db_engine_create")]
        internal static partial DbStatus EngineCreate(byte[] config, nuint configLength, out IntPtr engine);

        [LibraryImport(LibraryName, EntryPoint = "db_engine_backend")]
        internal static partial int EngineBackend(IntPtr engine);

        [LibraryImport(LibraryName, EntryPoint = "db_engine_destroy")]
        internal static partial DbStatus EngineDestroy(IntPtr engine);

        [LibraryImport(LibraryName, EntryPoint = "db_engine_tick")]
        internal static partial DbStatus EngineTick(IntPtr engine);

        [LibraryImport(LibraryName, EntryPoint = "db_engine_import_dna")]
        internal static partial DbStatus EngineImportDna(IntPtr engine, byte[] dna, nuint dnaLength);

        [LibraryImport(LibraryName, EntryPoint = "db_engine_native_setup_uniform_state")]
        internal static partial int EngineNativeSetupUniformState(IntPtr engine);

        [LibraryImport(LibraryName, EntryPoint = "db_engine_stage_native_species_appearance")]
        internal static partial DbStatus EngineStageNativeSpeciesAppearance(IntPtr engine, byte[] request, nuint requestLength,
            IntPtr sampleTimer, ref NativeBuffer buffer);

        [LibraryImport(LibraryName, EntryPoint = "db_engine_command_batch")]
        internal static partial DbStatus EngineCommandBatch(IntPtr engine, byte[] commands, nuint commandLength, ref NativeBuffer buffer);

        [LibraryImport(LibraryName, EntryPoint = "db_engine_capabilities_json")]
        internal static partial DbStatus EngineCapabilitiesJson(IntPtr engine, ref NativeBuffer buffer);

        [LibraryImport(LibraryName, EntryPoint = "db_engine_configuration_json")]
        internal static partial DbStatus EngineConfigurationJson(IntPtr engine, ref NativeBuffer buffer);

        [LibraryImport(LibraryName, EntryPoint = "db_last_error_json")]
        internal static partial DbStatus LastErrorJson(ref NativeBuffer buffer);

        [LibraryImport(LibraryName, EntryPoint = "db_engine_save")]
        internal static partial DbStatus EngineSave(IntPtr engine, ref NativeBuffer buffer);

        [LibraryImport(LibraryName, EntryPoint = "db_engine_save_without_restart_mode")]
        internal static partial DbStatus EngineSaveWithoutRestartMode(IntPtr engine, ref NativeBuffer buffer);

        [LibraryImport(LibraryName, EntryPoint = "db_engine_save_legacy")]
        internal static partial DbStatus EngineSaveLegacy(IntPtr engine, ref NativeBuffer buffer);

        [LibraryImport(LibraryName, EntryPoint = "db_engine_save_without_mutations")]
        internal static partial DbStatus EngineSaveWithoutMutations(IntPtr engine, ref NativeBuffer buffer);

        [LibraryImport(LibraryName, EntryPoint = "db_engine_save_legacy_without_mutation_details")]
        internal static partial DbStatus EngineSaveLegacyWithoutMutationDetails(IntPtr engine, ref NativeBuffer buffer);

        [LibraryImport(LibraryName, EntryPoint = "db_engine_load")]
        internal static partial DbStatus EngineLoad(IntPtr engine, byte[] save, nuint saveLength);

        [LibraryImport(LibraryName, EntryPoint = "db_engine_load_with_native_seed")]
        internal static partial DbStatus EngineLoadWithNativeSeed(IntPtr engine, byte[] save, nuint saveLength, int seed);

        [LibraryImport(LibraryName, EntryPoint = "db_engine_set_native_seed_metadata")]
        internal static partial DbStatus EngineSetNativeSeedMetadata(IntPtr engine, int seed);

        [LibraryImport(LibraryName, EntryPoint = "db_engine_snapshot_json")]
        internal static partial DbStatus EngineSnapshotJson(IntPtr engine, ref NativeBuffer buffer);

        [LibraryImport(LibraryName, EntryPoint = "db_buffer_free")]
        internal static partial DbStatus BufferFree(ref NativeBuffer buffer);
    }
}
