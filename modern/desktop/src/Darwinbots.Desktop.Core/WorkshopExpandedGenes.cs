namespace Darwinbots.Desktop.Core;

public enum WorkshopFlagellaPreset
{
    RearTail,
    RearTuft,
    TwinSideFins,
    OffsetCorkscrew,
    DualPole,
    PeritrichousRing,
    Custom,
}

public enum WorkshopFleeTrigger
{
    WhenHurt,
    WhenLargerCellAhead,
    Both,
}

/// <summary>
/// Grows real biological flagella mounted at gene-specified angles on the cell membrane.
/// Works seamlessly alongside existing swimming/hunting genes and can also beat autonomously.
/// </summary>
public sealed record FlagellaPropulsionGene(
    int Count,
    int MountAngle,
    int Spread,
    int BeatStrength,
    WorkshopFlagellaPreset Preset = WorkshopFlagellaPreset.RearTail)
{
    public static (int Count, int MountAngle, int Spread, int BeatStrength) PresetValues(WorkshopFlagellaPreset preset) =>
        preset switch
        {
            WorkshopFlagellaPreset.RearTuft => (3, 0, 110, 0),
            WorkshopFlagellaPreset.TwinSideFins => (2, 0, 380, 0),
            WorkshopFlagellaPreset.OffsetCorkscrew => (1, 220, 0, 12),
            WorkshopFlagellaPreset.DualPole => (2, 0, 628, 0),
            WorkshopFlagellaPreset.PeritrichousRing => (6, 0, 209, 0),
            _ => (1, 0, 0, 0),
        };

    public string CompileClassicRpn()
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(Count, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(Count, 6);
        ArgumentOutOfRangeException.ThrowIfLessThan(MountAngle, -628);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(MountAngle, 628);
        ArgumentOutOfRangeException.ThrowIfLessThan(Spread, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(Spread, 628);
        ArgumentOutOfRangeException.ThrowIfLessThan(BeatStrength, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(BeatStrength, 50);

        var beatLine = BeatStrength > 0
            ? FormattableString.Invariant($"\n  {BeatStrength} .flagbeat store")
            : string.Empty;

        return FormattableString.Invariant($"""
            ' Grow and position physical flagella on the cell membrane.
            ' Mount angle 0 = rear tail (forward boost), +/-314 = flanks (torque/strafe), 628 = nose (reverse).
            cond
              *.flagella {Count} !=
              *.flagangle {MountAngle} != or
              *.flagspread {Spread} != or
            start
              {Count} .flagella store
              {MountAngle} .flagangle store
              {Spread} .flagspread store{beatLine}
            stop
            """) + (BeatStrength > 0
                ? FormattableString.Invariant($"""

                ' Maintain steady flagellar propulsion beat.
                cond
                  *.flagbeat {BeatStrength} !=
                start
                  {BeatStrength} .flagbeat store
                stop
                """)
                : string.Empty);
    }
}

/// <summary>Turns away and sprints to safety when injured or confronted by a larger predator.</summary>
public sealed record FleeFromDangerGene(int EscapeThrust, int TurnAngle, WorkshopFleeTrigger Trigger)
{
    public string CompileClassicRpn(FamilyRecognitionGene? familyRecognition = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(EscapeThrust, 5);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(EscapeThrust, 60);
        ArgumentOutOfRangeException.ThrowIfLessThan(TurnAngle, 60);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(TurnAngle, 628);

        var notFamily = familyRecognition is null
            ? string.Empty
            : "\n  " + familyRecognition.FocusedTargetCondition(lookingForFamily: false);

        var condition = Trigger switch
        {
            WorkshopFleeTrigger.WhenHurt => "*.shflav 0 !=",
            WorkshopFleeTrigger.WhenLargerCellAhead => $"*.eye5 25 >\n  *.refbody *.body >{notFamily}",
            _ => "*.shflav 0 !=\n  *.eye5 25 > *.refbody *.body > and or",
        };

        return FormattableString.Invariant($"""
            ' Evade danger by turning away and bursting forward.
            cond
              {condition}
            start
              {TurnAngle} .aimdx store
              {EscapeThrust} .up store
            stop
            """);
    }
}

/// <summary>Stores surplus energy as body mass during abundance and burns body back into energy when starving.</summary>
public sealed record BodyFatStorageGene(int StoreAboveEnergy, int BurnBelowEnergy, int TransferAmount)
{
    public string CompileClassicRpn()
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(StoreAboveEnergy, 500);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(StoreAboveEnergy, 28_000);
        ArgumentOutOfRangeException.ThrowIfLessThan(BurnBelowEnergy, 100);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(BurnBelowEnergy, 20_000);
        ArgumentOutOfRangeException.ThrowIfLessThan(TransferAmount, 10);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(TransferAmount, 500);

        return FormattableString.Invariant($"""
            ' Store surplus energy into resilient body mass during feast times.
            cond
              *.nrg {StoreAboveEnergy} >
            start
              {TransferAmount} .strbody store
            stop

            ' Burn stored body mass back into emergency energy when starving.
            cond
              *.nrg {BurnBelowEnergy} <
              *.body 100 >
            start
              {TransferAmount} .fdbody store
            stop
            """);
    }
}

/// <summary>Synthesizes defensive poison and offensive paralyzing venom darts.</summary>
public sealed record VenomAndPoisonGene(int PoisonTarget, int VenomTarget, int EnergyReserve, bool FireVenomAtCloseRange)
{
    public string CompileClassicRpn(FamilyRecognitionGene? familyRecognition = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(PoisonTarget, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(PoisonTarget, 3_000);
        ArgumentOutOfRangeException.ThrowIfLessThan(VenomTarget, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(VenomTarget, 3_000);
        ArgumentOutOfRangeException.ThrowIfLessThan(EnergyReserve, 200);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(EnergyReserve, 24_000);

        var guard = familyRecognition is null ? string.Empty : "\n  " + familyRecognition.FocusedTargetCondition(lookingForFamily: false);
        var parts = new List<string>(3);
        if (PoisonTarget > 0)
        {
            parts.Add(FormattableString.Invariant($"""
                ' Build defensive poison that punishes biting predators.
                cond
                  *.nrg {EnergyReserve} >
                  *.poison {PoisonTarget} <
                start
                  15 .mkpoison store
                stop
                """));
        }
        if (VenomTarget > 0)
        {
            parts.Add(FormattableString.Invariant($"""
                ' Synthesize venom reserves for chemical counterattacks.
                cond
                  *.nrg {EnergyReserve} >
                  *.venom {VenomTarget} <
                start
                  15 .mkvenom store
                stop
                """));
        }
        if (FireVenomAtCloseRange && VenomTarget > 0)
        {
            parts.Add(FormattableString.Invariant($"""
                ' Fire a paralyzing venom dart at a nearby stranger.
                cond
                  *.eye5 45 >=
                  *.venom 20 >{guard}
                start
                  -3 .shoot store
                stop
                """));
        }
        return parts.Count > 0
            ? string.Join("\n\n", parts)
            : "' Toxic defense card enabled (set poison or venom target above 0).";
    }
}

/// <summary>Expels accumulated metabolic waste before it triggers Alzheimer's memory corruption.</summary>
public sealed record WasteFlushGene(int FlushAboveWaste)
{
    public string CompileClassicRpn()
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(FlushAboveWaste, 20);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(FlushAboveWaste, 390);

        return FormattableString.Invariant($"""
            ' Flush metabolic waste before it scrambles memory (Alzheimer's threshold = 400).
            cond
              *.waste {FlushAboveWaste} >
            start
              *.waste .shootval store
              -4 .shoot store
            stop
            """);
    }
}

/// <summary>Grows light-harvesting chloroplasts so any cell can supplement its diet with solar photosynthesis.</summary>
public sealed record SolarChloroplastGene(int TargetChloroplasts, int GrowthRate)
{
    public string CompileClassicRpn()
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(TargetChloroplasts, 50);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(TargetChloroplasts, 3_200);
        ArgumentOutOfRangeException.ThrowIfLessThan(GrowthRate, 10);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(GrowthRate, 320);

        return FormattableString.Invariant($"""
            ' Harvest sunlight by growing chloroplasts up to the target level.
            cond
              *.chlr {TargetChloroplasts} <
              *.light 0 >
            start
              {GrowthRate} .mkchlr store
            stop
            """);
    }
}

/// <summary>Copies a chosen gene into a viral packet and injects it into passing strangers.</summary>
public sealed record ViralInjectorGene(int GeneSlot, int FireProximity)
{
    public string CompileClassicRpn(FamilyRecognitionGene? familyRecognition = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(GeneSlot, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(GeneSlot, 12);
        ArgumentOutOfRangeException.ThrowIfLessThan(FireProximity, 5);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(FireProximity, 200);

        var guard = familyRecognition is null ? string.Empty : "\n  " + familyRecognition.FocusedTargetCondition(lookingForFamily: false);
        return FormattableString.Invariant($"""
            ' Package gene {GeneSlot} into a viral payload when idle.
            cond
              *.vtimer 0 =
            start
              {GeneSlot} .mkvirus store
            stop

            ' Inject the ready viral payload into a nearby non-family cell.
            cond
              *.vtimer 1 =
              *.eye5 {FireProximity} >={guard}
            start
              100 .vshoot store
            stop
            """);
    }
}
