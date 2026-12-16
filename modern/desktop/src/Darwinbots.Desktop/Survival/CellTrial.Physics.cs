using System.Numerics;

namespace Darwinbots.Desktop.Survival;

internal sealed partial class CellTrial
{
    private static Vector2 Heading(float angle) => new(MathF.Cos(angle), MathF.Sin(angle));
    private static Vector2 Inside(Vector2 position, float radius) =>
        Vector2.Clamp(position, new(radius + 4), new(Width - radius - 4, Height - radius - 4));
    private static float Turn(float angle, float target, float response) =>
        angle + MathF.IEEERemainder(target - angle, MathF.Tau) * (1 - MathF.Exp(-response * Step));
    private static float Decay(float timer) => Math.Max(0, timer - Step);

    public void Tick()
    {
        if (State != PlayState.Running) return;
        _ticks++;
        if (!Night) Sleeping = false;
        Flash = Decay(Flash);
        Cooldown = Decay(Cooldown);
        Hurt = Decay(Hurt);
        _boost = Decay(_boost);
        _pull = Decay(_pull);
        Ripples.RemoveAll(r => Seconds - r.Born > .9f);
        Swim();
        foreach (var other in Swimmers) Approach(other);
        Harvest();
        if (Energy <= 0 || PartnerEnergy <= 0 || Host?.Reserve <= 0)
        {
            Energy = Math.Max(0, Energy);
            PartnerEnergy = Math.Max(0, PartnerEnergy);
            State = PlayState.Lost;
        }
        else if (Progress >= Spec.Target && Energy >= Spec.RequiredEnergy && !Night && Host is null &&
                 (Role != CellRole.SolarThief || _eaten >= 2) && (Role != CellRole.Colony || Across == 4))
            State = PlayState.Won;
    }

    private void Swim()
    {
        var p = Player;
        var drive = _keys;
        if (_goal is { } point)
        {
            var delta = point - p.Position;
            if (delta.Length() < 3) _goal = null;
            else drive = delta / Math.Max(28, delta.Length());
        }
        else if (drive == Vector2.Zero && _boost > 0) drive = Heading(p.Angle);
        if (Sleeping || Host != null) drive = default;
        if (drive != Vector2.Zero) p.Angle = Turn(p.Angle, MathF.Atan2(drive.Y, drive.X), 16);
        var speed = Role switch
        {
            CellRole.FilterFeeder or CellRole.Parasite => 162, CellRole.Partners => 135, _ => 147
        };
        var thrust = drive.Length();
        var velocity = Heading(p.Angle) * (thrust * speed * (_boost > 0 ? 2 : 1));
        if (Role == CellRole.Colony && p.Position.X is > Width * .5f and < Width * .75f) velocity.X -= 61;
        p.Velocity = Vector2.Lerp(p.Velocity, velocity, 1 - MathF.Exp(-10.5f * Step));
        p.Position = Inside(p.Position + p.Velocity * Step, p.Radius);
        Energy -= Step * (Sleeping ? .13f : Night ? 6.3f + thrust * 1.6f : .72f + thrust * 1.95f);

        var leader = p;
        foreach (var body in Links)
        {
            var delta = leader.Position - body.Position;
            var rest = Role == CellRole.Partners ? 53 : 33;
            body.Angle = MathF.Atan2(delta.Y, delta.X);
            var push = Math.Clamp((delta.Length() - rest) * 16, -155, 245);
            body.Velocity = Vector2.Lerp(body.Velocity, Heading(body.Angle) * push, 1 - MathF.Exp(-16 * Step));
            body.Position = Inside(body.Position + body.Velocity * Step, body.Radius);
            leader = body;
        }
    }

    private void Approach(Swimmer other)
    {
        if (other.Respawn > 0)
        {
            other.Respawn = Decay(other.Respawn);
            if (other.Respawn > 0) return;
            var left = Player.Position.X > Width / 2;
            other.Position = new(left ? 35 : Width - 35, 45 + _rng.NextSingle() * (Height - 90));
            other.Angle = left ? 0 : MathF.PI;
        }
        var delta = Player.Position - other.Position;
        var angle = other.Angle + Step * (.75f * MathF.Sin(Seconds * 1.8f + other.Phase)
            + .42f * MathF.Sin(Seconds * 4.4f + other.Phase));
        var speed = Role == CellRole.Hunter ? 42 : 29;
        if (Role == CellRole.Hunter && delta.Length() < 139)
        {
            angle = Turn(angle, MathF.Atan2(-delta.Y, -delta.X) + .54f * MathF.Sin(4 * Seconds + other.Phase), 7);
            speed = 99;
        }
        else if (Role == CellRole.Grazer)
        {
            var fleeing = Flash > 0 || other.Cooldown > 0;
            var bearing = MathF.Atan2(delta.Y, delta.X) + .24f * MathF.Cos(1.7f * Seconds + other.Phase);
            angle = Turn(angle, fleeing ? bearing + MathF.PI : bearing, fleeing ? 10 : 4);
            speed = fleeing ? 146 : delta.Length() < 235 ? 86 : 60;
        }

        other.Velocity = Vector2.Lerp(other.Velocity, Heading(angle) * speed, Step * 7);
        var next = other.Position + other.Velocity * Step;
        other.Position = Inside(next, other.Radius);
        if (next.X != other.Position.X) { angle = MathF.PI - angle; other.Velocity.X *= -.7f; }
        if (next.Y != other.Position.Y) { angle = -angle; other.Velocity.Y *= -.7f; }
        other.Angle = angle;
        other.Cooldown = Decay(other.Cooldown);
        var contact = Vector2.Distance(other.Position, Player.Position) < Player.Radius + other.Radius + 4;
        switch (Role)
        {
            case CellRole.Hunter when contact:
                other.Respawn = 4.8f;
                Eat(other, 21);
                break;
            case CellRole.Grazer when contact && Hurt <= 0 && Flash <= 0:
                Energy -= 19;
                Ripples.Add(new(Player.Position, "−19", Seconds, true));
                Hurt = 1.5f;
                other.Cooldown = 2.2f;
                break;
            case CellRole.Parasite:
                if (Host == null && contact && other.Cooldown <= 0)
                {
                    Host = other;
                    _goal = null;
                    _keys = default;
                    _tetherAngle = MathF.Atan2(delta.Y, delta.X);
                }
                if (Host == other)
                {
                    Player.Position = Inside(other.Position + Heading(_tetherAngle) * 47, Player.Radius);
                    Player.Angle = _tetherAngle + MathF.PI;
                    const float draw = Step * 8.6f;
                    other.Reserve -= draw;
                    if (other.Taken < 12 && other.Taken + draw >= 12)
                    {
                        _eaten++;
                        Ripples.Add(new(Player.Position, "Release", Seconds));
                    }
                    other.Taken += draw;
                    Energy = Math.Min(100, Energy + draw);
                }
                else other.Reserve = Math.Min(43, other.Reserve + Step * 1.9f);
                break;
        }
    }

    private void Eat(Swimmer food, int amount)
    {
        _eaten++;
        var gain = Math.Min(100 - Energy, amount);
        Energy += gain;
        if (gain >= 1) Ripples.Add(new(food.Position, $"+{(int)gain}", Seconds));
    }

    private void Harvest()
    {
        foreach (var plant in Plants)
        {
            plant.Respawn = Decay(plant.Respawn);
            if (plant.Respawn > 0) continue;
            var contact = Vector2.Distance(plant.Position, Player.Position) < Player.Radius + plant.Radius + 3;
            if (!contact && Role == CellRole.Colony)
                foreach (var part in Links)
                    if (Vector2.Distance(plant.Position, part.Position) < part.Radius + plant.Radius + 3) { contact = true; break; }
            if (!contact) continue;
            plant.Respawn = 9;
            Eat(plant, Role switch { CellRole.Partners => 13, CellRole.Colony => 15, CellRole.SolarThief => 5, _ => 9 });
        }
        if (Role == CellRole.Partners)
        {
            var lit = Vector2.Distance(Links[0].Position, Light) < LightRadius;
            PartnerEnergy = Math.Min(100, PartnerEnergy + Step * (lit ? 10.8f : -.57f));
        }
        if (Role is CellRole.SunCell or CellRole.SolarThief && !Night && Vector2.Distance(Player.Position, Light) < LightRadius)
        {
            var gain = Math.Min(100 - Energy, Step * (Role == CellRole.SunCell ? 11.8f : Math.Min(4, _eaten) * 4.8f));
            Energy += gain;
            _solar += gain;
        }
        for (var i = 0; i < Specks.Count; i++)
        {
            var mote = Specks[i];
            var point = mote.Position + new Vector2(mote.Speed * Step, 0);
            if (_pull > 0 && Vector2.Distance(point, Player.Position) < 157)
                point = Vector2.Lerp(point, Player.Position, Step * 6.8f);
            else point.Y += (Stream(point.X) + mote.Offset - point.Y) * Step * 2;
            if (Filtering && Vector2.Distance(point, Player.Position) < 54)
            {
                Energy = Math.Min(100, Energy + 3);
                if (Player.Position.Y < Height / 2) _top++; else _bottom++;
                Specks[i] = NewMote(-_rng.NextSingle() * 60);
            }
            else Specks[i] = point.X > Width + 7 || point.Y < 0 || point.Y > Height
                ? NewMote(-4) : mote with { Position = point };
        }
    }

    private Mote NewMote(float x)
    {
        var offset = (_rng.NextSingle() - .5f) * (_rng.NextSingle() < .83f ? 93 : 265);
        return new(new(x, Math.Clamp(Stream(x) + offset, 8, Height - 8)), 3 + _rng.NextSingle() * 2,
            offset, 65 + _rng.NextSingle() * 52);
    }
}
