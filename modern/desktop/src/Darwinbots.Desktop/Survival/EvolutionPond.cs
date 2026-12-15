using System.Numerics;
using Darwinbots.Desktop.Core;

namespace Darwinbots.Desktop.Survival;

internal enum Method { Build, Evolve }

internal sealed record Relative(OrganismSnapshot Bot, SurvivalGenes Genes, int Generation, bool Changed = false)
{
    public OrganismKey Key => new(Bot.Slot, Bot.Generation);
    public Vector2 Position => new(Bot.Position[0], Bot.Position[1]);
}

internal sealed partial class EvolutionPond : IDisposable
{
    public const int Width = 3500, Height = 2020;
    public const int Interval = 5, StartingPoints = 6, FastInterval = 100;
    private const int FounderEnergy = 5600;
    private readonly NativeEngineClient _engine;
    private readonly Random _variations, _food;
    private readonly Dictionary<SurvivalGenes, string> _programs = [];
    private readonly List<(int At, bool Early)> _births = [];
    private readonly HashSet<OrganismKey> _bound = [];
    private readonly Dictionary<OrganismKey, HashSet<OrganismKey>> _edges = [];
    private int _earned, _hungry;
    private ulong? _selected;
    private SurvivalGenes _design;
    public Strategy Strategy { get; }
    public Method Method { get; }
    public PointRule Rule { get; private set; }
    public Habitat Habitat { get; private set; }
    public PlayState State { get; private set; }
    public SurvivalGenes Design => _design;
    public int Points => Method == Method.Build ? StartingPoints + _earned - _design.Cost : 0;
    public int FastProgress => _hungry % FastInterval;
    public int Cycle { get; private set; }
    public int Births { get; private set; }
    public int RecentBirths => _births.Count;
    public int EarlyBirths => _births.Count(birth => birth.Early);
    public int Meals { get; private set; }
    public int Generations { get; private set; } = 1;
    public int Cluster { get; private set; }
    public int LargestBody { get; private set; }
    public int Variants { get; private set; }
    public bool Withhold { get; private set; }
    public bool Finished => State is PlayState.Lost or PlayState.Won;
    public IReadOnlyList<Relative> Family { get; private set; } = [];
    public IReadOnlyList<TieSnapshot> Ties { get; private set; } = [];
    public Relative? Selected => Family.FirstOrDefault(cell => cell.Bot.UniqueId == _selected);
    public int Carriers(Trait part) => Family.Count(c => c.Genes[part] > 0);

    public EvolutionPond(Strategy strategy, Method method, PointRule rule = PointRule.Fasting, int seed = 105)
    {
        (Strategy, Method, Rule) = (strategy, method, rule);
        _food = new Random(seed);
        _variations = new Random(seed ^ 0x5D3A);
        _engine = new NativeEngineClient(new WorldSetupOptions
        {
            Backend = "Cpu", Seed = (ulong)seed, WorldWidth = Width, WorldHeight = Height,
            ToroidalWorld = false, WrapX = false, WrapY = false, BrownianMotion = 0, Drag = .14f,
            PopulationCapacity = 32, VegetablePopulationCap = 1, MetabolismCost = 2,
            NativeCostPreset = Db2CostPreset.Custom, SimulationCosts = GlobalSimulationCostSettings.F1Default,
            // Changes at division are made at the level of whole, viable inherited traits.
            MutationSettings = MutationSettingsUpdate.Default with { Enabled = false }
        });
        try
        {
            var founder = new SpeciesImport("Founder", ProgramFor(default), false, 0xff77e5ce,
                1, FounderEnergy, 0, false, 0);
            _engine.ImportSpecies(founder with { InitialCount = 0 });
            _engine.InsertSpeciesAt(founder, [Width * .44f, Height * .52f]);
            Observe(_engine.Snapshot());
            SeedFood();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public void Dispose() => _engine.Dispose();

    private string ProgramFor(SurvivalGenes genes)
    {
        if (_programs.TryGetValue(genes, out var program)) return program;
        return _programs[genes] = genes.Compile();
    }

    public void Start()
    {
        if (State is PlayState.Ready or PlayState.Paused) State = PlayState.Running;
    }

    public void Pause()
    {
        if (State == PlayState.Running) State = PlayState.Paused;
    }

    public void SetRule(PointRule rule)
    {
        if (State == PlayState.Ready && Method == Method.Build) Rule = rule;
    }

    public void SetHabitat(Habitat habitat)
    {
        if (Finished || Habitat == habitat) return;
        Habitat = habitat;
        _enteredHabitat = Cycle;
    }

    public void ToggleFood()
    {
        if (!Finished) Withhold = !Withhold;
    }

    // Artificial selection works on an existing organism with its actual age, mass,
    // reserves and genome. No new founder, rerolled mutation or extra food is granted.
    public bool Isolate()
    {
        if (Method != Method.Evolve || Finished || Family.Count <= 1 || Selected is not { } chosen) return false;
        _engine.RemoveMany(Family.Where(c => c.Key != chosen.Key).Select(c => c.Key).ToArray(), true);
        if (chosen.Changed) _engine.ReplaceDna(chosen.Key.Slot, chosen.Key.Generation, ProgramFor(chosen.Genes));
        Observe(_engine.Snapshot());
        _births.Clear();
        if (Stage != 2) _held = 0;
        return true;
    }

    public bool CanChange(Trait part, int step)
    {
        if (Method != Method.Build || Finished) return false;
        if (step == -1)
            return State == PlayState.Ready && Design[part] > 0 &&
                !(part == Trait.Ties && Design.Ties == 1 && Design.Sharing > 0);
        return step == 1 && Design[part] < SurvivalGenes.Maximum && Points >= Design.Price(part) &&
               (part != Trait.Sharing || Design.Ties > 0);
    }

    public bool Change(Trait part, int step)
    {
        if (!CanChange(part, step)) return false;
        _design = Design.Change(part, step);
        Family = Family.Select(cell => cell with { Genes = Design, Changed = true }).ToArray();
        return true;
    }

    public void Tick()
    {
        if (State != PlayState.Running) return;
        var mealsBefore = Meals;
        FeedAndSense();
        _engine.Tick(Interval);
        Observe(_engine.Snapshot());
        if (Family.Count == 0)
        {
            State = PlayState.Lost;
            return;
        }
        _hungry = Meals == mealsBefore ? _hungry + Interval : 0;
        if (Method == Method.Build)
        {
            if (Rule == PointRule.Meals) _earned += Meals - mealsBefore;
            else if (_hungry > 0 && FastProgress == 0) _earned++;
        }
        AdvanceQuest();
    }

    private void Observe(EngineSnapshot snapshot)
    {
        Cycle = checked((int)snapshot.Tick);
        var previous = Family.ToDictionary(c => c.Bot.UniqueId);
        var next = new List<Relative>(snapshot.Population);
        foreach (var bot in snapshot.Organisms)
        {
            if (!bot.Exists || bot.IsCorpse || bot.IsHidden || bot.Vegetable || bot.Energy <= 0) continue;
            if (previous.TryGetValue(bot.UniqueId, out var survivor))
            {
                next.Add(new(bot, survivor.Genes, survivor.Generation));
                continue;
            }
            if (bot.ParentAbsoluteId is not > 0)
            {
                next.Add(new(bot, Design, 1));
                continue;
            }
            // A daughter cannot breed again within the observation interval. Keep the
            // previous generation for the whole interval, even if the parent has died.
            var parent = previous[bot.ParentAbsoluteId.Value];
            var genes = Method == Method.Build ? Design : parent.Genes.Vary(_variations);
            var changed = genes != parent.Genes;
            if (changed) Variants++;
            var generation = parent.Generation + 1;
            Generations = Math.Max(Generations, generation);
            next.Add(new(bot, genes, generation, changed));
            // Subtract the newborn's age so a sample just after a birthday doesn't
            // misclassify a rapid division as a late one.
            var age = parent.Bot.Age + Interval - bot.Age;
            _births.Add((Cycle - (int)bot.Age, age < 50));
            Births++;
        }
        Family = next;
        _births.RemoveAll(birth => Cycle - birth.At >= BirthWindow);
        LargestBody = next.Count == 0 ? 0 : next.Max(c => c.Bot.Body);
        Ties = snapshot.Ties;
        Cluster = MeasureBonds(next.Select(c => c.Key), Ties, _bound, _edges);
    }

    // The largest connected family matters. Two unrelated pairs cannot pass for a four-cell colony.
    internal static int MeasureBonds(IEnumerable<OrganismKey> living, IReadOnlyList<TieSnapshot> ties,
        HashSet<OrganismKey> bound, Dictionary<OrganismKey, HashSet<OrganismKey>> edges)
    {
        bound.Clear();
        edges.Clear();
        foreach (var cell in living) edges[cell] = [];
        foreach (var tie in ties)
        {
            if (!edges.TryGetValue(tie.First, out var a) || !edges.TryGetValue(tie.Second, out var b)) continue;
            if (tie.Hardened || tie.Last < 0)
            {
                a.Add(tie.Second);
                b.Add(tie.First);
            }
            if (!tie.Hardened) continue;
            bound.Add(tie.First);
            bound.Add(tie.Second);
        }
        var seen = new HashSet<OrganismKey>();
        var stack = new Stack<OrganismKey>();
        var largest = 0;
        foreach (var start in bound)
        {
            if (!seen.Add(start)) continue;
            stack.Push(start);
            var size = 0;
            while (stack.TryPop(out var cell))
            {
                size++;
                foreach (var edge in ties)
                {
                    if (!edge.Hardened || edge.First != cell && edge.Second != cell) continue;
                    var adjacent = edge.First == cell ? edge.Second : edge.First;
                    if (bound.Contains(adjacent) && seen.Add(adjacent)) stack.Push(adjacent);
                }
            }
            largest = Math.Max(largest, size);
        }
        return largest;
    }
}
