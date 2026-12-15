using System.Text;
using Darwinbots.Desktop.Core;

namespace Darwinbots.Desktop.Survival;

internal enum Strategy { Connections, RapidBreeding, BigBody }
internal enum Trait { Ties, Sharing, Division, Growth, Flagella, Repair }
internal enum Habitat { Sheltered, Crosscurrent, ShortSeason, Shallows }
internal enum PointRule { Fasting, Meals }

internal readonly record struct SurvivalGenes(int Ties, int Sharing, int Division, int Growth, int Flagella, int Repair)
{
    public const int Maximum = 3;
    public const ushort Bearing = 850;
    public const int KinOffset = 1300;

    public static readonly (string Name, int Cost, string Effect)[] Parts =
    [
        ("Cell ties", 2, "Bind nearby relatives. Higher levels allow larger networks."),
        ("Share energy", 2, "Balance energy through hardened ties. Requires cell ties."),
        ("Fast division", 3, "Divide earlier. Smaller young need their own food sooner."),
        ("Body growth", 3, "Turn meals into mass before breeding. Bigger bodies move more slowly."),
        ("Flagella", 2, "Reach food faster at the cost of more energy per swim."),
        ("Repair", 2, "Build a shell and burn stored body for energy when hungry."),
    ];

    public int this[Trait part] => part switch
    {
        Trait.Ties => Ties, Trait.Sharing => Sharing, Trait.Division => Division,
        Trait.Growth => Growth, Trait.Flagella => Flagella, Trait.Repair => Repair,
        _ => throw new ArgumentOutOfRangeException(nameof(part))
    };

    public int Price(Trait part) => Parts[(int)part].Cost + this[part];
    public int Cost => Enum.GetValues<Trait>().Sum(Expense);
    private int Expense(Trait part) => this[part] * (2 * Parts[(int)part].Cost + this[part] - 1) / 2;
    public int SplitEnergy => Division switch { 0 => 7400, 1 => 5100, 2 => 4100, _ => 3350 };
    public int BodyTarget => Growth switch { 0 => 800 - Division * 150, 1 => 1850, 2 => 3200, _ => 4700 };
    public int MaxTies => Ties == 0 ? 0 : Ties + 1;

    public SurvivalGenes Change(Trait part, int step)
    {
        var level = Math.Clamp(this[part] + step, 0, Maximum);
        return part switch
        {
            Trait.Ties => this with { Ties = level },
            Trait.Sharing => this with { Sharing = level },
            Trait.Division => this with { Division = level },
            Trait.Growth => this with { Growth = level },
            Trait.Flagella => this with { Flagella = level },
            Trait.Repair => this with { Repair = level },
            _ => throw new ArgumentOutOfRangeException(nameof(part))
        };
    }

    // Variation is independent of the selected objective and the habitat.
    public SurvivalGenes Vary(Random random)
    {
        if (random.Next(5) == 0) return this;
        var locus = (Trait)random.Next(Parts.Length);
        var rank = this[locus];
        return Change(locus, rank == Maximum || rank > 0 && random.Next(3) == 0 ? -1 : 1);
    }

    // The pond writes a bearing to a nutrient or nearby kin. The ordinary Darwinbots
    // DNA interpreter owns thrust, ties, resource allocation and the decision to split.
    public string Compile()
    {
        var dna = new StringBuilder();
        dna.AppendLine(FormattableString.Invariant($"""
            cond
              *{Bearing} {KinOffset} <
            start
              *{Bearing} .setaim store
              {4 + Flagella * 2} .up store
            stop
            """));
        if (Ties > 0)
        {
            dna.AppendLine(FormattableString.Invariant($"""
                cond
                  *{Bearing} {KinOffset - 1} >
                start
                  *{Bearing} {KinOffset} sub .setaim store
                  2 .up store
                stop
                cond
                  *{Bearing} {KinOffset - 1} >
                  *.numties {MaxTies} <
                  *.eye5 0 >
                start
                  73 .tie store
                stop
                """));
            if (Sharing > 0)
                dna.AppendLine(FormattableString.Invariant($"""
                    cond
                      *.multi 0 >
                      *.nrg 1600 >
                    start
                      73 .tienum store
                      {70 - (Sharing - 1) * 10} .sharenrg store
                    stop
                    """));
        }
        if (Flagella > 0)
            dna.AppendLine(new FlagellaPropulsionGene(Flagella, 0, 94, Flagella * 2).CompileClassicRpn());
        if (Repair > 0)
        {
            dna.AppendLine(new ArmorAndSlimeGene(40 * Repair, 0, 1100).CompileClassicRpn());
            dna.AppendLine(FormattableString.Invariant($"""
                cond
                  *.nrg 700 <
                  *.body 170 >
                start
                  {70 * Repair} .fdbody store
                stop
                """));
        }
        dna.AppendLine(FormattableString.Invariant($"""
            cond
              *.body {BodyTarget} <
              *.nrg 1450 >
            start
              {(Growth == 0 ? 18 : 80 + Growth * 65)} .strbody store
            stop
            cond
              *.body {(Growth == 0 ? 260 - 42 * Division : BodyTarget - 50)} >
              *.nrg {SplitEnergy} >
              *.robage {(Division == 0 ? 50 : 37 - Division * 8)} >
            start
              46 .repro store
            stop
            end
            """));
        return dna.ToString();
    }
}
