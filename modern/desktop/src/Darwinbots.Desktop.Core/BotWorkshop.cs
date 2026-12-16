using System.Globalization;

namespace Darwinbots.Desktop.Core;

public enum FounderStyle { Grazer, Roamer, SunCell }

/// <summary>A small set of executable starter behaviors, not a separate simulation.</summary>
public static class BotWorkshop
{
    public const int DefaultOffspringSharePercent = 35;
    public const int MinimumOffspringSharePercent = 10;
    public const int MaximumOffspringSharePercent = 90;
    public const int OffspringShareStep = 5;

    public static int SplitThreshold(FounderStyle style) => style == FounderStyle.SunCell ? 6_000 : 12_000;

    public static SpeciesImport Build(string name, FounderStyle style, int thrust, int startingEnergy, int splitThreshold) =>
        Build(name, style, thrust, startingEnergy, splitThreshold, DefaultOffspringSharePercent);

    public static SpeciesImport Build(string name, FounderStyle style, int thrust, int startingEnergy,
        int splitThreshold, int offspringSharePercent) =>
        Build(name, style, thrust, startingEnergy, splitThreshold, offspringSharePercent, null);

    public static SpeciesImport Build(string name, FounderStyle style, int thrust, int startingEnergy,
        int splitThreshold, int offspringSharePercent, WorkshopGeneRackRecipe? snapInGenes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (name.Length > 36 || name.Any(char.IsControl))
            throw new ArgumentException("Use a name up to 36 characters.", nameof(name));
        ArgumentOutOfRangeException.ThrowIfNegative(thrust);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(thrust, 60);
        ArgumentOutOfRangeException.ThrowIfLessThan(startingEnergy, 1_000);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(startingEnergy, 12_000);
        ArgumentOutOfRangeException.ThrowIfLessThan(splitThreshold, 4_000);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(splitThreshold, 24_000);
        ArgumentOutOfRangeException.ThrowIfLessThan(offspringSharePercent, MinimumOffspringSharePercent);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(offspringSharePercent, MaximumOffspringSharePercent);
        if (offspringSharePercent % OffspringShareStep != 0)
            throw new ArgumentOutOfRangeException(nameof(offspringSharePercent), "Use an offspring share in steps of 5 percent.");

        var move = thrust.ToString(CultureInfo.InvariantCulture);
        var behavior = style switch
        {
            FounderStyle.Grazer => $"""
                ' Follow the cell ahead; eat when close.
                cond
                  *.eye5 0 >
                  *.refeye *.myeye !=
                start
                  *.refveldx .dx store
                  *.refvelup {move} add .up store
                stop
                cond
                  *.eye5 50 >
                  *.refeye *.myeye !=
                start
                  -1 .shoot store
                  *.refvelup .up store
                stop
                cond
                  *.eye5 0 =
                  *.refeye *.myeye = or
                start
                  314 rnd .aimdx store
                stop
                """,
            FounderStyle.Roamer => $"""
                ' Swim forward while looking for food.
                cond
                  *.eye5 0 =
                  *.refeye *.myeye = or
                start
                  {move} .up store
                  100 rnd 50 sub .aimdx store
                stop
                cond
                  *.eye5 0 >
                  *.refeye *.myeye !=
                start
                  *.refvelup {move} add .up store
                stop
                cond
                  *.eye5 50 >
                  *.refeye *.myeye !=
                start
                  -1 .shoot store
                  *.refvelup .up store
                stop
                """,
            FounderStyle.SunCell => """
                ' Build light-harvesting machinery when light is available.
                cond
                  *.chlr *.light <
                start
                  160 .mkchlr store
                stop
                """,
            _ => throw new ArgumentOutOfRangeException(nameof(style)),
        };

        var divide = new DivideWhenFullGene(splitThreshold, offspringSharePercent);
        var dna = snapInGenes is { IsEmpty: false } rack
            ? ComposeClassicRpn(
                style == FounderStyle.SunCell || !rack.ReplacesPresetSwimmingAndFeeding ? behavior : string.Empty,
                rack.CompileWith(divide))
            : ComposeClassicRpn(behavior, divide);
        var plant = style == FounderStyle.SunCell;
        var color = style switch
        {
            FounderStyle.Grazer => 0xff57b6dfu,
            FounderStyle.Roamer => 0xffdaa768u,
            _ => 0xff81bf7bu,
        };
        return new(name.Trim(), dna, plant, color, 1, startingEnergy, 0, false, 1f)
        {
            MutationProfile = MutationProfileUpdate.Default,
        };
    }

    /// <summary>Use the ordinary native compiler without spawning or touching an open world.</summary>
    public static void ValidateGeneratedDna(SpeciesImport draft)
    {
        using var validator = new NativeEngineClient(backend: "Cpu", capacity: 4, seed: 1, vegetablePopulationCap: 4);
        var report = validator.ImportSpecies(draft with { InitialCount = 0 });
        if (report.CompatibilityWarnings.Count > 0)
            throw new InvalidDataException(string.Join("; ", report.CompatibilityWarnings));
        var cut = validator.Snapshot();
        if (!cut.NativeCycle.HasValue || cut.Population != 0)
            throw new InvalidOperationException("The isolated classic DNA check was not available.");
    }

    internal static string ComposeClassicRpn(string survivalProgram, params IWorkshopGene[] genes)
    {
        // Template source is trusted, but cards must each own their output and
        // leave the single program terminator to the composer.
        var slots = new HashSet<WorkshopGeneSlot>();
        var blocks = new List<string>(genes.Length);
        CheckBlock(survivalProgram);
        foreach (var gene in genes)
        {
            if (!slots.Add(gene.Slot))
                throw new InvalidOperationException($"Two Workshop cards write {gene.Slot}.");
            var block = gene.RenderClassicRpn();
            CheckBlock(block);
            blocks.Add(block);
        }
        return $"""
            {survivalProgram}

            {string.Join("\n\n", blocks)}
            end
            """;

        static void CheckBlock(string block)
        {
            foreach (var line in block.Split('\n'))
            {
                var comment = line.IndexOf('\'');
                var code = comment < 0 ? line : line[..comment];
                if (code.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
                    .Contains("end", StringComparer.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Only the Workshop composer may end the DNA program.");
            }
        }
    }
}

internal enum WorkshopGeneSlot
{
    Reproduction,
    Flagella,
    SwimHairs,
    AirBubbles,
    FamilySignal,
    SmellTrails,
    Flee,
    Cruising,
    Hunting,
    Harpoon,
    StretchyArm,
    SolarThief,
    Hibernation,
    Defense,
    VenomPoison,
    GlowDisguise,
    BodyStore,
    WasteFlush,
    Solar,
    PackNest,
    Tie,
    GeneBuddy,
    Virus,
    Budding,
}

internal interface IWorkshopGene
{
    WorkshopGeneSlot Slot { get; }
    string RenderClassicRpn();
}

internal sealed record DivideWhenFullGene(int EnergyThreshold, int OffspringSharePercent) : IWorkshopGene
{
    public WorkshopGeneSlot Slot => WorkshopGeneSlot.Reproduction;

    public string RenderClassicRpn()
    {
        var threshold = EnergyThreshold.ToString(CultureInfo.InvariantCulture);
        var share = OffspringSharePercent.ToString(CultureInfo.InvariantCulture);
        return $"""
            ' Share stored energy and body with an offspring.
            cond
              *.nrg {threshold} >
            start
              {share} .repro store
            stop
            """;
    }
}
