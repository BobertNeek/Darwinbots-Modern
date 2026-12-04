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
                var comparison = await Open(window);
                var reading = Result(comparison);
                Assert.Equal("DNA comparison result", AutomationProperties.GetName(reading));
                Assert.Contains("not at birth", reading.Text, StringComparison.Ordinal);
                Assert.Contains("1 DNA block difference.", reading.Text, StringComparison.Ordinal);
                Assert.Contains("Added in selected cell, block 5: mod", reading.Text, StringComparison.Ordinal);
                Assert.DoesNotContain("Removed", reading.Text, StringComparison.Ordinal);
                Assert.Equal(before, await session.SaveAsync());
                Capture(comparison, "parent-dna-added.png");
                Press(comparison, Key.Escape, PhysicalKey.Escape);
                await Until(() => !comparison.IsVisible);

                // An existing window follows the same real native selection, but the comparison
                // is not carried to the next subject. Canonical instructions match despite aliases.
                focus = grandchild;
                ArrangeFollowedSnapshot(window, session.LatestSnapshot);
                var match = await Open(window);
                Assert.Contains("Their DNA instructions match at this cycle.", Result(match).Text, StringComparison.Ordinal);
                Assert.Equal(before, await session.SaveAsync());
                Capture(match, "parent-dna-match.png");

                // Application calls this same refresh/invalidation on a successful world replacement.
                worldGeneration++;
                ArrangeFollowedSnapshot(window, session.LatestSnapshot, refreshDna: true);
                await Until(() => !match.IsVisible);
                focus = child;
                ArrangeFollowedSnapshot(window, session.LatestSnapshot);
                await session.RemoveAsync(parent.Key.Slot, parent.Key.Generation);
                var noParent = await Open(window);
                Assert.Contains("No living parent can be confirmed for this cell", Result(noParent).Text, StringComparison.Ordinal);
                Assert.DoesNotContain("block 5", Result(noParent).Text, StringComparison.Ordinal);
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
                    "Added in selected cell, block 33: mod", "pond-seed37-insertion.png");
                await ReplayCut(Path.Combine(fixtures, "cycle319.db3s"), 142, 319,
                    "Their DNA instructions match at this cycle.", "pond-seed37-inherited.png");
            }
        }, CancellationToken.None);
    }

    private static async Task ReplayCut(string path, ulong id, int cycle, string message, string capture)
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
            Assert.Contains($"cycle {cycle}, not at birth", Result(dialog).Text, StringComparison.Ordinal);
            Assert.Contains(message, Result(dialog).Text, StringComparison.Ordinal);
            Assert.Equal(original, await session.SaveAsync());
            Assert.Equal(original, await File.ReadAllBytesAsync(path));
            Capture(dialog, capture);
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

    private static TextBox Result(Window window) =>
        Assert.Single(window.GetVisualDescendants().OfType<TextBox>(), element => element.Name == "ParentDnaComparisonDetails");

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
        Assert.True(Result(dialog).IsEffectivelyVisible);
        Assert.True(Result(dialog).IsReadOnly);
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
