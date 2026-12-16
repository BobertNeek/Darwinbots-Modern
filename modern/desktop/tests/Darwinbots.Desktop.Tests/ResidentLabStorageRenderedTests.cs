using System.Reflection;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.Views;
using Xunit;

namespace Darwinbots.Desktop.Tests;

public sealed class ResidentLabStorageRenderedTests
{
    [Fact]
    public async Task PointerSaveAndOpenUseTheActiveNativeColonyAndRejectBadReplacement()
    {
        var directory = Directory.CreateTempSubdirectory("darwinbots-resident-file-picker-");
        try
        {
            var checkpoint = Path.Combine(directory.FullName, "living-colony.dbres");
            var corrupt = Path.Combine(directory.FullName, "damaged-colony.dbres");
            var unsupported = Path.Combine(directory.FullName, "unsupported-version.dbres");
            var legacy = Path.Combine(directory.FullName, "ordinary.db3s");
            var corruptBytes = new byte[] { 4, 5, 8, 13 };
            File.WriteAllBytes(corrupt, corruptBytes);
            byte[] ordinaryBytes;
            using (var ordinary = new NativeEngineClient(new WorldSetupOptions { Backend = "Cpu", PopulationCapacity = 16 }))
            {
                ordinary.ImportDna("start stop", [400, 500]);
                ordinaryBytes = ordinary.Save();
            }
            File.WriteAllBytes(legacy, ordinaryBytes);
            await DesktopTestApplication.Session.Dispatch(async () =>
            {
                string? openPath = checkpoint;
                var saves = new List<FilePickerSaveOptions>();
                var opens = new List<FilePickerOpenOptions>();
                var provider = StorageProxy.Create<IStorageProvider>((method, args) => method.Name switch
                {
                    nameof(IStorageProvider.SaveFilePickerAsync) => ChooseSave((FilePickerSaveOptions)args![0]!),
                    nameof(IStorageProvider.OpenFilePickerAsync) => ChooseOpen((FilePickerOpenOptions)args![0]!),
                    "get_CanSave" or "get_CanOpen" => true,
                    _ => throw new NotSupportedException(method.Name)
                });
                Task<IStorageFile?> ChooseSave(FilePickerSaveOptions options)
                {
                    saves.Add(options);
                    return Task.FromResult<IStorageFile?>(LocalFile(checkpoint));
                }
                Task<IReadOnlyList<IStorageFile>> ChooseOpen(FilePickerOpenOptions options)
                {
                    opens.Add(options);
                    return Task.FromResult<IReadOnlyList<IStorageFile>>(openPath is { } path ? [LocalFile(path)] : []);
                }

                var window = new ResidentLabWindow { WindowState = WindowState.Normal, Width = 720, Height = 520 };
                typeof(TopLevel).GetField("_storageProvider", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .SetValue(window, provider);
                try
                {
                    window.Show();
                    T Inspect<T>(string name) where T : Control
                        => window.GetVisualDescendants().OfType<T>().Single(control => control.Name == name);
                    var status = Inspect<TextBlock>("ResidentStatus");
                    var diagnostics = Assert.IsType<TextBlock>(window.GetVisualDescendants().OfType<Expander>()
                        .Single(item => Equals(item.Header, "Lab details")).Content);
                    var start = Inspect<Button>("NewResidentColony");
                    var save = Inspect<Button>("SaveResidentLab");
                    var open = Inspect<Button>("OpenResidentLab");
                    var step = Inspect<Button>("StepResidentColony");

                    Click(window, start);
                    await Wait(() => save.IsEnabled || Failed("Could not start"));
                    Assert.StartsWith("Colony ready.", status.Text);
                    Click(window, step);
                    await Wait(() => save.IsEnabled && Ticked(1));
                    Click(window, save);
                    await Wait(() => save.IsEnabled && (File.Exists(checkpoint) || Failed("Could not save")));
                    Assert.StartsWith("Saved living-colony.dbres at tick 1.", status.Text);
                    var written = File.ReadAllBytes(checkpoint);
                    Assert.NotEmpty(written);
                    var versioned = JsonNode.Parse(written)!.AsObject();
                    versioned["checkpoint"]!["version"] = 0;
                    var unsupportedBytes = System.Text.Encoding.UTF8.GetBytes(versioned.ToJsonString());
                    File.WriteAllBytes(unsupported, unsupportedBytes);
                    if (Environment.GetEnvironmentVariable("DB2_RESIDENT_TEST_CHECKPOINT") is { Length: > 0 } evidence)
                        File.WriteAllBytes(evidence, written);
                    var saveOptions = Assert.Single(saves);
                    Assert.Equal("dbres", saveOptions.DefaultExtension);
                    Assert.Equal("Colony-1.dbres", saveOptions.SuggestedFileName);
                    Assert.Equal("*.dbres", Assert.Single(Assert.Single(saveOptions.FileTypeChoices!).Patterns!));

                    // Reopening the unchanged saved colony isn't a destructive edit.
                    Click(window, open);
                    await Wait(() => open.IsEnabled && status.Text?.StartsWith("Opened ") == true);
                    Assert.Empty(window.OwnedWindows.Where(dialog => dialog.IsVisible));

                    Click(window, step);
                    await Wait(() => save.IsEnabled && Ticked(2));
                    Click(window, save);
                    await Wait(() => save.IsEnabled && Failed("Could not save"));
                    Assert.Equal(written, File.ReadAllBytes(checkpoint));
                    Assert.True(Ticked(2));
                    Assert.Empty(Directory.EnumerateFiles(directory.FullName, ".darwinbots-lab-*.tmp"));

                    openPath = null;
                    Click(window, open);
                    await Wait(() => open.IsEnabled && status.Text == "Paused at tick 2.");
                    Assert.Empty(window.OwnedWindows.Where(dialog => dialog.IsVisible));
                    openPath = checkpoint;
                    Click(window, open);
                    await Wait(() => Confirmation() is { });
                    var question = Assert.IsType<Window>(Confirmation());
                    var keep = Choice(question, "Keep colony");
                    Assert.Same(keep, question.FocusManager?.GetFocusedElement());
                    Assert.True(keep.IsDefault && keep.IsCancel);
                    Capture(question, "open-replacement-choice-720.png");
                    Press(question, Key.Escape, PhysicalKey.Escape);
                    await Wait(() => open.IsEnabled && !question.IsVisible);
                    Assert.Same(open, window.FocusManager?.GetFocusedElement());
                    Assert.True(Ticked(2));

                    Press(window, Key.Enter, PhysicalKey.Enter);
                    await Wait(() => Confirmation() is { });
                    var approve = Assert.IsType<Window>(Confirmation());
                    Click(approve, Choice(approve, "Open save"));
                    await Wait(() => open.IsEnabled && Ticked(1));
                    Assert.StartsWith("Opened living-colony.dbres.", status.Text);
                    var openOptions = opens[^1];
                    Assert.False(openOptions.AllowMultiple);
                    Assert.Equal("*.dbres", Assert.Single(Assert.Single(openOptions.FileTypeFilter!).Patterns!));
                    Assert.True(Ticked(1));

                    Click(window, step);
                    await Wait(() => open.IsEnabled && Ticked(2));
                    var active = diagnostics.Text;
                    foreach (var badPath in new[] { corrupt, unsupported, legacy })
                    {
                        openPath = badPath;
                        Click(window, open);
                        await Wait(() => open.IsEnabled && Failed("Could not open"));
                        Assert.Equal(active, diagnostics.Text);
                        Assert.Equal(badPath == legacy ? ordinaryBytes : badPath == corrupt ? corruptBytes : unsupportedBytes,
                            File.ReadAllBytes(badPath));
                        Assert.Empty(window.OwnedWindows.Where(dialog => dialog.IsVisible));
                        Assert.Contains("Your current colony is unchanged.", status.Text);
                        Assert.DoesNotContain("simulation invariant", status.Text, StringComparison.OrdinalIgnoreCase);
                        if (badPath == legacy) Assert.Contains("Open regular Darwinbots saves in Darwinbots.", status.Text);
                        else
                        {
                            Assert.Contains("may be damaged", status.Text);
                            var error = Assert.Single(window.GetVisualDescendants().OfType<Expander>(), expander => Equals(expander.Header, "Open error details"));
                            Assert.True(error.IsEffectivelyVisible);
                            Assert.False(error.IsExpanded);
                            var trace = Assert.IsType<TextBlock>(error.Content);
                            Assert.Contains(badPath == corrupt ? "unreadable resident lab checkpoint" : "unsupported resident lab format", trace.Text);
                            if (badPath == corrupt)
                            {
                                var expand = Assert.Single(error.GetVisualDescendants().OfType<ToggleButton>());
                                Click(window, expand);
                                Assert.True(error.IsExpanded && trace.IsEffectivelyVisible);
                                Capture(window, "optional-open-error-detail-720.png");
                                Click(window, expand);
                                Assert.False(error.IsExpanded);
                            }
                        }
                        Capture(window, badPath == legacy ? "ordinary-file-help-720.png" : badPath == corrupt
                            ? "corrupt-file-help-720.png" : "unsupported-version-help-720.png");
                    }
                    Click(window, step);
                    await Wait(() => save.IsEnabled && Ticked(3));

                    bool Ticked(uint tick) => diagnostics.Text?.Contains($"Committed tick {tick} ·") == true;
                    bool Failed(string prefix) => status.Text?.StartsWith(prefix, StringComparison.Ordinal) == true;
                    Window? Confirmation() => window.OwnedWindows.SingleOrDefault(dialog => dialog.IsVisible);
                    async Task Wait(Func<bool> predicate)
                    {
                        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(35));
                        try
                        {
                            while (!predicate()) await Task.Delay(25, deadline.Token);
                        }
                        catch (OperationCanceledException)
                        {
                            Assert.Fail($"Resident file picker did not settle: {status.Text}\n{diagnostics.Text}");
                        }
                    }
                }
                finally { window.Close(); }
            }, CancellationToken.None);
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public async Task NewAsksOnlyWhenNativeColonyAdvancedAndDecliningKeepsTheExactCurrentState()
    {
        var directory = Directory.CreateTempSubdirectory("darwinbots-resident-new-choice-");
        try
        {
            var checkpoint = Path.Combine(directory.FullName, "prior-colony.dbres");
            await DesktopTestApplication.Session.Dispatch(async () =>
            {
                var window = new ResidentLabWindow { WindowState = WindowState.Normal, Width = 720, Height = 520 };
                var provider = StorageProxy.Create<IStorageProvider>((method, _) => method.Name switch
                {
                    nameof(IStorageProvider.SaveFilePickerAsync) => Task.FromResult<IStorageFile?>(LocalFile(checkpoint)),
                    _ => throw new NotSupportedException(method.Name),
                });
                typeof(TopLevel).GetField("_storageProvider", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(window, provider);
                window.Show();
                try
                {
                    var create = Inspect<Button>("NewResidentColony");
                    var step = Inspect<Button>("StepResidentColony");
                    var save = Inspect<Button>("SaveResidentLab");
                    var status = Inspect<TextBlock>("ResidentStatus");
                    var diagnostics = Assert.IsType<TextBlock>(window.GetVisualDescendants().OfType<Expander>()
                        .Single(item => Equals(item.Header, "Lab details")).Content);
                    Assert.Same(create, window.FocusManager?.GetFocusedElement());
                    Press(window, Key.Enter, PhysicalKey.Enter);
                    await Until(() => Ready(37));
                    Click(window, create); // No simulation tick since creating.
                    await Until(() => Ready(38));
                    Assert.Null(Prompt());

                    Click(window, step);
                    await Until(() => Ticked(1));
                    Click(window, save);
                    await Until(() => save.IsEnabled && File.Exists(checkpoint) && status.Text?.StartsWith("Saved ") == true);
                    var saved = File.ReadAllBytes(checkpoint);
                    Click(window, create); // Exact current live tick already saved.
                    await Until(() => Ready(39));
                    Assert.Null(Prompt());

                    Click(window, step);
                    await Until(() => Ticked(1));
                    var current = diagnostics.Text;
                    Click(window, create);
                    await Until(() => Prompt() is not null);
                    var question = Assert.IsType<Window>(Prompt());
                    Assert.Same(Choice(question, "Keep colony"), question.FocusManager?.GetFocusedElement());
                    Capture(question, "new-replacement-choice-720.png");
                    Press(question, Key.Enter, PhysicalKey.Enter); // Safe default, not replacement.
                    await Until(() => create.IsEnabled && !question.IsVisible);
                    Assert.Equal(current, diagnostics.Text);
                    Assert.Same(create, window.FocusManager?.GetFocusedElement());

                    Press(window, Key.Enter, PhysicalKey.Enter);
                    await Until(() => Prompt() is not null);
                    Assert.IsType<Window>(Prompt()).Close(); // The platform close is also decline.
                    await Until(() => create.IsEnabled && Prompt() is null);
                    Assert.Equal(current, diagnostics.Text);

                    Click(window, create);
                    await Until(() => Prompt() is not null);
                    var approval = Assert.IsType<Window>(Prompt());
                    Click(approval, Choice(approval, "Start new"));
                    await Until(() => Ready(40));
                    Assert.Equal(saved, File.ReadAllBytes(checkpoint));

                    T Inspect<T>(string name) where T : Control => window.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);
                    Window? Prompt() => window.OwnedWindows.SingleOrDefault(dialog => dialog.IsVisible);
                    bool Ticked(uint tick) => step.IsEnabled && diagnostics.Text?.Contains($"Committed tick {tick} ·") == true;
                    bool Ready(uint seed) => Ticked(0) && status.Text?.Contains($"Seed {seed}.") == true;
                    async Task Until(Func<bool> predicate)
                    {
                        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(35));
                        try { while (!predicate()) await Task.Delay(25, deadline.Token); }
                        catch (OperationCanceledException) { Assert.Fail($"Resident New did not settle: {status.Text}\n{diagnostics.Text}"); }
                    }
                }
                finally { window.Close(); }
            }, CancellationToken.None);
        }
        finally { directory.Delete(recursive: true); }
    }

    private static IStorageFile LocalFile(string path)
        => StorageProxy.Create<IStorageFile>((method, _) => method.Name switch
        {
            "get_Path" => new Uri(path),
            "get_Name" => Path.GetFileName(path),
            _ => throw new NotSupportedException(method.Name)
        });

    private static void Click(Window window, Control control)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();
        var point = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;
        window.MouseMove(point, RawInputModifiers.None);
        var hit = window.InputHitTest(point) as Visual;
        Assert.True(ReferenceEquals(hit, control) || hit is not null && control.IsVisualAncestorOf(hit),
            $"'{(control as Button)?.Content ?? control.Name}' is obscured by {hit?.ToString() ?? "no hit"} at {point} in {window.Bounds.Size}.");
        window.MouseDown(point, MouseButton.Left, RawInputModifiers.None);
        window.MouseUp(point, MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }

    private static Button Choice(Window window, string label) =>
        Assert.Single(window.GetVisualDescendants().OfType<Button>(), button => Equals(button.Content, label));

    private static void Press(Window window, Key key, PhysicalKey physical)
    {
        window.KeyPress(key, RawInputModifiers.None, physical, null);
        if (window.IsVisible) window.KeyRelease(key, RawInputModifiers.None, physical, null);
        Dispatcher.UIThread.RunJobs();
    }

    private static void Capture(Window window, string filename)
    {
        if (Environment.GetEnvironmentVariable("DB2_RESIDENT_BEGINNER_FRAMES") is not { Length: > 0 } directory) return;
        Directory.CreateDirectory(directory);
        window.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        using var frame = Assert.IsAssignableFrom<Bitmap>(window.CaptureRenderedFrame());
        frame.Save(Path.Combine(directory, filename), new PngBitmapEncoderOptions());
    }
}
