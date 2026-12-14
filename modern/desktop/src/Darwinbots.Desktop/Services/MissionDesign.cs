using Darwinbots.Desktop.Core;

namespace Darwinbots.Desktop.Services;

// A field experiment changes just the relevant gene. Players can still edit every
// knob, save the recipe or replace the generated DNA entirely.
internal sealed record MissionDesign(
    string Hint, string Question, string Left, string Right, WorkshopFounderRecipe Starter,
    Func<WorkshopFounderRecipe, bool, WorkshopFounderRecipe> Tune, bool ExampleUsesRight)
{
    public WorkshopFounderRecipe Example => Tune(Starter, ExampleUsesRight);

    public static MissionDesign For(string id, bool refit = false) => id switch
    {
        "nursery" => new("Swim into the light and raise four relatives before nightfall. Your founder starts with 4,400 energy.",
            "How much should each daughter inherit?", "Small buds · 15%", "Even split · 50%",
            Draft("Sunseeker", new(Cruise: new(30, 35)), 4_650),
            (r, right) => r with { OffspringSharePercent = right ? 50 : 15 }, false),

        "divided_fen" => new("Raise four relatives, then send one daughter across the fen. The moving light is your only fuel.",
            "How fast should the family swim?", "Conserve energy · 12", "Chase the light · 30",
            Draft("Wayfinder", new(Cruise: new(22, 35)), 4_650, 15),
            (r, right) => r with { SnapInGenes = Rack(r) with { Cruise = new(right ? 30 : 12, Rack(r).Cruise?.TurnStrength ?? 35) } }, true),

        "cannibal" => new("Hunt strangers without harming your offspring. The brood sends 73. Strangers send 37.",
            "Which signal tells the hunter to hold fire?", "Spare 37", "Spare 73",
            Draft("Lookout", new(Hunt: new(1, 0, WorkshopShot.Energy))),
            (r, right) => r with { SnapInGenes = Rack(r) with { Family = new(right ? 73 : 37) } }, true),

        "leviathan" when refit => new("The next target is beyond the reach of the tie. Keep your feeding strategy and move into range.",
            "How will you close the gap?", "Cruise forward", "Wait in ambush",
            Draft("Channel runner", new(Tie: new(968, WorkshopTieMode.Drain))),
            (r, right) => r with { SnapInGenes = Rack(r) with { Cruise = right ? null : new(25, 14) } }, false),

        "leviathan" => new("The Leviathan’s shell absorbs feeding shots. Get through it with a living tie.",
            "Which way should energy flow?", "Drain the target", "Share with kin",
            Draft("Lamprey", new(Tie: new(25, WorkshopTieMode.Drain))),
            (r, right) => r with { SnapInGenes = Rack(r) with { Tie = right ? new(50, WorkshopTieMode.Share) : new(968, WorkshopTieMode.Drain) } }, false),

        "pandemic" => new("Hold 100 slime on two cells or wipe out the outbreak. A shell resists bites while your hunters feed.",
            "Where should your colony spend its reserves?", "Grow a shell", "Secrete slime",
            Draft("Raincoat", new(Hunt: new(40, 15, WorkshopShot.Energy), Cruise: new(20, 35)), 8_000, 40),
            (r, right) => r with { SnapInGenes = Rack(r) with { Armor = new(right ? 0 : 400, right ? 400 : 0, 1_200) } }, true),

        "symbiosis" => new("You have two relatives in a strong current. Get them to form a bond and keep it until it hardens.",
            "What should the pair do when they meet?", "Swim separately", "Link and share",
            Draft("Tandem", new(), 7_000, 40),
            (r, right) => r with { SnapInGenes = Rack(r) with { Tie = right ? new(50, WorkshopTieMode.Share) : null, Cruise = right ? null : new(30, 35) } }, true),
        _ => throw new ArgumentException("Unknown mission.", nameof(id)),
    };

    private static WorkshopGeneRackRecipe Rack(WorkshopFounderRecipe r) => r.SnapInGenes ?? new();

    private static WorkshopFounderRecipe Draft(string name, WorkshopGeneRackRecipe genes, int split = 24_000, int share = 35)
        => new(name, FounderStyle.Roamer, 0, 4_500, split, share, genes);
}
