using System.Reflection;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Darwinbots.Desktop.Controls;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.Services;
using Darwinbots.Desktop.ViewModels;
using Darwinbots.Desktop.Views;
using Xunit;

namespace Darwinbots.Desktop.Tests;

public sealed class BotWorkshopRenderedTests
{
    [Fact]
    public async Task BuildNamedSunCellFromCompactPondAndSeeItsRealOffspring()
    {
        await DesktopTestApplication.Session.Dispatch(async () =>
        {
            var profile = Directory.CreateTempSubdirectory("db2-workshop-");
            var world = new WorldSetupOptions
            {
                Backend = "Cpu", Seed = 484, WorldWidth = 1400, WorldHeight = 900,
                PopulationCapacity = 40, VegetablePopulationCap = 40,
                Species = [new("Starter", "start stop", false, 0xff45a3c0, 1, 4_000, 0, false, 0)],
            };
            var window = new MainWindow([], world, NativeEngineClientFactory.Instance,
                new AvaloniaDesktopStorageService(profile.FullName))
                { WindowState = WindowState.Normal, Width = 720, Height = 520 };
            var model = Assert.IsType<MainWindowViewModel>(window.DataContext);
            try
            {
                window.Show();
                await Until(() => model.Status.StartsWith("WORLD READY", StringComparison.Ordinal));
                var session = Assert.IsType<SimulationSession>(typeof(MainWindow)
                    .GetField("_session", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window));
                var launcher = Named<Button>(window, "BuildFounderButton");
                RenderedSliderInput.Click(window, launcher);
                var workshop = Assert.Single(window.OwnedWindows.OfType<BotWorkshopWindow>());
                RenderedSliderInput.Click(workshop, Named<Button>(workshop, "CancelButton"));
                Assert.Equal(1, session.LatestSnapshot.Population);

                RenderedSliderInput.Click(window, launcher);
                workshop = Assert.Single(window.OwnedWindows.OfType<BotWorkshopWindow>());
                Named<ComboBox>(workshop, "StyleSelector").SelectedIndex = 2;
                Named<TextBox>(workshop, "FounderName").Text = "Lemon leaf";
                Named<Slider>(workshop, "EnergySlider").Value = 12_000;
                var release = Named<Button>(workshop, "ReleaseButton");
                Assert.False(Named<StackPanel>(workshop, "ThrustPanel").IsVisible);
                Assert.Contains(".mkchlr store", Named<TextBox>(workshop, "DnaPreview").Text);
                if (Environment.GetEnvironmentVariable("DB2_WORKSHOP_SHOT") is { Length: > 0 } png)
                {
                    workshop.UpdateLayout();
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                    using var frame = workshop.CaptureRenderedFrame() ?? throw new InvalidOperationException("No workshop frame.");
                    using var output = File.Create(png);
                    frame.Save(output, new PngBitmapEncoderOptions());
                }
                RenderedSliderInput.Click(workshop, release);
                await Until(() => model.Status.StartsWith("Released Lemon leaf", StringComparison.Ordinal),
                    () => Named<TextBlock>(workshop, "ErrorText").Text ?? model.Status);
                var released = session.LatestSnapshot;
                Assert.Equal(2, released.Population);
                Assert.Contains(released.Species, species => species.Name == "Lemon leaf" && species.Vegetable);
                var parent = Assert.Single(released.Organisms, bot => bot.Vegetable);
                Assert.Equal(12_000, parent.Energy);
                Assert.Equal(parent.Slot, model.SelectedSlot);

                RenderedSliderInput.Click(window, Named<Button>(window, "PauseButton"));
                await session.StepAsync(12);
                var after = session.LatestSnapshot;
                Assert.True(after.Stats.Births > released.Stats.Births);
                Assert.Contains(after.Organisms, bot => bot.Vegetable && bot.LineageGeneration > parent.LineageGeneration);
            }
            finally
            {
                foreach (var owned in window.OwnedWindows.ToArray()) owned.Close();
                typeof(MainWindow).GetField("_skipLastExitCheckpoint", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .SetValue(window, true);
                window.Close();
                profile.Delete(recursive: true);
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task StartingRecipeMakesASeparateDraftWithoutChangingTheLivingFounder()
    {
        await DesktopTestApplication.Session.Dispatch(async () =>
        {
            var profile = Directory.CreateTempSubdirectory("db2-workshop-recipe-");
            var world = new WorldSetupOptions
            {
                Backend = "Cpu", Seed = 484, WorldWidth = 1400, WorldHeight = 900,
                PopulationCapacity = 40, VegetablePopulationCap = 40, FixedBotRadii = true,
                Species = [new("Starter", "start stop", false, 0xff45a3c0, 1, 4_000, 0, false, 0)
                {
                    Placement = new(SpeciesPlacementMode.Fixed, 700, 450),
                }],
            };
            var window = new MainWindow([], world, NativeEngineClientFactory.Instance,
                new AvaloniaDesktopStorageService(profile.FullName))
                { WindowState = WindowState.Normal, Width = 720, Height = 520 };
            var model = Assert.IsType<MainWindowViewModel>(window.DataContext);
            try
            {
                window.Show();
                await Until(() => model.Status.StartsWith("WORLD READY", StringComparison.Ordinal));
                var session = Assert.IsType<SimulationSession>(typeof(MainWindow)
                    .GetField("_session", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window));
                var stock = Assert.Single(session.LatestSnapshot.Organisms);
                var stockKey = new OrganismKey(stock.Slot, stock.Generation);
                var launcher = Named<Button>(window, "BuildFounderButton");

                // Start with a real selected stock cell. It was not made in the live Workshop.
                var viewport = Named<WorldViewport>(window, "Viewport");
                window.UpdateLayout();
                var center = viewport.TranslatePoint(new Point(viewport.Bounds.Width / 2, viewport.Bounds.Height / 2), window)!.Value;
                Assert.Same(viewport, window.InputHitTest(center));
                window.MouseDown(center, MouseButton.Left, RawInputModifiers.None);
                window.MouseUp(center, MouseButton.Left, RawInputModifiers.None);
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(stockKey, model.SelectedKey);
                var initial = OpenWorkshop();
                Assert.False(Named<StackPanel>(initial, "StartingRecipePanel").IsEffectivelyVisible);
                Named<ComboBox>(initial, "StyleSelector").SelectedIndex = (int)FounderStyle.Roamer;
                Named<TextBox>(initial, "FounderName").Text = "Amber skipper";
                Named<Slider>(initial, "ThrustSlider").Value = 45;
                Named<Slider>(initial, "EnergySlider").Value = 7_500;
                Named<Slider>(initial, "SplitSlider").Value = 9_500;
                Named<Slider>(initial, "OffspringShareSlider").Value = 40;
                var originalPreview = Named<TextBox>(initial, "DnaPreview").Text;
                RenderedSliderInput.Click(initial, Named<Button>(initial, "ReleaseButton"));
                await Until(() => model.Status.StartsWith("Released Amber skipper.", StringComparison.Ordinal));
                var source = Assert.IsType<OrganismSnapshot>(model.SelectedOrganism);
                var sourceKey = new OrganismKey(source.Slot, source.Generation);
                Assert.NotEqual(stockKey, sourceKey);
                Assert.Equal(2, session.LatestSnapshot.Population);
                var originalDna = await session.ReadRobotDnaAsync(sourceKey);

                // A deliberate fixture-only native edit models a later change. The draft
                // must still use the recorded starting program, not this altered live cell.
                await session.ReplaceDnaAsync(source.Slot, source.Generation, "start 7 .aimdx store stop");
                var changedDna = await session.ReadRobotDnaAsync(sourceKey);
                Assert.NotEqual(originalDna, changedDna);
                // The same native actor can be renamed without changing its original
                // Workshop recipe. The offer must not claim its old name is current.
                Assert.True(await session.RenameRobotFounderAsync(sourceKey, "Cobalt skipper"));
                var renamed = Assert.Single(session.LatestSnapshot.Organisms,
                    cell => cell.Slot == sourceKey.Slot && cell.Generation == sourceKey.Generation);
                Assert.Equal(source.UniqueId, renamed.UniqueId);
                Assert.Equal("Cobalt skipper", renamed.FounderName);
                Assert.Equal(changedDna, await session.ReadRobotDnaAsync(sourceKey));
                var unchangedWorld = await session.SaveAsync();
                var unchangedTick = session.LatestSnapshot.Tick;
                var copy = OpenWorkshop();
                Assert.Equal((int)FounderStyle.Grazer, Named<ComboBox>(copy, "StyleSelector").SelectedIndex);
                var use = Named<Button>(copy, "UseStartingRecipeButton");
                Assert.True(use.IsEffectivelyVisible);
                Assert.Equal("Starting recipe: Amber skipper", Named<TextBlock>(copy, "StartingRecipeSource").Text);
                Assert.Equal("Use the selected founder’s starting recipe", AutomationProperties.GetName(use));
                Capture(copy, "01-recipe-offer.png");
                for (var i = 0; i < 20 && !ReferenceEquals(copy.FocusManager?.GetFocusedElement(), use); ++i)
                    RenderedSliderInput.Press(copy, Key.Tab, PhysicalKey.Tab);
                Assert.Same(use, copy.FocusManager?.GetFocusedElement());
                RenderedSliderInput.Press(copy, Key.Space, PhysicalKey.Space);
                var name = Named<TextBox>(copy, "FounderName");
                Assert.Same(name, copy.FocusManager?.GetFocusedElement());
                Assert.Equal("Amber skipper copy", name.Text);
                Assert.Equal((int)FounderStyle.Roamer, Named<ComboBox>(copy, "StyleSelector").SelectedIndex);
                Assert.Equal(45, Named<Slider>(copy, "ThrustSlider").Value);
                Assert.Equal(7_500, Named<Slider>(copy, "EnergySlider").Value);
                Assert.Equal(9_500, Named<Slider>(copy, "SplitSlider").Value);
                Assert.Equal(40, Named<Slider>(copy, "OffspringShareSlider").Value);
                Assert.Equal(originalPreview, Named<TextBox>(copy, "DnaPreview").Text);
                Assert.Equal(unchangedWorld, await session.SaveAsync());
                Capture(copy, "02-copied-draft.png");

                // Editing the draft is also inert until the normal Release action.
                Named<Slider>(copy, "ThrustSlider").Value = 55;
                RenderedSliderInput.Press(copy, Key.Escape, PhysicalKey.Escape);
                await Until(() => !copy.IsVisible);
                Assert.Equal(sourceKey, model.SelectedKey);
                Assert.Equal(unchangedTick, session.LatestSnapshot.Tick);
                Assert.Equal(unchangedWorld, await session.SaveAsync());
                Assert.Equal(changedDna, await session.ReadRobotDnaAsync(sourceKey));

                var again = OpenWorkshop();
                RenderedSliderInput.Click(again, Named<Button>(again, "UseStartingRecipeButton"));
                again.KeyTextInput("Fresh skipper");
                Assert.Equal("Fresh skipper", Named<TextBox>(again, "FounderName").Text);
                RenderedSliderInput.Click(again, Named<Button>(again, "ReleaseButton"));
                await Until(() => model.Status.StartsWith("Released Fresh skipper.", StringComparison.Ordinal));
                var newFounder = Assert.IsType<OrganismSnapshot>(model.SelectedOrganism);
                var newKey = new OrganismKey(newFounder.Slot, newFounder.Generation);
                Assert.NotEqual(sourceKey, newKey);
                Assert.Equal(3, session.LatestSnapshot.Population);
                Assert.Contains(session.LatestSnapshot.Species, species => species.Name == "Fresh skipper");
                Assert.Equal(7_500, newFounder.Energy);
                Assert.Equal(originalDna, await session.ReadRobotDnaAsync(newKey));
                Assert.Equal(changedDna, await session.ReadRobotDnaAsync(sourceKey));
                Capture(window, "03-separate-live-founder.png");

                // Returning to the unrelated stock cell cannot recycle either earlier recipe.
                model.Select(stockKey);
                var unrelated = OpenWorkshop();
                Assert.False(Named<StackPanel>(unrelated, "StartingRecipePanel").IsEffectivelyVisible);
                RenderedSliderInput.Click(unrelated, Named<Button>(unrelated, "CancelButton"));
                Assert.Equal(3, session.LatestSnapshot.Population);

                BotWorkshopWindow OpenWorkshop()
                {
                    RenderedSliderInput.Click(window, launcher);
                    return Assert.Single(window.OwnedWindows.OfType<BotWorkshopWindow>(), dialog => dialog.IsVisible);
                }
            }
            finally
            {
                foreach (var owned in window.OwnedWindows.ToArray()) owned.Close();
                typeof(MainWindow).GetField("_skipLastExitCheckpoint", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .SetValue(window, true);
                window.Close();
                profile.Delete(recursive: true);
            }
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(DesktopUiTheme.Light)]
    [InlineData(DesktopUiTheme.Dark)]
    public async Task BuildBotRemainsReadableOverTheClassicPlayfieldDuringPointerUse(DesktopUiTheme theme)
    {
        await DesktopTestApplication.Session.Dispatch(async () =>
        {
            var profile = Directory.CreateTempSubdirectory("db2-workshop-contrast-");
            var previous = DesktopUiPreferences.Theme;
            DesktopUiPreferences.ApplyTheme(theme);
            var world = new WorldSetupOptions
            {
                Backend = "Cpu", Seed = 484, WorldWidth = 1400, WorldHeight = 900,
                PopulationCapacity = 12,
                GlobalSettings = new() { Main = new() { OldColors = true } },
                Species = [new("Starter", "start stop", false, 0xff45a3c0, 1, 4_000, 0, false, 0)],
            };
            var window = new MainWindow([], world, NativeEngineClientFactory.Instance,
                new AvaloniaDesktopStorageService(profile.FullName))
                { WindowState = WindowState.Normal, Width = 720, Height = 520 };
            try
            {
                window.Show();
                var model = Assert.IsType<MainWindowViewModel>(window.DataContext);
                await Until(() => model.Status.StartsWith("WORLD READY", StringComparison.Ordinal));
                DesktopUiPreferences.ApplyTheme(theme);
                Assert.Equal(theme == DesktopUiTheme.Dark ? ThemeVariant.Dark : ThemeVariant.Light,
                    Application.Current!.RequestedThemeVariant);
                Assert.True(Named<WorldViewport>(window, "Viewport").OldColors);

                var launcher = Named<Button>(window, "BuildFounderButton");
                RenderedSliderInput.Reveal(window, launcher);
                Assert.Equal("Build a custom bot", AutomationProperties.GetName(launcher));
                Assert.Equal("Build bot", launcher.Content);
                var point = launcher.TranslatePoint(new Point(launcher.Bounds.Width / 2, launcher.Bounds.Height / 2), window)!.Value;
                var hit = Assert.IsAssignableFrom<Visual>(window.InputHitTest(point));
                Assert.True(ReferenceEquals(hit, launcher) || launcher.IsVisualAncestorOf(hit));
                window.MouseMove(new Point(5, 5), RawInputModifiers.None);
                CheckPresenter("normal");
                window.MouseMove(point, RawInputModifiers.None);
                Dispatcher.UIThread.RunJobs();
                Assert.True(launcher.IsPointerOver);
                CheckPresenter("hover");
                window.MouseDown(point, MouseButton.Left, RawInputModifiers.None);
                Dispatcher.UIThread.RunJobs();
                Assert.True(launcher.IsPressed);
                CheckPresenter("pressed");
                window.MouseUp(point, MouseButton.Left, RawInputModifiers.None);
                Dispatcher.UIThread.RunJobs();
                var workshop = Assert.Single(window.OwnedWindows.OfType<BotWorkshopWindow>(), dialog => dialog.IsVisible);
                RenderedSliderInput.Click(workshop, Named<Button>(workshop, "CancelButton"));

                void CheckPresenter(string state)
                {
                    window.UpdateLayout();
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                    Dispatcher.UIThread.RunJobs();
                    var presenter = Assert.Single(launcher.GetVisualDescendants().OfType<ContentPresenter>(),
                        control => control.Name == "PART_ContentPresenter");
                    var fg = Paint(presenter.Foreground ?? launcher.Foreground);
                    var bg = Paint(presenter.Background);
                    Assert.Equal(255, bg.A);
                    Assert.Equal(255, fg.A);
                    var a = Luminance(fg);
                    var b = Luminance(bg);
                    var contrast = (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
                    Assert.True(contrast >= 4.5, $"{theme} {state}, Build bot: {contrast:F2}:1 contrast.");
                    Capture(window, $"04-launcher-{theme}-{state}.png");
                }
            }
            finally
            {
                foreach (var owned in window.OwnedWindows.ToArray()) owned.Close();
                typeof(MainWindow).GetField("_skipLastExitCheckpoint", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .SetValue(window, true);
                window.Close();
                DesktopUiPreferences.ApplyTheme(previous);
                profile.Delete(recursive: true);
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task NamedDraftSurvivesAnotherPondAndNeverReleasesOrOverwrites()
    {
        await DesktopTestApplication.Session.Dispatch(async () =>
        {
            var profile = Directory.CreateTempSubdirectory("db2-named-workshop-draft-");
            var paths = Path.Combine(profile.FullName, "WorkshopDrafts");
            MainWindow? first = null;
            MainWindow? second = null;
            try
            {
                first = await OpenPond(484);
                var releaseWorld = Session(first);
                var before = await releaseWorld.SaveAsync();
                var writer = OpenWorkshop(first);
                Named<ComboBox>(writer, "StyleSelector").SelectedIndex = (int)FounderStyle.Roamer;
                Named<TextBox>(writer, "FounderName").Text = "Blue reef";
                Named<Slider>(writer, "ThrustSlider").Value = 50;
                Named<Slider>(writer, "EnergySlider").Value = 7_500;
                Named<Slider>(writer, "SplitSlider").Value = 9_500;
                Named<Slider>(writer, "OffspringShareSlider").Value = 65;
                var originalPreview = Named<TextBox>(writer, "DnaPreview").Text;
                await SaveDraft(writer, "Saved Blue reef");
                Assert.Equal(before, await releaseWorld.SaveAsync());
                Assert.Equal(1, releaseWorld.LatestSnapshot.Population);
                var savedPath = Assert.Single(Directory.GetFiles(paths, "*.workshop-draft.json"));
                var savedBytes = await File.ReadAllBytesAsync(savedPath);
                using (var written = JsonDocument.Parse(savedBytes))
                {
                    Assert.Equal(2, written.RootElement.GetProperty("version").GetInt32());
                    Assert.Equal(65, written.RootElement.GetProperty("offspringSharePercent").GetInt32());
                }

                Named<TextBox>(writer, "FounderName").Text = "BLUE REEF";
                Named<Slider>(writer, "EnergySlider").Value = 11_000;
                await SaveDraft(writer, "A saved draft already has this name");
                Assert.Equal(savedBytes, await File.ReadAllBytesAsync(savedPath));
                Assert.Single(Directory.GetFiles(paths));
                Assert.Equal(before, await releaseWorld.SaveAsync());
                RenderedSliderInput.Press(writer, Key.Escape, PhysicalKey.Escape);
                await Until(() => !writer.IsVisible);
                CloseWorld(first);
                first = null;

                // A golden version-1 file made from the exact previous Workshop program.
                const string baseline = """
                    {"kind":"darwinbots.workshop-draft","version":1,"name":"Baseline leaf","style":"sun-cell","thrust":30,"startingEnergy":5000,"splitThreshold":6000,"programSha256":"51F3832CD10AC340CE2B9828B91510954EC0754EF793E2C4106720160D1AA926"}
                    """;
                var baselinePath = Path.Combine(paths,
                    "1F0EAA5A671A85FE0F709CCFE4A9B7BFF3165D22AB246AD1C5A4BA0CA60F6223.workshop-draft.json");
                await File.WriteAllTextAsync(baselinePath, baseline);
                // "null" is not an omitted v1 field. The valid key and historical DNA
                // fingerprint isolate decoder behavior from matching-file rejection.
                const string malformed = """
                    {"kind":"darwinbots.workshop-draft","version":1,"name":"Invalid leaf","style":"sun-cell","thrust":30,"startingEnergy":5000,"splitThreshold":6000,"programSha256":"51F3832CD10AC340CE2B9828B91510954EC0754EF793E2C4106720160D1AA926","offspringSharePercent":null}
                    """;
                var malformedPath = Path.Combine(paths,
                    "6131BB8F48C45872AFC2A2EE5A63AC6B08C774627EB6F25343D764DA3B098264.workshop-draft.json");
                await File.WriteAllTextAsync(malformedPath, malformed);
                var badPath = Path.Combine(paths, "incomplete.workshop-draft.json");
                var badBytes = new byte[1_025]; // bounded decoder should skip this file without reopening it as DNA
                await File.WriteAllBytesAsync(badPath, badBytes);
                second = await OpenPond(113); // new native session and independent storage object, same private profile
                var destination = Session(second);
                Assert.NotSame(releaseWorld, destination);
                var savedBeforeLoad = await destination.SaveAsync();
                var reader = OpenWorkshop(second);
                var name = Named<TextBox>(reader, "FounderName");
                name.Text = "Unsaved experiment";
                var firstPicker = await OpenPicker(reader);
                Assert.Contains(firstPicker.GetVisualDescendants().OfType<TextBlock>(),
                    label => label.Text?.Contains("Some saved drafts could not be read", StringComparison.Ordinal) == true);
                var list = Assert.Single(firstPicker.GetVisualDescendants().OfType<ListBox>(),
                    control => control.Name == "SavedWorkshopDraftList");
                Assert.Equal(new[] { "Baseline leaf", "Blue reef" }, list.Items.Cast<string>().ToArray());
                RenderedSliderInput.Press(firstPicker, Key.Escape, PhysicalKey.Escape);
                await Until(() => !firstPicker.IsVisible && Named<Button>(reader, "LoadWorkshopDraftButton").IsEnabled);
                Assert.Equal("Unsaved experiment", name.Text);
                Assert.Equal(savedBeforeLoad, await destination.SaveAsync());

                var picker = await OpenPicker(reader);
                var choices = Assert.Single(picker.GetVisualDescendants().OfType<ListBox>(),
                    control => control.Name == "SavedWorkshopDraftList");
                Assert.Equal("Baseline leaf", choices.SelectedItem);
                await Until(() => ReferenceEquals(picker.FocusManager?.GetFocusedElement(), choices.ContainerFromIndex(0)));
                Assert.IsType<ListBoxItem>(picker.FocusManager?.GetFocusedElement());
                RenderedSliderInput.Press(picker, Key.Down, PhysicalKey.ArrowDown);
                Assert.Equal("Blue reef", choices.SelectedItem);
                var use = Assert.Single(picker.GetVisualDescendants().OfType<Button>(), control => control.Name == "ConfirmWorkshopDraftLoad");
                for (var i = 0; i < 20 && !ReferenceEquals(picker.FocusManager?.GetFocusedElement(), use); ++i)
                    RenderedSliderInput.Press(picker, Key.Tab, PhysicalKey.Tab);
                Assert.Same(use, picker.FocusManager?.GetFocusedElement());
                RenderedSliderInput.Press(picker, Key.Space, PhysicalKey.Space);
                await Until(() => !picker.IsVisible && name.Text == "Blue reef");
                Assert.Equal((int)FounderStyle.Roamer, Named<ComboBox>(reader, "StyleSelector").SelectedIndex);
                Assert.Equal(50, Named<Slider>(reader, "ThrustSlider").Value);
                Assert.Equal(7_500, Named<Slider>(reader, "EnergySlider").Value);
                Assert.Equal(9_500, Named<Slider>(reader, "SplitSlider").Value);
                Assert.Equal(65, Named<Slider>(reader, "OffspringShareSlider").Value);
                Assert.Equal(originalPreview, Named<TextBox>(reader, "DnaPreview").Text);
                Capture(reader, "05-restored-private-draft.png");

                var legacyPicker = await OpenPicker(reader);
                var legacyOptions = Assert.Single(legacyPicker.GetVisualDescendants().OfType<ListBox>(),
                    control => control.Name == "SavedWorkshopDraftList");
                Assert.Equal("Baseline leaf", legacyOptions.SelectedItem);
                var loadLegacy = Assert.Single(legacyPicker.GetVisualDescendants().OfType<Button>(),
                    control => control.Name == "ConfirmWorkshopDraftLoad");
                RenderedSliderInput.Click(legacyPicker, loadLegacy);
                await Until(() => !legacyPicker.IsVisible && name.Text == "Baseline leaf");
                Assert.Equal(35, Named<Slider>(reader, "OffspringShareSlider").Value);
                Assert.Contains("35 .repro store", Named<TextBox>(reader, "DnaPreview").Text);
                RenderedSliderInput.Press(reader, Key.Escape, PhysicalKey.Escape);
                await Until(() => !reader.IsVisible);
                Assert.Equal(1, destination.LatestSnapshot.Population);
                Assert.Equal(savedBeforeLoad, await destination.SaveAsync());
                Assert.Equal(savedBytes, await File.ReadAllBytesAsync(savedPath));
                Assert.Equal(baseline, await File.ReadAllTextAsync(baselinePath));
                Assert.Equal(malformed, await File.ReadAllTextAsync(malformedPath));
                Assert.Equal(badBytes, await File.ReadAllBytesAsync(badPath));
            }
            finally
            {
                foreach (var window in new[] { first, second })
                    if (window is not null) CloseWorld(window);
                profile.Delete(recursive: true);
            }

            async Task<MainWindow> OpenPond(ulong seed)
            {
                var setup = new WorldSetupOptions
                {
                    Backend = "Cpu", Seed = seed, WorldWidth = 1400, WorldHeight = 900, PopulationCapacity = 16,
                    Species = [new("Starter", "start stop", false, 0xff45a3c0, 1, 4_000, 0, false, 0)],
                };
                var window = new MainWindow([], setup, NativeEngineClientFactory.Instance,
                    new AvaloniaDesktopStorageService(profile.FullName)) { WindowState = WindowState.Normal, Width = 720, Height = 520 };
                var model = Assert.IsType<MainWindowViewModel>(window.DataContext);
                window.Show();
                await Until(() => model.Status.StartsWith("WORLD READY", StringComparison.Ordinal));
                return window;
            }

            static SimulationSession Session(MainWindow window) =>
                Assert.IsType<SimulationSession>(typeof(MainWindow)
                    .GetField("_session", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window));

            static BotWorkshopWindow OpenWorkshop(MainWindow world)
            {
                RenderedSliderInput.Click(world, Named<Button>(world, "BuildFounderButton"));
                return Assert.Single(world.OwnedWindows.OfType<BotWorkshopWindow>(), dialog => dialog.IsVisible);
            }

            static async Task SaveDraft(BotWorkshopWindow workshop, string expected)
            {
                RenderedSliderInput.Click(workshop, Named<Button>(workshop, "SaveWorkshopDraftButton"));
                var status = Named<TextBlock>(workshop, "WorkshopDraftStatus");
                await Until(() => status.IsVisible && status.Text?.StartsWith(expected, StringComparison.Ordinal) == true,
                    () => status.Text ?? "No draft status");
            }

            static async Task<Window> OpenPicker(BotWorkshopWindow workshop)
            {
                RenderedSliderInput.Click(workshop, Named<Button>(workshop, "LoadWorkshopDraftButton"));
                const string title = "Load Workshop draft";
                await Until(() => workshop.OwnedWindows.Any(dialog => dialog.IsVisible && dialog.Title == title));
                return Assert.Single(workshop.OwnedWindows, dialog => dialog.IsVisible && dialog.Title == title);
            }

            static void CloseWorld(MainWindow world)
            {
                foreach (var owned in world.OwnedWindows.ToArray())
                {
                    foreach (var prompt in owned.OwnedWindows.ToArray()) prompt.Close();
                    owned.Close();
                }
                typeof(MainWindow).GetField("_skipLastExitCheckpoint", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .SetValue(world, true);
                world.Close();
            }
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(6_000, 25, true)]
    [InlineData(6_000, 65, true)]
    [InlineData(24_000, 65, false)]
    public async Task DivideWhenFullDraftReleasesTheRealNativeProgram(int threshold, int share, bool shouldDivide)
    {
        await DesktopTestApplication.Session.Dispatch(async () =>
        {
            var profile = Directory.CreateTempSubdirectory("db2-workshop-snap-in-");
            var setup = new WorldSetupOptions
            {
                Backend = "Cpu", Seed = 484, WorldWidth = 1_400, WorldHeight = 900, TicksPerUpdate = 1,
                PopulationCapacity = 40, VegetablePopulationCap = 40,
                Species = [new("Starter", "start stop", false, 0xff45a3c0, 1, 4_000, 0, false, 0)
                {
                    Placement = new(SpeciesPlacementMode.Fixed, 700, 450),
                }],
            };
            var pond = new MainWindow([], setup, NativeEngineClientFactory.Instance,
                new AvaloniaDesktopStorageService(profile.FullName))
                { WindowState = WindowState.Normal, Width = 720, Height = 520 };
            try
            {
                pond.Show();
                var model = Assert.IsType<MainWindowViewModel>(pond.DataContext);
                await Until(() => model.NativeCycle.HasValue && model.Status.StartsWith("WORLD READY", StringComparison.Ordinal));
                var session = Assert.IsType<SimulationSession>(typeof(MainWindow)
                    .GetField("_session", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(pond));
                var previous = Assert.Single(session.LatestSnapshot.Organisms);
                var previousKey = new OrganismKey(previous.Slot, previous.Generation);
                var previousDna = await session.ReadRobotDnaAsync(previousKey);
                var unchanged = await session.SaveAsync();
                var tickBeforeRelease = session.LatestSnapshot.Tick;

                RenderedSliderInput.Click(pond, Named<Button>(pond, "BuildFounderButton"));
                var editor = Assert.Single(pond.OwnedWindows.OfType<BotWorkshopWindow>(), window => window.IsVisible);
                Named<ComboBox>(editor, "StyleSelector").SelectedIndex = (int)FounderStyle.SunCell;
                Named<TextBox>(editor, "FounderName").Text = "Sun divider";
                Named<Slider>(editor, "EnergySlider").Value = 12_000;
                Named<Slider>(editor, "SplitSlider").Value = threshold;
                var slider = Named<Slider>(editor, "OffspringShareSlider");
                Assert.Equal("Energy and body share for offspring", AutomationProperties.GetName(slider));
                for (var i = 0; i < 30 && !slider.IsFocused; ++i)
                    RenderedSliderInput.Press(editor, Key.Tab, PhysicalKey.Tab);
                Assert.Same(slider, editor.FocusManager?.GetFocusedElement());
                for (var i = 0; i < 20 && slider.Value != share; ++i)
                {
                    var up = slider.Value < share;
                    RenderedSliderInput.Press(editor, up ? Key.Right : Key.Left,
                        up ? PhysicalKey.ArrowRight : PhysicalKey.ArrowLeft);
                }
                Assert.Equal(share, slider.Value);
                Assert.EndsWith($"{share}%", Named<TextBlock>(editor, "OffspringShareReadout").Text);
                Capture(editor, $"snap-in-{threshold}-{share}-slider.png");

                var previewSection = Named<Expander>(editor, "GeneratedDnaSection");
                var scroll = Named<ScrollViewer>(editor, "WorkshopContentsScroll");
                CompactSetupRenderedTests.ScrollUntil(editor, scroll, previewSection, -1);
                CompactSetupRenderedTests.Click(editor, previewSection);
                Assert.True(previewSection.IsExpanded);
                var preview = Named<TextBox>(editor, "DnaPreview");
                Assert.True(preview.IsReadOnly);
                var dna = Assert.IsType<string>(preview.Text);
                Assert.Contains($"*.nrg {threshold} >", dna);
                Assert.Contains($"{share} .repro store", dna);
                Assert.Contains("160 .mkchlr store", dna);
                Assert.Equal(1, dna.Split(".repro store", StringSplitOptions.None).Length - 1);
                Assert.Equal("end", dna.ReplaceLineEndings("\n").Split('\n')[^1]);
                Capture(editor, $"snap-in-{threshold}-{share}-program.png");
                Assert.Equal(tickBeforeRelease, session.LatestSnapshot.Tick);
                Assert.Equal(unchanged, await session.SaveAsync());
                Assert.Equal(previousDna, await session.ReadRobotDnaAsync(previousKey));

                RenderedSliderInput.Click(editor, Named<Button>(editor, "ReleaseButton"));
                await Until(() => !editor.IsVisible && model.Status.StartsWith("Released Sun divider.", StringComparison.Ordinal),
                    () => Named<TextBlock>(editor, "ErrorText").Text ?? model.Status);
                var initial = session.LatestSnapshot;
                Assert.Equal(tickBeforeRelease, initial.Tick);
                Assert.Equal(2, initial.Population);
                var founder = Assert.Single(initial.Organisms, cell => cell.Vegetable);
                Assert.Equal(12_000, founder.Energy);
                Assert.True(founder.UniqueId > 0);
                Assert.Equal(previousDna, await session.ReadRobotDnaAsync(previousKey));

                OrganismSnapshot? offspring = null;
                for (var i = 0; i < 12 && offspring is null; ++i)
                {
                    var current = session.LatestSnapshot.Tick;
                    RenderedSliderInput.Press(pond, Key.F7, PhysicalKey.F7);
                    await Until(() => model.Tick > current);
                    var cut = session.LatestSnapshot;
                    Assert.Equal(current + 1, cut.Tick);
                    offspring = cut.Organisms.SingleOrDefault(cell => cell.Exists && !cell.IsCorpse
                        && cell.ParentAbsoluteId == founder.UniqueId);
                }
                if (!shouldDivide)
                {
                    Assert.Null(offspring);
                    Assert.Equal(initial.Stats.Births, session.LatestSnapshot.Stats.Births);
                    return;
                }
                var child = Assert.IsType<OrganismSnapshot>(offspring);
                var parent = Assert.Single(session.LatestSnapshot.Organisms, cell =>
                    cell.Slot == founder.Slot && cell.Generation == founder.Generation && cell.UniqueId == founder.UniqueId);
                Assert.True(child.Vegetable && child.LineageGeneration > parent.LineageGeneration);
                var fraction = share / 100d;
                Assert.InRange(child.Energy / (double)(parent.Energy + child.Energy), fraction - .045, fraction + .045);
                Assert.InRange(child.Body / (double)(parent.Body + child.Body), fraction - .045, fraction + .045);
            }
            finally
            {
                foreach (var owned in pond.OwnedWindows.ToArray()) owned.Close();
                typeof(MainWindow).GetField("_skipLastExitCheckpoint", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .SetValue(pond, true);
                pond.Close();
                profile.Delete(recursive: true);
            }
        }, CancellationToken.None);
    }

    private static Color Paint(IBrush? brush) => Assert.IsAssignableFrom<ISolidColorBrush>(brush).Color;

    private static double Luminance(Color color)
    {
        static double Linear(byte b) => b / 255d <= 0.04045 ? b / 255d / 12.92 : Math.Pow((b / 255d + 0.055) / 1.055, 2.4);
        return .2126 * Linear(color.R) + .7152 * Linear(color.G) + .0722 * Linear(color.B);
    }

    private static void Capture(Window window, string file)
    {
        if (Environment.GetEnvironmentVariable("DB2_WORKSHOP_RECIPE_SHOTS") is not { Length: > 0 } directory) return;
        Directory.CreateDirectory(directory);
        window.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        using var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("No workshop frame.");
        using var output = File.Create(Path.Combine(directory, file));
        frame.Save(output, new PngBitmapEncoderOptions());
    }

    [Theory]
    [InlineData(FounderStyle.Grazer)]
    [InlineData(FounderStyle.Roamer)]
    [InlineData(FounderStyle.SunCell)]
    public async Task EachWorkshopProgramRunsInTheNativeEngine(FounderStyle style)
    {
        var definition = BotWorkshop.Build("Custom starter", style, 25, 12_000, 6_000);
        var engine = NativeEngineClientFactory.Instance.Create(new WorldSetupOptions
        { Backend = "Cpu", Seed = 118, PopulationCapacity = 40, VegetablePopulationCap = 40 });
        await using var session = new SimulationSession(engine);
        var report = await session.ImportSpeciesAsync(definition);
        Assert.Empty(report.CompatibilityWarnings);
        var initial = Assert.Single(session.LatestSnapshot.Organisms);
        Assert.Equal(style == FounderStyle.SunCell, initial.Vegetable);
        await session.StepAsync(12);
        Assert.True(session.LatestSnapshot.Stats.Births >= 1);
    }

    private static T Named<T>(Window window, string name) where T : Control =>
        Assert.IsType<T>(window.FindControl<T>(name));

    private static async Task Until(Func<bool> condition, Func<string>? message = null)
    {
        for (var i = 0; i < 160 && !condition(); i++) await Task.Delay(25);
        Assert.True(condition(), message?.Invoke());
    }
}
