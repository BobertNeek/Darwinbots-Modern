using System.Reflection;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Darwinbots.Desktop.Controls;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.Services;
using Darwinbots.Desktop.ViewModels;
using Darwinbots.Desktop.Views;
using Xunit;

namespace Darwinbots.Desktop.Tests;

public sealed class WorkshopGeneRackRenderedTests
{
    [Theory]
    [InlineData(1.0)]
    [InlineData(1.5)]
    public async Task AssemblePreviewSaveRestoreAndReleaseAnEquippedFounder(double scale)
    {
        var profile = Directory.CreateTempSubdirectory("db2-gene-rack-");
        try
        {
            await DesktopTestApplication.Session.Dispatch(async () =>
            {
                var options = new WorldSetupOptions
                {
                    Backend = "Cpu", Seed = 469, WorldWidth = 1400, WorldHeight = 900,
                    PopulationCapacity = 40, VegetablePopulationCap = 40, PreferPondView = true,
                    Species = [new("Starter", "start stop end", false, 0xff45a3c0, 1, 4_000, 0, false, 0)],
                };
                var storage = new AvaloniaDesktopStorageService(profile.FullName);
                var window = new MainWindow([], options, NativeEngineClientFactory.Instance, storage)
                {
                    WindowState = WindowState.Normal, Width = 720, Height = 520,
                };
                try
                {
                    window.SetRenderScaling(scale);
                    window.Show();
                    var model = Assert.IsType<MainWindowViewModel>(window.DataContext);
                    await Until(() => model.Status.StartsWith("WORLD READY", StringComparison.Ordinal));
                    var session = Assert.IsType<SimulationSession>(typeof(MainWindow)
                        .GetField("_session", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window));
                    var original = session.LatestSnapshot;

                    BotWorkshopWindow OpenWorkshop()
                    {
                        RenderedSliderInput.Click(window, Named<Button>(window, "BuildFounderButton"));
                        var editor = Assert.Single(window.OwnedWindows.OfType<BotWorkshopWindow>());
                        editor.SetRenderScaling(scale);
                        return editor;
                    }

                    var workshop = OpenWorkshop();
                    Named<ComboBox>(workshop, "StyleSelector").SelectedIndex = (int)FounderStyle.SunCell;
                    Named<Slider>(workshop, "EnergySlider").Value = 12_000;
                    var split = Named<Slider>(workshop, "SplitSlider");
                    split.Value = 4500;
                    RenderedSliderInput.Reveal(workshop, split);
                    Assert.True(split.Focus());
                    for (var i = 0; i < 3; i++)
                        RenderedSliderInput.Press(workshop, Key.Right, PhysicalKey.ArrowRight);
                    Assert.Equal(4650, split.Value);
                    Named<Slider>(workshop, "OffspringShareSlider").Value = 15;
                    Named<TextBox>(workshop, "FounderName").Text = "Custom photo cell";
                    var preview = Named<TextBox>(workshop, "DnaPreview");
                    var huntDetails = Visual<ToggleButton>(workshop, "HuntDetails");
                    var hunt = Visual<CheckBox>(workshop, "HuntInclude");
                    RenderedSliderInput.Click(workshop, huntDetails);
                    Assert.False(hunt.IsChecked == true);
                    var proximity = Visual<SettingSlider>(workshop, "HuntProximity");
                    Assert.False(proximity.IsEffectivelyEnabled);
                    RenderedSliderInput.Click(workshop, hunt);
                    Assert.True(proximity.IsEffectivelyEnabled);
                    var exact = RenderedSliderInput.OpenExact(workshop, proximity);
                    exact.Text = "210";
                    RenderedSliderInput.Press(workshop, Key.Enter, PhysicalKey.Enter);
                    Assert.Equal(210m, proximity.Value);
                    Assert.True(workshop.IsVisible);
                    Assert.Same(original, session.LatestSnapshot);
                    Visual<ComboBox>(workshop, "HuntShot").SelectedIndex = (int)WorkshopShot.Body;
                    Assert.Contains("*.eye5 210 >=", preview.Text);
                    Assert.Contains("-6 .shoot store", preview.Text);

                    ToggleCard(workshop, "Family");
                    var signal = Visual<SettingSlider>(workshop, "FamilySignal");
                    Assert.False(signal.IsEffectivelyEnabled);
                    Visual<ComboBox>(workshop, "FamilyMode").SelectedIndex = 1;
                    Assert.True(signal.IsEffectivelyEnabled);
                    signal.Value = 770;
                    ToggleCard(workshop, "Cruise");
                    ToggleCard(workshop, "Armor");
                    ToggleCard(workshop, "Tie");
                    Visual<ComboBox>(workshop, "TieMode").SelectedIndex = (int)WorkshopTieMode.Share;

                    ActivateWithKeyboard(workshop, hunt);
                    Assert.DoesNotContain(".shoot store", preview.Text);
                    ActivateWithKeyboard(workshop, hunt);
                    Assert.Equal(210m, proximity.Value);
                    var generated = Assert.IsType<string>(preview.Text);
                    Assert.Contains("*.in1 770 !=", generated);
                    Assert.Contains("770 .out1 store", generated);
                    Assert.Contains(".aimdx store", generated);
                    Assert.Contains(".mkshell store", generated);
                    Assert.Contains(".mkslime store", generated);
                    Assert.Contains("-1 .tieloc store", generated);
                    Assert.Contains(".mkchlr store", generated);
                    Assert.Contains("*.nrg 4650 >", generated);
                    Assert.Contains("15 .repro store", generated);
                    Assert.Single(generated.Split('\n'), line => line.Trim() == "end");

                    if (Environment.GetEnvironmentVariable("DARWINBOTS_WORKSHOP_RACK_DIR") is { Length: > 0 } directory)
                    {
                        Directory.CreateDirectory(directory);
                        Capture(workshop, huntDetails, Path.Combine(directory, $"rack-{scale:0.0}-controls.png"));
                        Named<Expander>(workshop, "GeneratedDnaSection").IsExpanded = true;
                        Capture(workshop, preview, Path.Combine(directory, $"rack-{scale:0.0}-preview.png"));
                    }

                    ClickDraftAction(workshop, "SaveWorkshopDraftButton");
                    await Until(() => Named<TextBlock>(workshop, "WorkshopDraftStatus").Text?.StartsWith("Saved", StringComparison.Ordinal) == true);
                    var file = Assert.Single(Directory.GetFiles(Path.Combine(profile.FullName, "WorkshopDrafts"), "*.workshop-draft.json"));
                    using (var json = JsonDocument.Parse(await File.ReadAllTextAsync(file)))
                        Assert.Equal(3, json.RootElement.GetProperty("version").GetInt32());
                    Assert.Same(original, session.LatestSnapshot);
                    RenderedSliderInput.Click(workshop, Named<Button>(workshop, "CancelButton"));

                    var reopened = OpenWorkshop();
                    ClickDraftAction(reopened, "LoadWorkshopDraftButton");
                    await Until(() => reopened.OwnedWindows.Any(dialog => dialog.IsVisible));
                    var chooser = Assert.Single(reopened.OwnedWindows.Where(dialog => dialog.IsVisible));
                    var load = Assert.Single(chooser.GetVisualDescendants().OfType<Button>(),
                        button => button.Name == "ConfirmWorkshopDraftLoad");
                    RenderedSliderInput.Click(chooser, load);
                    await Until(() => Named<TextBox>(reopened, "FounderName").Text == "Custom photo cell");
                    Assert.Equal(generated, Named<TextBox>(reopened, "DnaPreview").Text);

                    RenderedSliderInput.Click(reopened, Named<Button>(reopened, "ReleaseButton"));
                    await Until(() => model.Status.StartsWith("Released Custom photo cell", StringComparison.Ordinal));
                    var released = session.LatestSnapshot;
                    Assert.Equal(2, released.Population);
                    var founder = Assert.Single(released.Organisms, bot => bot.Vegetable);
                    Assert.True(founder.GeneCount > 6);
                    await session.StepAsync(12);
                    Assert.True(session.LatestSnapshot.Stats.Births > released.Stats.Births);
                }
                finally
                {
                    foreach (var owned in window.OwnedWindows.ToArray()) owned.Close();
                    typeof(MainWindow).GetField("_skipLastExitCheckpoint", BindingFlags.Instance | BindingFlags.NonPublic)!
                        .SetValue(window, true);
                    window.Close();
                }
            }, CancellationToken.None);
        }
        finally { profile.Delete(recursive: true); }
    }

    private static void ClickDraftAction(BotWorkshopWindow window, string name)
    {
        var scroll = Named<ScrollViewer>(window, "WorkshopContentsScroll");
        var action = Named<Button>(window, name);
        window.UpdateLayout();

        // The draft actions live near the top of this pane. Scroll in its empty left margin
        // after editing the rack so the pinned header cannot intercept the button's center.
        if (scroll.Offset.Y > 1)
        {
            var point = scroll.TranslatePoint(new Point(8, scroll.Viewport.Height / 2), window)!.Value;
            var wheelTarget = Assert.IsAssignableFrom<Visual>(window.InputHitTest(point));
            Assert.True(ReferenceEquals(scroll, wheelTarget) || scroll.IsVisualAncestorOf(wheelTarget));
            window.MouseMove(point);
            for (var turn = 0; turn < 24 && scroll.Offset.Y > 1; turn++)
            {
                window.MouseWheel(point, new Vector(0, 6), RawInputModifiers.None);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
            }
            Assert.InRange(scroll.Offset.Y, 0, 1);
        }

        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        var viewport = new Rect(RenderedSliderInput.LayoutOrigin(window, scroll), scroll.Viewport);
        var bounds = new Rect(RenderedSliderInput.LayoutOrigin(window, action), action.Bounds.Size);
        Assert.True(viewport.Contains(bounds.TopLeft) && viewport.Contains(bounds.BottomRight),
            $"{name} bounds {bounds} are outside scroll viewport {viewport}.");
        var position = bounds.Center;
        var hit = window.InputHitTest(position) as Visual;
        var ancestry = hit is null ? "<none>" : string.Join(" / ",
            hit.GetVisualAncestors().Prepend(hit).Select(visual =>
                visual is Control control ? $"{control.GetType().Name}#{control.Name}" : visual.GetType().Name));
        Assert.True(ReferenceEquals(action, hit) || hit is not null && action.IsVisualAncestorOf(hit),
            $"{name} bounds {bounds}, scroll viewport {viewport}, offset {scroll.Offset}: hit {ancestry} at {position}.");
        window.MouseDown(position, MouseButton.Left, RawInputModifiers.None);
        window.MouseUp(position, MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }

    private static void ToggleCard(Window window, string key)
    {
        ActivateWithKeyboard(window, Visual<ToggleButton>(window, key + "Details"));
        ActivateWithKeyboard(window, Visual<CheckBox>(window, key + "Include"));
    }

    private static void ActivateWithKeyboard(Window window, Control target)
    {
        RenderedSliderInput.Reveal(window, target);
        Assert.True(target.Focus());
        Assert.Same(target, window.FocusManager.GetFocusedElement());
        RenderedSliderInput.Press(window, Key.Space, PhysicalKey.Space);
    }

    private static T Visual<T>(Window window, string name) where T : Control =>
        Assert.Single(window.GetVisualDescendants().OfType<T>(), control => control.Name == name);

    private static T Named<T>(Window window, string name) where T : Control =>
        Assert.IsType<T>(window.FindControl<T>(name));

    private static async Task Until(Func<bool> predicate)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        while (!predicate()) await Task.Delay(12, timeout.Token);
    }

    private static void Capture(Window window, Control target, string file)
    {
        RenderedSliderInput.Reveal(window, target);
        using var frame = window.CaptureRenderedFrame()
            ?? throw new InvalidOperationException("Missing rendered Workshop frame.");
        frame.Save(file, new PngBitmapEncoderOptions());
    }
}
