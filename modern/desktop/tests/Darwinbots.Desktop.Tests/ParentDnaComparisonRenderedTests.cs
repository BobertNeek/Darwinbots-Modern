using System.Reflection;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.Views;
using Xunit;

namespace Darwinbots.Desktop.Tests;

public sealed class ParentDnaComparisonRenderedTests
{
    [Fact]
    public async Task DnaTabComparesLivingCanonicalWordsThroughNativeQueueWithoutMutatingTheSave()
    {
        await DesktopTestApplication.Session.Dispatch(async () =>
        {
            var engine = new NativeEngineClient(backend: "Cpu", capacity: 12, seed: 37);
            engine.ImportDna("def Pay 921\nstart 4 .Pay store dupint stop", [400, 400]);
            var parent = DnaCellIdentity.From(Assert.Single(engine.Snapshot().Organisms))!.Value;
            var child = engine.CloneOrganism(parent.Key.Slot, parent.Key.Generation, [650, 400]);
            var grandchild = engine.CloneOrganism(child.Slot, child.Generation, [850, 400]);
            // The first change deliberately happened after cloning. No birth mutation is claimed.
            engine.ReplaceDna(child.Slot, child.Generation, "def Alternative 921\nstart 4 .Alternative store mod dup stop");
            engine.ReplaceDna(grandchild.Slot, grandchild.Generation, "start 4 921 store mod dup stop");
            await using var session = new SimulationSession(engine);
            await session.RefreshSnapshotAsync();
            OrganismKey? focus = child;
            var worldGeneration = 1;
            var window = new RobotDetailsWindow(session, child, RobotDetailsTab.Dna, readFocus: () => focus,
                readDnaWorldGeneration: () => worldGeneration) { Width = 820, Height = 520 };
            try
            {
                window.Show();
                Paint(window);
                var before = await session.SaveAsync();
                Assert.Equal(-1, session.LatestSnapshot.NativeCycle);
                var comparison = await Open(window);
                AssertPlainResult(comparison, "One extra piece of DNA in this cell", "before the first cycle");
                Capture(comparison, "parent-dna-added.png");
                var reading = ShowTechnicalDetails(comparison);
                Assert.Equal("DNA comparison result", AutomationProperties.GetName(reading));
                Assert.Contains("before the first cycle, not at birth", reading.Text, StringComparison.Ordinal);
                Assert.Contains("1 DNA block difference.", reading.Text, StringComparison.Ordinal);
                Assert.Contains("Added in selected cell, block 5: mod", reading.Text, StringComparison.Ordinal);
                Assert.DoesNotContain("Removed", reading.Text, StringComparison.Ordinal);
                Assert.Equal(before, await session.SaveAsync());
                Capture(comparison, "parent-dna-added-details.png");
                Press(comparison, Key.Space, PhysicalKey.Space);
                Paint(comparison);
                Assert.False(reading.IsEffectivelyVisible);
                Press(comparison, Key.Escape, PhysicalKey.Escape);
                await Until(() => !comparison.IsVisible);

                // An existing window follows the same real native selection, but the comparison
                // is not carried to the next subject. Canonical instructions match despite aliases.
                focus = grandchild;
                ArrangeFollowedSnapshot(window, session.LatestSnapshot);
                var match = await Open(window);
                match.Width = match.MinWidth;
                match.Height = match.MinHeight;
                Paint(match);
                AssertPlainResult(match, "Their DNA code matches", "before the first cycle");
                Capture(match, "parent-dna-match-minimum.png");
                Assert.Contains("Their DNA instructions match at this cycle.", ShowTechnicalDetails(match).Text, StringComparison.Ordinal);
                Assert.Equal(before, await session.SaveAsync());

                // Application calls this same refresh/invalidation on a successful world replacement.
                worldGeneration++;
                ArrangeFollowedSnapshot(window, session.LatestSnapshot, refreshDna: true);
                await Until(() => !match.IsVisible);
                focus = child;
                ArrangeFollowedSnapshot(window, session.LatestSnapshot);
                await session.RemoveAsync(parent.Key.Slot, parent.Key.Generation);
                var noParent = await Open(window);
                Assert.Equal("Couldn’t confirm a living parent", GetText(noParent, "ParentDnaPlainResult").Text);
                Assert.Contains("needs both cells", GetText(noParent, "ParentDnaWhoAndWhen").Text, StringComparison.Ordinal);
                Assert.Empty(noParent.GetVisualDescendants().OfType<CheckBox>()
                    .Where(control => control.Name == "ShowParentDnaDetails"));
                Assert.Empty(noParent.GetVisualDescendants().OfType<TextBox>()
                    .Where(control => control.Name == "ParentDnaComparisonDetails"));
                Capture(noParent, "parent-dna-unavailable.png");
                Press(noParent, Key.Escape, PhysicalKey.Escape);
                await Until(() => !noParent.IsVisible);
            }
            finally
            {
                foreach (var modal in window.OwnedWindows.ToArray()) modal.Close();
                window.Close();
            }
            if (Environment.GetEnvironmentVariable("DARWINBOTS_PARENT_DNA_SEED37_FIXTURES") is { Length: > 0 } fixtures)
            {
                await ReplayCut(Path.Combine(fixtures, "cycle112.db3s"), 81, 112,
                    "One extra piece of DNA in this cell", "Added in selected cell, block 33: mod", "pond-seed37-insertion");
                await ReplayCut(Path.Combine(fixtures, "cycle319.db3s"), 142, 319,
                    "Their DNA code matches", "Their DNA instructions match at this cycle.", "pond-seed37-inherited");
            }
        }, CancellationToken.None);
    }

    private static async Task ReplayCut(string path, ulong id, int cycle, string headline, string message, string capture)
    {
        var original = await File.ReadAllBytesAsync(path);
        var engine = new NativeEngineClient(backend: "Cpu", capacity: 256, seed: 37);
        engine.Load(original);
        await using var session = new SimulationSession(engine);
        await session.RefreshSnapshotAsync();
        var snapshot = session.LatestSnapshot;
        Assert.Equal(cycle, snapshot.NativeCycle);
        var target = Assert.Single(snapshot.Organisms, cell => cell.UniqueId == id && cell.Exists);
        var key = new OrganismKey(target.Slot, target.Generation);
        var window = new RobotDetailsWindow(session, key, RobotDetailsTab.Dna) { Width = 820, Height = 520 };
        try
        {
            window.Show();
            Paint(window);
            var dialog = await Open(window);
            AssertPlainResult(dialog, headline, $"at cycle {cycle}");
            Assert.Contains($"Cell #{id}", GetText(dialog, "ParentDnaWhoAndWhen").Text, StringComparison.Ordinal);
            Capture(dialog, $"{capture}.png");
            var reading = ShowTechnicalDetails(dialog);
            Assert.Contains($"cycle {cycle}, not at birth", reading.Text, StringComparison.Ordinal);
            Assert.Contains(message, reading.Text, StringComparison.Ordinal);
            Assert.Equal(original, await session.SaveAsync());
            Assert.Equal(original, await File.ReadAllBytesAsync(path));
            Capture(dialog, $"{capture}-details.png");
            Press(dialog, Key.Escape, PhysicalKey.Escape);
            await Until(() => !dialog.IsVisible);
        }
        finally
        {
            foreach (var modal in window.OwnedWindows.ToArray()) modal.Close();
            window.Close();
        }
    }

    // Arrange native inspector ownership boundaries using the same path as MainWindow.
    // Activation, dialog focus and dismissal below are still real keyboard events.
    private static void ArrangeFollowedSnapshot(RobotDetailsWindow window, EngineSnapshot snapshot, bool refreshDna = false) =>
        typeof(RobotDetailsWindow).GetMethod("SetFollowedSnapshot", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(window, [snapshot, null, refreshDna]);

    private static TextBlock GetText(Window window, string name) =>
        Assert.Single(window.GetVisualDescendants().OfType<TextBlock>(), element => element.Name == name);

    private static TextBox Result(Window window) =>
        Assert.Single(window.GetVisualDescendants().OfType<TextBox>(), element => element.Name == "ParentDnaComparisonDetails");

    private static void AssertPlainResult(Window dialog, string expected, string when)
    {
        var headline = GetText(dialog, "ParentDnaPlainResult");
        var who = GetText(dialog, "ParentDnaWhoAndWhen");
        var limit = GetText(dialog, "ParentDnaInterpretationLimit");
        var close = Assert.Single(dialog.GetVisualDescendants().OfType<Button>(), button => button.Name == "CloseParentDnaComparison");
        foreach (var control in new Control[] { headline, who, limit, close })
        {
            Assert.True(control.IsEffectivelyVisible);
            var location = Assert.IsType<Point>(control.TranslatePoint(default, dialog));
            Assert.True(location.X >= 0 && location.Y >= 0);
            Assert.True(location.X + control.Bounds.Width <= dialog.ClientSize.Width);
            Assert.True(location.Y + control.Bounds.Height <= dialog.ClientSize.Height);
        }
        Assert.Equal(expected, headline.Text);
        Assert.Equal(expected, AutomationProperties.GetName(headline));
        Assert.Same(headline, dialog.FocusManager?.GetFocusedElement());
        Assert.Contains(when, who.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("cycle -1", who.Text, StringComparison.Ordinal);
        Assert.Contains("now, not at birth", limit.Text, StringComparison.Ordinal);
        Assert.Contains("doesn’t tell you how either cell behaves", limit.Text, StringComparison.Ordinal);
        Assert.False(Result(dialog).IsEffectivelyVisible);
    }

    private static TextBox ShowTechnicalDetails(Window dialog)
    {
        var show = Assert.Single(dialog.GetVisualDescendants().OfType<CheckBox>(), element => element.Name == "ShowParentDnaDetails");
        Assert.False(show.IsChecked == true);
        Assert.True(show.IsEffectivelyVisible);
        Assert.Equal("Show DNA details", AutomationProperties.GetName(show));
        for (var i = 0; i < 15 && !ReferenceEquals(dialog.FocusManager?.GetFocusedElement(), show); ++i)
            Press(dialog, Key.Tab, PhysicalKey.Tab);
        Assert.Same(show, dialog.FocusManager?.GetFocusedElement());
        Press(dialog, Key.Space, PhysicalKey.Space);
        Paint(dialog);
        Assert.True(show.IsChecked == true);
        var reading = Result(dialog);
        Assert.True(reading.IsEffectivelyVisible);
        Assert.True(reading.IsReadOnly);
        return reading;
    }

    private static async Task<Window> Open(RobotDetailsWindow owner)
    {
        Paint(owner);
        var button = Assert.Single(owner.GetVisualDescendants().OfType<Button>(), element => element.Name == "CompareLiveParentDna");
        Assert.True(button.IsEffectivelyVisible && button.IsEnabled);
        Assert.Equal("Compare DNA with parent", AutomationProperties.GetName(button));
        for (var i = 0; i < 50 && !ReferenceEquals(owner.FocusManager?.GetFocusedElement(), button); ++i)
            Press(owner, Key.Tab, PhysicalKey.Tab);
        Assert.Same(button, owner.FocusManager?.GetFocusedElement());
        Press(owner, Key.Enter, PhysicalKey.Enter);
        await Until(() => owner.OwnedWindows.Any(window => window is { IsVisible: true, Title: "Compare DNA with parent" }));
        var dialog = Assert.Single(owner.OwnedWindows, window => window is { IsVisible: true, Title: "Compare DNA with parent" });
        Paint(dialog);
        Assert.True(GetText(dialog, "ParentDnaPlainResult").IsEffectivelyVisible);
        return dialog;
    }

    private static void Press(Window window, Key key, PhysicalKey physical)
    {
        window.KeyPress(key, RawInputModifiers.None, physical, null);
        if (window.IsVisible) window.KeyRelease(key, RawInputModifiers.None, physical, null);
        Dispatcher.UIThread.RunJobs();
    }

    private static void Paint(Window window)
    {
        window.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();
    }

    private static async Task Until(Func<bool> ready)
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        while (!ready()) await Task.Delay(10, stop.Token);
    }

    private static void Capture(Window window, string name)
    {
        if (Environment.GetEnvironmentVariable("DARWINBOTS_GUI_AUDIT_DIR") is not { Length: > 0 } directory) return;
        Directory.CreateDirectory(directory);
        Paint(window);
        using var frame = Assert.IsAssignableFrom<Bitmap>(window.CaptureRenderedFrame());
        frame.Save(Path.Combine(directory, name), new PngBitmapEncoderOptions());
    }
}
