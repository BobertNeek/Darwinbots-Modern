namespace Darwinbots.Desktop.Core;

public enum StartingMode
{
    StarterBotsAndVegetables,
    Zerobots,
    ZerobotsAndVegetables,
}

public enum ZerobotSustenance
{
    FeederReproducerVegetables,
    EnergyOnlyVegetables,
    PhotosyntheticZerobots,
    DisabledMetabolism,
    None,
}

public sealed record Db2ShapeCreationOptions(bool Black, bool Transparent, bool SeeThrough, bool AbsorbShots);

public sealed record WorldSetupOptions
{
    public StartingMode StartingMode { get; init; } = StartingMode.StarterBotsAndVegetables;
    [System.Text.Json.Serialization.JsonIgnore]
    public bool PreferPondView { get; init; }
    public ZerobotSustenance ZerobotSustenance { get; init; } = ZerobotSustenance.DisabledMetabolism;
    public bool AutomaticZerobotProgression { get; init; } = true;
    public bool OrdinaryRestartOnExtinction { get; init; }
    public string Backend { get; init; } = "Auto";
    public ulong Seed { get; init; } = 1;
    [System.Text.Json.Serialization.JsonIgnore]
    public float? NativeGaussianSpare { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public byte? NativeSunChange { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public NativeProcessCachesSnapshot? NativeProcessCaches { get; init; }
    public IReadOnlyList<string>? LegacySettingsFields { get; init; }
    public MutationSettingsUpdate MutationSettings { get; init; } = MutationSettingsUpdate.Default;
    public int PopulationCapacity { get; init; } = 25_000;
    public int VegetablePopulationCap { get; init; } = 500;
    public float WorldWidth { get; init; } = 16_000f;
    public float WorldHeight { get; init; } = 12_000f;
    public int? NativeFieldSize { get; init; }
    public Db2CostPreset? NativeCostPreset { get; init; }
    public GlobalSimulationCostSettings? SimulationCosts { get; init; }
    public int MetabolismCost { get; init; }
    public int VegetableEnergyPerTick { get; init; }
    public int SunlightEnergy { get; init; } = 100;
    public float[] Gravity { get; init; } = [0f, 0f];
    public float Drag { get; init; }
    public float BrownianMotion { get; init; } = 0.5f;
    public Db2PhysicsOptions Physics { get; init; } = Db2PhysicsOptions.Default;
    public Db2ShotOptions Shots { get; init; } = Db2ShotOptions.Default;
    public Db2CorpseDecayOptions CorpseDecay { get; init; } = new();
    public Db2WasteOptions Waste { get; init; } = new();
    public Db2VegetationOptions Vegetation { get; init; } = Db2VegetationOptions.Default;
    public Db2RecordingOptions Recording { get; init; } = new();
    public bool AutoSpeciation { get; init; }
    public float SpeciationGeneticDistancePercent { get; init; } = 20f;
    public bool ToroidalWorld { get; init; } = true;
    public bool ShapesVisible { get; init; }
    public Db2ShapeCreationOptions? ShapeCreation { get; init; }
    public Db2ShapeDriftOptions? ShapeDrift { get; init; }
    public bool FixedBotRadii { get; init; }
    public bool TiesEnabled { get; init; } = true;
    public bool RobotFixingAllowed { get; init; } = true;
    public bool AsexualReproductionAllowed { get; init; } = true;
    public IReadOnlyList<ObstacleSnapshot> Obstacles { get; init; } = [];
    public bool WrapX { get; init; } = true;
    public bool WrapY { get; init; } = true;
    public uint TicksPerUpdate { get; init; } = 1;
    public IReadOnlyList<SpeciesImport> Species { get; init; } = [];
    public GlobalSettings GlobalSettings { get; init; } = new();
    [System.Text.Json.Serialization.JsonIgnore]
    public GlobalSimulationCostSettings EffectiveSimulationCosts => SimulationCosts ?? GlobalSettings.Costs;
    public string? LoadSavePath { get; init; }
    public bool IsAutosaveRecovery { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public bool ResumeRestartMode { get; init; }

    [System.Text.Json.Serialization.JsonIgnore]
    public bool EnableOrdinaryRestartOnStart => OrdinaryRestartOnExtinction
        && LoadSavePath is null
        && StartingMode == StartingMode.StarterBotsAndVegetables
        && Species.Count > 0
        && !LegacySettingsAdapter.ReadRetainedFlag(LegacySettingsFields, LegacySettingsAdapter.ContestModeOffset);

    public int EffectiveMetabolismCost => StartingMode == StartingMode.StarterBotsAndVegetables
        ? MetabolismCost
        : ZerobotSustenance == ZerobotSustenance.DisabledMetabolism ? 0 : MetabolismCost;

    public EnvironmentUpdate ToEnvironmentUpdate() => new(
        EffectiveMetabolismCost,
        VegetableEnergyPerTick,
        SunlightEnergy,
        Gravity.ToArray(),
        Drag,
        BrownianMotion,
        Physics,
        Shots,
        Vegetation,
        AutoSpeciation,
        SpeciationGeneticDistancePercent,
        ToroidalWorld,
        WrapX,
        WrapY,
        CorpseDecay,
        Waste,
        Recording with { SafeModeBackup = Recording.SafeModeBackup || GlobalSettings.Main.SafeMode }, ShapesVisible);
}
