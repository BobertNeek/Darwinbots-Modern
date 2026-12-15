using System.Numerics;
using Darwinbots.Desktop.Survival;
using Xunit;

namespace Darwinbots.Desktop.Tests;

public sealed class SurvivalPilotTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    public void EveryRoleCanWinUsingOnlyMovementAndItsOwnAbility(int index)
    {
        var trial = new CellTrial((CellRole)index);
        trial.Start();
        for (var frame = 0; frame < 3600 && trial.State == PlayState.Running; frame++)
        {
            if (frame % 9 == 0) Drive(trial);
            trial.Tick();
        }
        Assert.Equal(PlayState.Won, trial.State);
        Assert.True(trial.Energy >= trial.Spec.RequiredEnergy);
        var time = trial.Seconds;
        trial.Tick();
        trial.UseAbility();
        Assert.Equal(time, trial.Seconds);
    }

    [Fact]
    public void BurstCannotRepeatWhileCoolingDownOrPaused()
    {
        var t = new CellTrial(CellRole.Hunter);
        t.UseAbility();
        Assert.Equal(PlayState.Running, t.State);
        Assert.Equal(t.Spec.StartEnergy - 5, t.Energy);
        t.UseAbility();
        Assert.Equal(t.Spec.StartEnergy - 5, t.Energy);
        t.Pause();
        var remaining = t.Cooldown;
        t.SwimTo(new(27, 74));
        t.Steer(Vector2.UnitX);
        t.Tick();
        Assert.Equal(PlayState.Paused, t.State);
        Assert.Equal(remaining, t.Cooldown);
        Assert.Equal(0, t.Seconds);
        Assert.Null(t.Goal);
    }

    [Fact]
    public void OverfeedingKillsAHostAndEndsTheRun()
    {
        var t = new CellTrial(CellRole.Parasite);
        t.Start();
        for (var i = 0; i < 1200 && t.State == PlayState.Running; i++)
        {
            if (t.Host == null) t.SwimTo(t.Swimmers[0].Position);
            t.Tick();
        }
        Assert.Equal(PlayState.Lost, t.State);
        Assert.Contains("Host drained", t.Result);
    }

    private static void Drive(CellTrial t)
    {
        var p = t.Player.Position;
        float Distance(CellTrial.Swimmer swimmer) => Vector2.Distance(swimmer.Position, p);
        var food = t.Plants.Where(a => a.Respawn <= 0).MinBy(Distance);
        switch (t.Role)
        {
            case CellRole.Hunter:
                if (t.Swimmers.Where(s => s.Respawn <= 0).MinBy(Distance) is { } prey)
                {
                    t.SwimTo(prey.Position + prey.Velocity * .17f);
                    if (Distance(prey) is > 72 and < 125) t.UseAbility();
                }
                break;
            case CellRole.Grazer:
                if (food != null) t.SwimTo(food.Position);
                if (t.Swimmers.Any(s => Distance(s) < 90)) t.UseAbility();
                break;
            case CellRole.SunCell:
            case CellRole.SolarThief:
                if (t.Night) { if (!t.Sleeping) t.UseAbility(); }
                else if (t.Role == CellRole.SolarThief && t.Bites < 2 && food != null) t.SwimTo(food.Position);
                else if (Vector2.Distance(p, t.Light) > 48) t.SwimTo(t.Light);
                break;
            case CellRole.FilterFeeder:
                var at = new Vector2(CellTrial.Width * .62f, CellTrial.Height * (t.FilteredAbove >= 8 ? .7f : .3f));
                if (Vector2.Distance(p, at) > 32) t.SwimTo(at);
                else if (t.Filtering && t.Specks.Count(a => Vector2.Distance(p, a.Position) < 145) >= 3) t.UseAbility();
                break;
            case CellRole.Parasite:
                if (t.Host == null && t.Swimmers.Where(s => s.Taken < 12).MinBy(Distance) is { } host)
                    t.SwimTo(host.Position);
                else if (t.Host?.Taken >= 12) t.UseAbility();
                break;
            case CellRole.Partners:
                if (t.Energy < 65 && food != null) t.SwimTo(food.Position);
                else t.SwimTo(p + t.Light - t.Links[0].Position);
                if (Math.Abs(t.Energy - t.PartnerEnergy) > 25) t.UseAbility();
                break;
            case CellRole.Colony:
                if (t.Energy > 28) t.UseAbility();
                if (t.Links.Count == 3) t.SwimTo(new(CellTrial.Width - 22, CellTrial.Height / 2));
                else if (food != null) t.SwimTo(food.Position);
                break;
        }
    }
}
