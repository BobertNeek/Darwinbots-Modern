namespace Darwinbots.Desktop.Survival;

internal sealed partial class EvolutionPond
{
    private const int BirthWindow = Pulse;
    public const int Stages = 4;
    private int _held, _enteredHabitat, _stageStart;
    private readonly List<Milestone> _milestones = [];
    public readonly record struct Milestone(int Cycle, string Outcome);
    public IReadOnlyList<Milestone> Milestones => _milestones;
    public int Stage { get; private set; }
    public int Young => Family.Count(c => c.Generation > 1 && c.Bot.Age < Pulse);
    public int Giants => Family.Count(c => c.Bot.Body >= 2400);
    public int NextTest => NextPulse + (Cycle + NextPulse - Math.Max(_enteredHabitat, _stageStart) < Pulse ? Pulse : 0);
    public Habitat Challenge => Strategy switch
    {
        Strategy.Connections => Habitat.Crosscurrent,
        Strategy.RapidBreeding => Habitat.ShortSeason,
        _ => Habitat.Shallows
    };
    public Trait Signature => Strategy switch
    {
        Strategy.Connections => Trait.Ties,
        Strategy.RapidBreeding => Trait.Division,
        _ => Trait.Growth
    };

    public readonly record struct Goal(string Title, int Value, int Target, string Unit, string Hint);
    public Goal Current => (Strategy, Stage) switch
    {
        (Strategy.Connections, 0) => new("Form a lasting pair", Cluster, 2, "linked",
            "A birth cord fades. Cells with ties can grow a permanent bond."),
        (Strategy.Connections, 1) => new("Keep four relatives linked", _held, 60, "cycles",
            $"{Cluster} linked now. A tight food patch brings relatives within reach."),
        (Strategy.Connections, 2) => new("Keep five linked through two waves", _held, 2, "waves",
            $"Use Strong current for a full wave. {Cluster} linked now. Single cells lose energy."),
        (Strategy.Connections, _) => new("Fast with four linked cells", _held, 100, "cycles",
            $"Build reserves, then withhold food. Keep four together. {Cluster} linked now."),
        (Strategy.RapidBreeding, 0) => new("Divide before age 50", EarlyBirths, 1, "early births",
            "Early division favors cells that invest in offspring before growing large."),
        (Strategy.RapidBreeding, 1) => new("Make two early divisions", EarlyBirths, 2, "early births",
            "Get two divisions by parents under 50 within 120 cycles. Move the bloom near the young."),
        (Strategy.RapidBreeding, 2) => new("Raise four young per season", _held, 2, "seasons",
            $"Use Short seasons. End two full seasons with four young under 120. {Young} young now."),
        (Strategy.RapidBreeding, _) => new("Make six births in 120 cycles", RecentBirths, 6, "births",
            $"{EarlyBirths} early. Include at least one early division. Clear space for new young."),
        (Strategy.BigBody, 0) => new("Grow one cell to 1,500 body", LargestBody, 1500, "body",
            "Body growth stores food as mass. Feed one cell well before it divides."),
        (Strategy.BigBody, 1) => new("Grow a descendant to 1,600", Family.Where(c => c.Generation > 1)
            .Select(c => c.Bot.Body).DefaultIfEmpty().Max(), 1600, "body",
            "Daughters inherit only part of the parent’s mass. Guide new food toward them."),
        (Strategy.BigBody, 2) => new("Hold two giants through a wave", _held, 1, "wave",
            $"Use Shallows. Two cells need level 2 growth and 2,400 body at the wave. {Giants} giants now."),
        _ => new("Fast with a giant", _held, 100, "cycles",
            $"Withhold food. Keep one cell at 2,400 body. Largest now {LargestBody:N0}.")
    };

    private string Achievement() => (Strategy, Stage) switch
    {
        (Strategy.Connections, 0) => "First permanent bond",
        (Strategy.Connections, 1) => "Four linked for 60 cycles",
        (Strategy.Connections, 2) => $"{Cluster} linked after two waves",
        (Strategy.Connections, _) => $"{Cluster} linked after a 100-cycle fast",
        (Strategy.RapidBreeding, 0) => "Divided before age 50",
        (Strategy.RapidBreeding, 1) => "Two early divisions in 120 cycles",
        (Strategy.RapidBreeding, 2) => $"{Young} young at the second wave",
        (Strategy.RapidBreeding, _) => $"{RecentBirths} births in 120 cycles",
        (Strategy.BigBody, 0) => $"A cell reached {LargestBody:N0} body",
        (Strategy.BigBody, 1) => "A daughter grew to 1,600 body",
        (Strategy.BigBody, 2) => $"{Giants} giants survived the shallows",
        _ => $"{LargestBody:N0} body after a 100-cycle fast"
    };

    private void AdvanceQuest()
    {
        if (Stage == 2)
        {
            if (Cycle % Pulse == 0 && Habitat == Challenge &&
                Cycle - Math.Max(_enteredHabitat, _stageStart) >= Pulse)
            {
                var survived = Strategy switch
                {
                    Strategy.Connections => Cluster >= 5,
                    Strategy.RapidBreeding => Young >= 4,
                    _ => Giants >= 2
                };
                if (survived) _held++;
            }
        }
        else if (Strategy == Strategy.Connections && Stage == 1)
            _held = Cluster >= 4 ? _held + Interval : 0;
        else if (Stage == 3 && Strategy != Strategy.RapidBreeding)
        {
            var viable = Strategy == Strategy.Connections ? Cluster >= 4 : Giants > 0;
            _held = viable ? Math.Min(_held + Interval, _hungry) : 0;
        }

        var goal = Current;
        if (goal.Value < goal.Target || Strategy == Strategy.RapidBreeding && Stage == 3 && EarlyBirths == 0) return;
        _milestones.Add(new(Cycle, Achievement()));
        if (Stage == Stages - 1)
        {
            State = PlayState.Won;
            return;
        }
        Stage++;
        _stageStart = Cycle;
        if (Strategy == Strategy.RapidBreeding && Stage == 3) _births.Clear();
        _held = 0;
    }
}
