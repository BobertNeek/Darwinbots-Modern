using System.Numerics;

namespace Darwinbots.Desktop.Survival;

internal enum CellRole { Hunter, Grazer, SunCell, FilterFeeder, Parasite, SolarThief, Partners, Colony }
internal enum PlayState { Ready, Running, Paused, Won, Lost }

internal sealed record TrialSpec(CellRole Role, string Name, string Goal, string Hint, string Ability,
    uint Color, int StartEnergy, int RequiredEnergy, int Target)
{
    public static readonly TrialSpec[] All =
    [
        new(CellRole.Hunter, "Hunter", "Catch 4 swimmers and reach 85 energy.",
            "Cut across the green swimmers’ paths. Bite on contact. A burst costs 5 energy.", "Burst", 0xffff9267, 52, 85, 4),
        new(CellRole.Grazer, "Grazer", "Eat 8 algae and reach 75 energy.",
            "Eat the leafy clusters. Red hunters steal 19 energy per bite. Flash scares them away for 4 energy.", "Flash", 0xffaeef83, 43, 75, 8),
        new(CellRole.SunCell, "Sun cell", "Survive a night and reach 80 energy in daylight.",
            "Follow the light. Sleep conserves energy in the dark. You wake automatically at dawn.", "Sleep", 0xffffcd6c, 43, 80, 1),
        new(CellRole.FilterFeeder, "Filter feeder", "Filter 8 specks above the line and 8 below.",
            "Stop to open your filter. Pull draws in nearby specks for 3 energy. Move when the current shifts.", "Pull", 0xff90d8ff, 42, 0, 16),
        new(CellRole.Parasite, "Parasite", "Drain 12 from each of 3 hosts and leave them alive.",
            "Touch to latch on. Release when the ring turns gold. An empty ring kills the host.", "Release", 0xffce9bff, 39, 0, 3),
        new(CellRole.SolarThief, "Solar thief", "Bite 2 algae and gain 45 energy from sunlight.",
            "Each bite steals a chloroplast. Stay in the light to collect energy faster. A burst costs 5.", "Burst", 0xff68e8bd, 42, 0, 45),
        new(CellRole.Partners, "Partners", "Raise both partners to 70 energy together.",
            "Your blue cell eats algae. Gold needs light. Share transfers up to 12 energy from the richer partner.", "Share", 0xff6cdaef, 34, 70, 70),
        new(CellRole.Colony, "Colony", "Grow to 4 linked cells and get all 4 across the current.",
            "Eat algae. Each bud costs 18 energy. Pull every cell into the calm water on the right.", "Bud", 0xffffa5c2, 46, 0, 4),
    ];
}

/// <summary>A fixed-step, direct-control pond. No workshop, campaign, or player-profile state is mutated.</summary>
internal sealed partial class CellTrial
{
    public sealed class Swimmer(Vector2 position, float radius, float angle)
    {
        public Vector2 Position = position;
        public Vector2 Velocity;
        public float Radius = radius;
        public float Angle = angle;
        public float Reserve = 43;
        public float Taken;
        public float Cooldown;
        public float Respawn;
        public float Phase;
    }

    public readonly record struct Mote(Vector2 Position, float Radius, float Offset, float Speed);
    public readonly record struct Ripple(Vector2 Position, string Text, float Born, bool Damage = false);
    public const float Width = 780, Height = 432, Step = 1f / 60;
    public const float LightRadius = 87;
    private readonly Random _rng;
    private float _tetherAngle;
    private Vector2? _goal;
    private Vector2 _keys;
    private int _eaten;
    private float _solar;
    private int _top, _bottom;
    private float _boost, _pull;
    private int _ticks;
    public Swimmer Player { get; }
    public TrialSpec Spec { get; }
    public CellRole Role => Spec.Role;
    public PlayState State { get; private set; }
    public float Seconds => _ticks * Step;
    public float Energy { get; private set; }
    public int Bites => _eaten;
    public int FilteredAbove => _top;
    public int FilteredBelow => _bottom;
    public float PartnerEnergy { get; private set; } = 32;
    public float Cooldown { get; private set; }
    public float Flash { get; private set; }
    public float Hurt { get; private set; }
    public bool Sleeping { get; private set; }
    public bool Filtering => Player.Velocity.LengthSquared() < 24 * 24;
    public bool Night => Role == CellRole.SunCell && _ticks % 900 >= 540;
    public Swimmer? Host { get; private set; }
    public List<Swimmer> Swimmers { get; } = [];
    public List<Swimmer> Plants { get; } = [];
    public List<Swimmer> Links { get; } = [];
    public List<Mote> Specks { get; } = [];
    public List<Ripple> Ripples { get; } = [];
    public Vector2? Goal => _goal;
    public Vector2 Light => new(Width * (.51f + .283f * MathF.Cos(Seconds * .54f + .42f)),
        Height * (.49f + .265f * MathF.Sin(Seconds * .89f + .24f)));
    public float Stream(float x) => Height * (.5f + .245f * MathF.Sin(Seconds * .47f - x * .0042f)
        + .04f * MathF.Cos(x * .012f + Seconds * .67f));

    public CellTrial(CellRole role, int variation = 0)
    {
        Spec = TrialSpec.All[(int)role];
        _rng = new Random(815 + 37 * (int)role + variation * 711);
        Energy = Spec.StartEnergy;
        Player = new(new(Width * (role == CellRole.Colony ? .13f : .35f),
            Height * (role == CellRole.FilterFeeder ? .33f : .53f)), role == CellRole.Parasite ? 15 : 21, 0);
        (float X, float Y, float Aim)[] positions = role switch
        {
            CellRole.Hunter => [(.56f,.49f,0),(.86f,.2f,-1.8f),(.18f,.79f,2.9f),(.11f,.24f,1.8f),
                                (.78f,.81f,-.84f),(.4f,.16f,3.5f),(.92f,.53f,.8f)],
            CellRole.Grazer => [(.76f,.21f,2.4f),(.8f,.79f,-2.5f)],
            CellRole.Parasite => [(.18f,.21f,.55f),(.65f,.22f,2.5f),(.84f,.72f,2.1f),(.36f,.83f,-.2f)],
            _ => [],
        };
        foreach (var (x, y, a) in positions)
            Swimmers.Add(new(new(x * Width, y * Height), role == CellRole.Hunter ? 13 : 24, a) { Phase = _rng.NextSingle() * MathF.Tau });
        var plants = role switch { CellRole.Grazer or CellRole.Partners => 14, CellRole.SolarThief => 6, CellRole.Colony => 10, _ => 0 };
        for (var i = 0; i < plants; i++)
        {
            Vector2 position;
            var attempts = 60;
            do
            {
                position = new(Width * (.07f + _rng.NextSingle() * (role == CellRole.Colony ? .42f : .85f)),
                               Height * (.09f + _rng.NextSingle() * .82f));
            } while (--attempts > 0 && (Vector2.Distance(Player.Position, position) < 65 ||
                     Plants.Any(other => Vector2.Distance(other.Position, position) < 49)));
            Plants.Add(new(position, 12 + _rng.NextSingle() * 4, _rng.NextSingle() * MathF.Tau));
        }
        if (role == CellRole.FilterFeeder)
            for (var i = 0; i < 29; i++) Specks.Add(NewMote(_rng.NextSingle() * Width));
        if (role == CellRole.Partners) Links.Add(new(Player.Position + new Vector2(-52, 21), 16, 0));
    }

    public int Progress => Role switch
    {
        CellRole.FilterFeeder => Math.Min(_top, 8) + Math.Min(_bottom, 8),
        CellRole.SunCell => _ticks / 900,
        CellRole.Colony => Links.Count + 1,
        CellRole.SolarThief => (int)_solar,
        CellRole.Partners => (int)PartnerEnergy,
        _ => _eaten
    };

    public string Readout => Role switch
    {
        CellRole.Hunter => $"{_eaten} / 4 caught",
        CellRole.Grazer => $"{_eaten} / 8 eaten",
        CellRole.SunCell => Night ? $"Dawn in {15 - _ticks / 60 % 15}s" : $"Dusk in {9 - _ticks / 60 % 15}s",
        CellRole.FilterFeeder => $"Above {Math.Min(8, _top)}/8   Below {Math.Min(8, _bottom)}/8",
        CellRole.Parasite when Host is { Taken: >= 12 } => "Release now",
        CellRole.Parasite when Host is { } host => $"Drawn {(int)host.Taken} / 12",
        CellRole.Parasite => $"{_eaten} / 3 hosts",
        CellRole.SolarThief => $"{_eaten} bites   {(int)_solar}/45 solar",
        CellRole.Partners => $"Partner {(int)PartnerEnergy} / 70",
        CellRole.Colony when Links.Count == 3 => $"{Across} / 4 across",
        _ => $"{Links.Count + 1} / 4 linked"
    };

    private int Across => Links.Count(b => b.Position.X > Width * .75f) + (Player.Position.X > Width * .75f ? 1 : 0);
    public string Result => State switch
    {
        PlayState.Won => $"{Seconds:0.0}s  ·  {(int)Energy} energy left",
        PlayState.Lost when Host?.Reserve <= 0 => "Host drained. Release as soon as the ring turns gold.",
        PlayState.Lost when PartnerEnergy <= 0 => "Your partner starved. Lead it into the light or share a meal.",
        PlayState.Lost => "Out of energy. Try a shorter route.",
        _ => Spec.Hint
    };

    public void Start()
    {
        if (State is PlayState.Ready or PlayState.Paused) State = PlayState.Running;
    }

    public void Pause()
    {
        if (State == PlayState.Running) State = PlayState.Paused;
        _keys = Vector2.Zero;
        _goal = null;
    }

    public void SwimTo(Vector2 destination, bool newGesture = true)
    {
        if (State is PlayState.Ready) Start();
        if (State != PlayState.Running || (!newGesture && (Host != null || Sleeping))) return;
        Release();
        Sleeping = false;
        _goal = Inside(destination, Player.Radius);
    }

    public void Steer(Vector2 input)
    {
        if (input == Vector2.Zero) { _keys = default; return; }
        if (State == PlayState.Ready) Start();
        if (State != PlayState.Running) return;
        Release();
        Sleeping = false;
        _goal = null;
        _keys = Vector2.Normalize(input);
    }

    private void Release()
    {
        if (Host is not { } host) return;
        host.Cooldown = 1.8f;
        Host = null;
        Player.Velocity = -Heading(Player.Angle) * 90;
    }

    private int Cost => Role switch
    {
        CellRole.Hunter or CellRole.SolarThief => 5, CellRole.Grazer => 4,
        CellRole.FilterFeeder => 3, CellRole.Colony => 18, _ => 0
    };

    public bool CanAct => State is PlayState.Ready or PlayState.Running && Cooldown <= 0 && Energy > Cost && Role switch
    {
        CellRole.Parasite => Host is not null,
        CellRole.Colony => Links.Count < 3,
        CellRole.SunCell => Night,
        CellRole.Partners => Math.Abs(Energy - PartnerEnergy) >= 4,
        _ => true
    };

    public void UseAbility()
    {
        if (!CanAct) return;
        Start();
        Energy -= Cost;
        switch (Role)
        {
            case CellRole.Hunter:
            case CellRole.SolarThief:
                _boost = .49f;
                Cooldown = 1.8f;
                break;
            case CellRole.Grazer:
                Flash = 2.35f;
                Cooldown = 4;
                break;
            case CellRole.FilterFeeder:
                _goal = null;
                _pull = 1.05f;
                Cooldown = 3.8f;
                break;
            case CellRole.SunCell:
                Sleeping = !Sleeping;
                _goal = null;
                _keys = default;
                break;
            case CellRole.Parasite:
                Release();
                break;
            case CellRole.Partners:
                var payment = Math.Clamp((Energy - PartnerEnergy) * .5f, -12, 12);
                Energy -= payment;
                PartnerEnergy += payment;
                Cooldown = 1.8f;
                break;
            case CellRole.Colony:
                var last = Links.LastOrDefault() ?? Player;
                Links.Add(new(Inside(last.Position - Heading(last.Angle) * 25, 16), 16, last.Angle));
                Cooldown = .7f;
                break;
        }
    }
}
