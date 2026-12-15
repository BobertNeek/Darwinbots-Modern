using Darwinbots.Desktop.Core;
using System.Numerics;

namespace Darwinbots.Desktop.Survival;

internal sealed partial class EvolutionPond
{
    public sealed record Alga(Vector2 Position, int Ready = 0);
    public sealed record Meal(Vector2 Position, int Cycle);
    public const int Pulse = 120;
    private const int Portion = 2350;
    private readonly List<Alga> _algae = [];
    private readonly List<Meal> _flashes = [];
    public IReadOnlyList<Alga> Algae => _algae;
    public IReadOnlyList<Meal> Flashes => _flashes;
    public Vector2 Bloom { get; private set; } = new(Width * .6f, Height * .45f);
    public int NextPulse => Pulse - Cycle % Pulse;

    public static readonly (string Name, string Effect)[] Habitats =
    [
        ("Sheltered", "Plenty of time to breed. Raise numbers before testing a trait."),
        ("Strong current", "Loose cells lose 2,700 energy per wave. Hard ties shelter both ends."),
        ("Short seasons", "Each wave clears cells over 180 cycles old. Only the young stay."),
        ("Shallows", "Cells under 1,450 body lose 2,700 energy per wave. Shells soften the loss.")
    ];

    private void SeedFood()
    {
        for (var i = 0; i < 32; i++) _algae.Add(new(FoodPosition(i)));
    }

    private Vector2 FoodPosition(int index)
    {
        var p = index % 3 == 0
            ? new Vector2(_food.NextSingle() * Width, _food.NextSingle() * Height)
            : Bloom + new Vector2(_food.NextSingle() - .5f, _food.NextSingle() - .5f) * 1350;
        return Vector2.Clamp(p, new(100), new(Width - 100, Height - 100));
    }

    public void InspectOrPlant(Vector2 point)
    {
        var nearest = Family.MinBy(c => Vector2.DistanceSquared(c.Position, point));
        if (nearest is { } cell && Vector2.Distance(cell.Position, point) <= cell.Bot.Radius + 45)
        {
            _selected = _selected == cell.Bot.UniqueId ? null : cell.Bot.UniqueId;
            return;
        }
        _selected = null;
        if (Finished) return;
        var before = Bloom;
        Bloom = Vector2.Clamp(point, new(180), new(Width - 180, Height - 180));
        // Place the initial crop before release. Once the pond is running only
        // regrowth moves, so dragging the bloom can't feed every hungry cell.
        if (State != PlayState.Ready) return;
        for (var i = 0; i < _algae.Count; i++)
            if (i % 3 != 0)
                _algae[i] = new(Vector2.Clamp(_algae[i].Position - before + Bloom, new(100), new(Width - 100, Height - 100)));
    }

    private void FeedAndSense()
    {
        _flashes.RemoveAll(m => Cycle - m.Cycle > 30);
        for (var i = 0; i < _algae.Count; i++)
            if (_algae[i].Ready > 0 && _algae[i].Ready <= Cycle)
                _algae[i] = new(FoodPosition(i));

        var inputs = new List<HabitatInput>(Family.Count);
        var removed = new List<OrganismKey>();
        // Rotate the first diner so slot order doesn't predetermine which siblings thrive.
        for (var i = 0; i < Family.Count; i++)
        {
            var cell = Family[(i + Cycle / Interval) % Family.Count];
            var bot = cell.Bot;
            int energy = bot.Energy - Interval * (6 + cell.Genes.Flagella);
            var exposed = Habitat switch
            {
                Habitat.Crosscurrent => !_bound.Contains(cell.Key),
                Habitat.Shallows => bot.Body < 1450,
                _ => false
            };
            if (NextPulse == Interval && exposed)
                energy -= Math.Max(600, 2700 - bot.Shell * 12);
            var old = bot.Age >= 1250 ||
                NextPulse == Interval && Habitat == Habitat.ShortSeason && bot.Age >= 180;
            if (energy <= 0 || old)
            {
                removed.Add(cell.Key);
                continue;
            }

            var destination = Bloom;
            if (!Withhold)
            {
                var best = float.PositiveInfinity;
                var eaten = false;
                for (var k = 0; k < _algae.Count; k++)
                {
                    var food = _algae[k];
                    if (food.Ready > 0) continue;
                    var distance = Vector2.Distance(cell.Position, food.Position);
                    if (!eaten && distance < bot.Radius + 70 && energy < 16000)
                    {
                        _algae[k] = food with { Ready = Cycle + 105 };
                        _flashes.Add(new(food.Position, Cycle));
                        Meals++;
                        energy += Portion;
                        eaten = true;
                    }
                    else if (distance < best)
                    {
                        best = distance;
                        destination = food.Position;
                    }
                }
            }

            var kin = false;
            var existing = _edges[cell.Key];
            if (cell.Genes.MaxTies > existing.Count && energy > 1100)
            {
                var closest = 660f;
                foreach (var other in Family)
                {
                    if (other == cell || existing.Contains(other.Key)) continue;
                    var distance = Vector2.Distance(cell.Position, other.Position);
                    if (distance >= closest) continue;
                    closest = distance;
                    kin = true;
                    destination = other.Position;
                }
            }
            var delta = destination - cell.Position;
            var bearing = (int)MathF.Round(MathF.Atan2(-delta.Y, delta.X) * 200);
            if (bearing < 0) bearing += 1256;
            if (kin) bearing += SurvivalGenes.KinOffset;
            inputs.Add(new(cell.Key, bearing, energy, cell.Changed ? ProgramFor(cell.Genes) : null));
        }
        _engine.ApplyHabitatInputs(SurvivalGenes.Bearing, inputs, removed);
    }
}
