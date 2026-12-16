using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using Darwinbots.Desktop.Survival;
using Darwinbots.Desktop.Views;
using Xunit;

namespace Darwinbots.Desktop.Tests;

public sealed class SurvivalWindowTests
{
    private static Button ButtonNamed(Window owner, string name) =>
        owner.GetVisualDescendants().OfType<Button>().Single(button => button.Name == name);

    private static void Click(Window owner, Control target) => RenderedSliderInput.Click(owner, target);
    private static void Capture(Window owner, string name)
    {
        owner.MouseMove(new Point(2, 2));
        PondPlayRenderedTests.Capture(owner, "survival-" + name);
    }

    [Fact]
    public Task HomeOpensBothModesAndIndependentFamiliesPauseOnSwitch() =>
        DesktopTestApplication.Session.Dispatch(() =>
        {
            var home = new PondHomeWindow(new AuditStorageService(), _ => Assert.Fail("Must stay at home."));
            home.Show();
            try
            {
                Capture(home, "home");
                Click(home, home.EvolutionButton);
                var window = Assert.Single(home.OwnedWindows.OfType<SurvivalWindow>());
                var pond = Assert.IsType<EvolutionPond>(window.Quest);
                Capture(window, "build");
                Assert.Contains("1 point each time a cell eats", window.Rules.Text);
                Click(window, ButtonNamed(window, "AddTies"));
                Click(window, ButtonNamed(window, "AddFlagella"));
                Assert.Equal(2, pond.Points);
                Click(window, window.ActionButton);
                Assert.Equal(PlayState.Running, pond.State);
                for (var i = 0; i < 55; i++) pond.Tick();
                Click(window, window.PauseButton);
                Assert.Equal(PlayState.Paused, pond.State);
                Assert.True(pond.Meals > 0);
                Assert.Equal(2 + pond.Meals, pond.Points);
                Assert.Equal($"{pond.Points} pts", window.Credits.Text);
                Capture(window, "family");
                Click(window, window.EvolveButton);
                Assert.Equal(Method.Evolve, window.Quest!.Method);
                Click(window, ButtonNamed(window, "HabitatShallows"));
                Assert.Equal(Habitat.Shallows, window.Quest.Habitat);
                Click(window, ButtonNamed(window, "Route2"));
                Assert.Equal(Strategy.BigBody, window.Quest.Strategy);
                Click(window, window.ActionButton);
                for (var i = 0; i < 65; i++) window.Quest.Tick();
                Click(window, window.PauseButton);
                Capture(window, "evolve");
                Click(window, ButtonNamed(window, "Route0"));
                Assert.Equal(Habitat.Shallows, window.Quest.Habitat);
                Click(window, window.BuildButton);
                Assert.Same(pond, window.Quest);
                Assert.Equal(PlayState.Paused, pond.State);
                Click(window, window.RestartButton);
                Assert.NotSame(pond, window.Quest);
                Assert.Equal(PlayState.Ready, window.Quest.State);
                Click(window, window.HomeButton);
                Assert.True(home.IsVisible);
                Click(home, home.PlayCellButton);
                window = Assert.Single(home.OwnedWindows.OfType<SurvivalWindow>());
                Assert.Null(window.Quest);
                var trial = Assert.IsType<CellTrial>(window.Trial);
                Capture(window, "hunter");
                // Check the steering target before a dispatcher redraw can swim all the way to it.
                var center = window.Pond.TranslatePoint(new Point(window.Pond.Bounds.Width / 2, window.Pond.Bounds.Height / 2), window)!.Value;
                window.MouseDown(center, MouseButton.Left, RawInputModifiers.None);
                Assert.Equal(PlayState.Running, trial.State);
                var goal = Assert.IsType<System.Numerics.Vector2>(trial.Goal);
                Assert.InRange(goal.X, CellTrial.Width / 2 - 2, CellTrial.Width / 2 + 2);
                Assert.InRange(goal.Y, CellTrial.Height / 2 - 2, CellTrial.Height / 2 + 2);
                window.MouseUp(center, MouseButton.Left, RawInputModifiers.None);
                window.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.Space, null);
                window.KeyRelease(Key.Space, RawInputModifiers.None, PhysicalKey.Space, null);
                Assert.True(trial.Cooldown > 0);
                Click(window, ButtonNamed(window, "Route6"));
                Assert.Equal(PlayState.Paused, trial.State);
                Capture(window, "partners");
                Click(window, ButtonNamed(window, "Route0"));
                Assert.Same(trial, window.Trial);
                Click(window, window.HomeButton);
                Assert.Empty(home.OwnedWindows);
            }
            finally { home.Close(); }
        }, CancellationToken.None);

    [Fact]
    public Task WinningAQuestShowsMeasuredResultsAndAWorkingNextButton() =>
        DesktopTestApplication.Session.Dispatch(() =>
        {
            var window = new SurvivalWindow(SurvivalMode.Evolution, new AuditStorageService(), new Size(1280, 800), 105);
            window.Show();
            try
            {
                var pond = window.Quest!;
                Click(window, ButtonNamed(window, "AddTies"));
                Click(window, ButtonNamed(window, "AddFlagella"));
                Click(window, window.ActionButton);
                for (var i = 0; i < 240 && !pond.Finished; i++)
                {
                    if (pond.Stage == 2 && pond.Habitat != Habitat.Crosscurrent)
                    {
                        Capture(window, "colony");
                        Click(window, ButtonNamed(window, "HabitatCrosscurrent"));
                    }
                    if (pond.Stage == 3 && !pond.Withhold) Click(window, window.ActionButton);
                    window.Advance(SurvivalWindow.DecisionSeconds);
                }
                Assert.Equal(PlayState.Won, pond.State);
                Assert.Equal(4, pond.Milestones.Count);
                Assert.Equal(EvolutionPond.StartingPoints + pond.Meals - pond.Design.Cost, pond.Points);
                Assert.Contains($"{pond.Meals:N0} points earned", window.Rules.Text);
                Assert.True(window.Record.IsVisible);
                Assert.True(window.Verdict.IsVisible);
                Assert.Contains("permanent bond", window.VerdictDetail.Text);
                Capture(window, "win");
                window.Width = 720;
                window.Height = 520;
                Capture(window, "win-small");
                Click(window, window.NextButton);
                Assert.Equal(Strategy.RapidBreeding, window.Quest!.Strategy);
                Assert.Equal(PlayState.Ready, window.Quest.State);
                Assert.False(window.Record.IsVisible);
            }
            finally { window.Close(); }
        }, CancellationToken.None);

    [Fact]
    public Task LiveControlsMoveThePilotAndPauseFreezesTime() =>
        DesktopTestApplication.Session.Dispatch(async () =>
        {
            var window = new SurvivalWindow(SurvivalMode.Pilot, new AuditStorageService(), new Size(1100, 680));
            window.Show();
            try
            {
                var trial = window.Trial!;
                var initial = trial.Player.Position;
                window.KeyPress(Key.D, RawInputModifiers.None, PhysicalKey.D, null);
                for (var i = 0; i < 50 && trial.Seconds < .1f; i++) await Task.Delay(20);
                window.KeyRelease(Key.D, RawInputModifiers.None, PhysicalKey.D, null);
                Assert.True(trial.Player.Position.X > initial.X);
                Click(window, window.PauseButton);
                var time = trial.Seconds;
                await Task.Delay(60);
                Assert.Equal(time, trial.Seconds);
                Assert.Equal(PlayState.Paused, trial.State);
            }
            finally { window.Close(); }
        }, CancellationToken.None);

    [Fact]
    public Task SmallWindowKeepsPrimaryActionsReachable() =>
        DesktopTestApplication.Session.Dispatch(() =>
        {
            var home = new PondHomeWindow(new AuditStorageService(), _ => { }) { Width = 720, Height = 520 };
            home.Show();
            try
            {
                Capture(home, "home-small");
                Assert.True(home.ExitButton.TranslatePoint(default, home)?.Y + home.ExitButton.Bounds.Height <= home.ClientSize.Height);
                foreach (var button in new[] { home.EvolutionButton, home.PlayCellButton })
                {
                    Click(home, button);
                    var window = Assert.Single(home.OwnedWindows.OfType<SurvivalWindow>());
                    Capture(window, window.Quest == null ? "pilot-small" : "build-small");
                    Assert.True(window.Pond.Bounds.Height > 145);
                    if (window.Quest is { } pond)
                    {
                        Click(window, window.ShowHabitat);
                        Click(window, ButtonNamed(window, "HabitatCrosscurrent"));
                        Assert.Equal(Habitat.Crosscurrent, pond.Habitat);
                        Capture(window, "habitat-small");
                        Click(window, window.ShowTraits);
                    }
                    Click(window, window.ActionButton);
                    Click(window, window.PauseButton);
                    Assert.Equal(PlayState.Paused, window.Trial?.State ?? window.Quest!.State);
                    Click(window, window.HomeButton);
                }
            }
            finally { home.Close(); }
        }, CancellationToken.None);
}
