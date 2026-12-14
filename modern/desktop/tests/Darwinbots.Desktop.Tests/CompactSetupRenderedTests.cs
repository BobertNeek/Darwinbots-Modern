using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Darwinbots.Desktop.Controls;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.Services;
using Darwinbots.Desktop.Views;
using Xunit;

namespace Darwinbots.Desktop.Tests;

public sealed class CompactSetupRenderedTests
{
    [Theory]
    [InlineData(720, 520)]
    [InlineData(1080, 720)]
    public async Task PointerSettingsRoundTrip(int windowWidth, int windowHeight)
    {
        await DesktopTestApplication.Session.Dispatch(() =>
        {
            var original = new DesktopSettings
            {
                Backend = "Cpu", OrganismCapacity = 317, WorldWidth = 16001.5f, WorldHeight = 12001.5f,
                VegetablePopulationCap = 17, Seed = 731, TicksPerUpdate = 13,
                Species = [new("Reference", "start\nstop", false, 0xff116677, 2, 1000, 0, false, 0)],
            };
            var storage = new SettingsWorkflowStorage { SettingsToOpen = ThroughSetFile(original) };
            var setup = OpenSetup(storage, windowWidth, windowHeight);
            try
            {
                var compact = windowWidth < 1080;
                Assert.Equal(new Size(windowWidth, windowHeight), setup.Bounds.Size);
                Assert.Equal(compact, Named<Border>(setup, "CompactSetupNavigation").IsVisible);
                Assert.Equal(!compact, Named<Border>(setup, "WideSetupNavigation").IsVisible);
                Assert.True(IsHit(Named<Button>(setup, "CreateWorldButton"), setup));
                Assert.True(IsHit(Named<RadioButton>(setup, "StarterMode"), setup));
                Capture(setup, $"new-world-{windowWidth}-culture.png");
                if (compact) Click(setup, Named<RadioButton>(setup, "CompactWorld"));
                Assert.Equal(!compact, Named<ScrollViewer>(setup, "SpeciesRosterScroll").IsVisible);
                Assert.True(IsHit(Named<Button>(setup, "CreateWorldButton"), setup));
                var width = Named<SettingSlider>(setup, "WorldWidth");
                var settings = Named<Border>(setup, "WorldSettingsPanel");
                var scroll = Assert.IsType<ScrollViewer>(settings.Child);
                var load = Named<Button>(setup, "LoadSettingsButton");
                var save = Named<Button>(setup, "SaveSettingsButton");
                ScrollUntil(setup, scroll, load, -1);
                Click(setup, load);
                Assert.Equal("SETTINGS LOADED", Named<TextBlock>(setup, "SetupStatus").Text);
                Assert.Equal(16001.5m, width.Value);

                var readout = Part<Button>(width, "SettingReadout");
                ScrollUntil(setup, scroll, readout, 1);
                Capture(setup, $"new-world-{windowWidth}-settings.png");
                Click(setup, readout);
                var entry = Part<TextBox>(width, "SettingEntry");
                Assert.Same(entry, setup.FocusManager.GetFocusedElement());
                setup.KeyTextInput(16384.25m.ToString(System.Globalization.CultureInfo.CurrentCulture));
                Press(setup, Key.Enter, PhysicalKey.Enter);
                Assert.False(entry.IsVisible);
                Assert.Equal(16384.25m, width.Value);

                ScrollUntil(setup, scroll, save, -1);
                Click(setup, save);
                Assert.Equal("SETTINGS SAVED", Named<TextBlock>(setup, "SetupStatus").Text);
                var restored = ThroughSetFile(Assert.IsType<DesktopSettings>(storage.SavedSettings));
                Assert.Equal((16384.25f, 12001.5f, 317, 17, 731UL, 13u),
                    (restored.WorldWidth, restored.WorldHeight, restored.OrganismCapacity, restored.VegetablePopulationCap,
                     restored.Seed.GetValueOrDefault(), restored.TicksPerUpdate));
                Capture(setup, $"new-world-{windowWidth}-saved.png");
                if (compact)
                {
                    setup.Width = 1080;
                    Redraw(setup);
                    Assert.True(Named<ScrollViewer>(setup, "SpeciesRosterScroll").IsVisible);
                    setup.Width = 720;
                    Redraw(setup);
                    Assert.True(Named<RadioButton>(setup, "CompactWorld").IsChecked);
                    Assert.Equal(16384.25m, width.Value);
                    Assert.Equal(13u, Named<PlaybackSlider>(setup, "Speed").Ticks);
                }

                var reopened = OpenSetup(new SettingsWorkflowStorage { SettingsToOpen = restored }, windowWidth, windowHeight);
                try
                {
                    if (compact) Click(reopened, Named<RadioButton>(reopened, "CompactWorld"));
                    var reopenLoad = Named<Button>(reopened, "LoadSettingsButton");
                    ScrollUntil(reopened, Assert.IsType<ScrollViewer>(Named<Border>(reopened, "WorldSettingsPanel").Child), reopenLoad, -1);
                    Click(reopened, reopenLoad);
                    Assert.Equal(16384.25m, Named<SettingSlider>(reopened, "WorldWidth").Value);
                    Assert.Equal(13u, Named<PlaybackSlider>(reopened, "Speed").Ticks);
                }
                finally { reopened.Close(); }
            }
            finally { setup.Close(); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task CompactSetupKeyboardCanSelectSpeciesLoadEditSaveAndStart()
    {
        await DesktopTestApplication.Session.Dispatch(() =>
        {
            var original = new DesktopSettings { Backend = "Cpu", WorldWidth = 777.5f, WorldHeight = 999f,
                OrganismCapacity = 47, VegetablePopulationCap = 17, Seed = ulong.MaxValue, TicksPerUpdate = 13,
                Species = [new("Reference", "start\nstop", false, 0xff116677, 2, 1000, 0, false, 0)] };
            var storage = new SettingsWorkflowStorage { SettingsToOpen = ThroughSetFile(original) };
            var window = OpenSetup(storage, 720, 520);
            try
            {
                void TabTo(Control control) => FocusWithTabs(window, control);
                void Space() => Press(window, Key.Space, PhysicalKey.Space);
                void Enter() => Press(window, Key.Enter, PhysicalKey.Enter);
                var world = Named<RadioButton>(window, "CompactWorld");
                var culture = Named<RadioButton>(window, "CompactCulture");
                var cap = Named<SettingSlider>(window, "PopulationCap");
                var load = Named<Button>(window, "LoadSettingsButton");
                var save = Named<Button>(window, "SaveSettingsButton");
                var create = Named<Button>(window, "CreateWorldButton");
                TabTo(world);
                Space();
                Assert.True(world.IsChecked);
                Assert.False(Named<ScrollViewer>(window, "SpeciesRosterScroll").IsVisible);
                TabTo(load);
                Assert.True(IsHit(load, window));
                Space();
                Assert.Equal(47m, cap.Value);
                Assert.Equal(777.5m, Named<SettingSlider>(window, "WorldWidth").Value);
                TabTo(cap);
                Assert.True(IsHit(cap, window));
                Press(window, Key.F2, PhysicalKey.F2);
                var entry = Part<TextBox>(cap, "SettingEntry");
                Assert.Same(entry, window.FocusManager.GetFocusedElement());
                window.KeyTextInput("invalid");
                Enter();
                Assert.True(DataValidationErrors.GetHasErrors(entry));
                Assert.Equal(47m, cap.Value);
                Press(window, Key.Escape, PhysicalKey.Escape);
                Press(window, Key.Right, PhysicalKey.ArrowRight);
                Assert.Equal(48m, cap.Value);
                TabTo(culture);
                Space();
                Assert.True(culture.IsChecked);
                Assert.False(Named<Border>(window, "WorldSettingsPanel").IsVisible);
                Assert.Single(window.Species);
                var founders = Assert.Single(window.GetVisualDescendants().OfType<SettingSlider>(),
                    c => AutomationProperties.GetName(c) == "Initial count");
                TabTo(founders);
                Press(window, Key.Right, PhysicalKey.ArrowRight);
                Assert.Equal(3m, founders.Value);
                TabTo(world);
                Space();
                Assert.Equal(48m, cap.Value);
                Capture(window, "compact-keyboard-settings.png");
                TabTo(save);
                Assert.True(IsHit(save, window));
                Space();
                var saved = ThroughSetFile(Assert.IsType<DesktopSettings>(storage.SavedSettings));
                Assert.Equal((777.5f, 999f, 48, 17, ulong.MaxValue, 13u),
                    (saved.WorldWidth, saved.WorldHeight, saved.OrganismCapacity, saved.VegetablePopulationCap,
                     saved.Seed.GetValueOrDefault(), saved.TicksPerUpdate));
                Assert.Equal(3, Assert.Single(saved.Species!).InitialCount);
                WorldSetupOptions? launch = null;
                window.WorldCreated += options => launch = options;
                TabTo(create);
                Assert.True(IsHit(create, window));
                Space();
                Assert.NotNull(launch);
                Assert.Equal(48, launch.PopulationCapacity);
                Assert.Equal(3, Assert.Single(launch.Species).InitialCount);
            }
            finally { if (window.IsVisible) window.Close(); }
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData("42.75")]
    [InlineData("18446744073709551616")]
    public async Task CompactCreateRejectsInexactSeedAndUsesTheCorrectedPendingInput(string invalid)
    {
        await DesktopTestApplication.Session.Dispatch(() =>
        {
            var window = OpenSetup(new SettingsWorkflowStorage(), 720, 520);
            try
            {
                var world = Named<RadioButton>(window, "CompactWorld");
                FocusWithTabs(window, world);
                Press(window, Key.Space, PhysicalKey.Space);
                var seedControl = Named<Control>(window, "Seed");
                var seed = seedControl as TextBox ?? Part<TextBox>(seedControl, "PART_TextBox");
                for (var attempt = 0; attempt < 80 && !ReferenceEquals(seed, window.FocusManager.GetFocusedElement()); ++attempt)
                    Press(window, Key.Tab, PhysicalKey.Tab);
                Assert.Same(seed, window.FocusManager.GetFocusedElement());
                Assert.True(IsHit(seed, window));

                WorldSetupOptions? launch = null;
                window.WorldCreated += request => launch = request;
                void Edit(string text)
                {
                    Press(window, Key.A, PhysicalKey.A, RawInputModifiers.Control);
                    window.KeyTextInput(text);
                    Assert.Equal(text, seed.Text);
                }

                Edit(invalid);
                Press(window, Key.Enter, PhysicalKey.Enter, RawInputModifiers.Control);
                Assert.True(launch is null, $"An invalid seed was silently replaced by {launch?.Seed}.");
                Assert.Contains("whole-number seed", Named<TextBlock>(window, "SetupStatus").Text, StringComparison.Ordinal);
                Assert.Same(seed, window.FocusManager.GetFocusedElement());
                Capture(window, "seed-validation-720.png");
                Edit("18446744073709551615");
                Press(window, Key.Enter, PhysicalKey.Enter, RawInputModifiers.Control);
                Assert.Equal(ulong.MaxValue, Assert.IsType<WorldSetupOptions>(launch).Seed);
            }
            finally { if (window.IsVisible) window.Close(); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task CompactSettingsSaveKeepsSeedErrorsAndRoundTripsAllDigits()
    {
        await DesktopTestApplication.Session.Dispatch(() =>
        {
            var storage = new SettingsWorkflowStorage();
            var window = OpenSetup(storage, 720, 520);
            try
            {
                var world = Named<RadioButton>(window, "CompactWorld");
                FocusWithTabs(window, world);
                Press(window, Key.Space, PhysicalKey.Space);
                var seed = Named<TextBox>(window, "Seed");
                FocusWithTabs(window, seed);
                var save = Named<Button>(window, "SaveSettingsButton");
                void SaveSeed(string text)
                {
                    Press(window, Key.A, PhysicalKey.A, RawInputModifiers.Control);
                    window.KeyTextInput(text);
                    FocusWithTabs(window, save);
                    Press(window, Key.Space, PhysicalKey.Space);
                }

                SaveSeed("chance");
                Assert.Null(storage.SavedSettings);
                Assert.Same(seed, window.FocusManager.GetFocusedElement());
                Assert.Equal("chance", seed.Text);
                Assert.Contains("whole-number seed", Named<TextBlock>(window, "SetupStatus").Text, StringComparison.Ordinal);

                SaveSeed("9007199254740993");
                var exported = ThroughSetFile(Assert.IsType<DesktopSettings>(storage.SavedSettings));
                Assert.Equal(9_007_199_254_740_993UL, exported.Seed);
            }
            finally { if (window.IsVisible) window.Close(); }
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("18446744073709551615")]
    public async Task RosterOnlyApplyKeepsTheExactHiddenWorldSeed(string digits)
    {
        var inherited = ulong.Parse(digits, System.Globalization.CultureInfo.InvariantCulture);
        await DesktopTestApplication.Session.Dispatch(() =>
        {
            var original = new WorldSetupOptions { Seed = inherited, Species = [
                new("Reference", "start\nstop", false, 0xff116677, 12, 1000, 0, false, 0)] };
            var window = new SetupWindow(new AuditStorageService(), speciesEditor: original)
                { WindowState = WindowState.Normal, Width = 720, Height = 520 };
            try
            {
                window.Show();
                Assert.False(Named<Border>(window, "WorldSettingsPanel").IsVisible);
                var count = Assert.Single(window.GetVisualDescendants().OfType<SettingSlider>(),
                    c => AutomationProperties.GetName(c) == "Initial count");
                FocusWithTabs(window, count);
                Press(window, Key.Right, PhysicalKey.ArrowRight);
                Click(window, Named<Button>(window, "SpeciesApplyButton"));
                Assert.False(window.IsVisible);
                Assert.False(window.StartNewRequested);
                Assert.NotNull(window.EditedOptions);
                Assert.Equal(inherited, window.EditedOptions!.Seed);
                Assert.Equal(13, Assert.Single(window.EditedOptions.Species).InitialCount);
                Assert.Equal(12, Assert.Single(original.Species).InitialCount);
            }
            finally { if (window.IsVisible) window.Close(); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task HiddenInvalidWorldSeedReturnsToItsFieldThenTheCorrectedZeroLaunches()
    {
        await DesktopTestApplication.Session.Dispatch(() =>
        {
            var window = OpenSetup(new SettingsWorkflowStorage(), 720, 520);
            try
            {
                var world = Named<RadioButton>(window, "CompactWorld");
                var culture = Named<RadioButton>(window, "CompactCulture");
                FocusWithTabs(window, world);
                Press(window, Key.Space, PhysicalKey.Space);
                var seed = Named<TextBox>(window, "Seed");
                FocusWithTabs(window, seed);
                Press(window, Key.A, PhysicalKey.A, RawInputModifiers.Control);
                window.KeyTextInput("-7");
                // Real compact navigation: world draft becomes invisible.
                FocusWithTabs(window, culture);
                Press(window, Key.Space, PhysicalKey.Space);
                Assert.False(Named<Border>(window, "WorldSettingsPanel").IsVisible);
                WorldSetupOptions? request=null;
                window.WorldCreated += options=>request=options;
                Press(window, Key.Enter, PhysicalKey.Enter, RawInputModifiers.Control);
                Assert.True(window.IsVisible);
                Assert.Null(request);
                Assert.True(world.IsChecked);
                Assert.Same(seed,window.FocusManager.GetFocusedElement());
                Assert.Equal("-7",seed.Text);
                Press(window, Key.A, PhysicalKey.A, RawInputModifiers.Control);
                window.KeyTextInput("0");
                Press(window, Key.Enter, PhysicalKey.Enter, RawInputModifiers.Control);
                Assert.Equal(0UL, Assert.IsType<WorldSetupOptions>(request).Seed);
            }
            finally { if (window.IsVisible) window.Close(); }
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData("SpeciesApplyButton", false)]
    [InlineData("SpeciesStartNewButton", true)]
    [InlineData("SpeciesCancelButton", null)]
    public async Task LiveSpecimenEditorKeepsAllFooterActionsAt720(string action, bool? startNew)
    {
        await DesktopTestApplication.Session.Dispatch(() =>
        {
            var initial = new WorldSetupOptions { Species = [
                new("Reference", "start\nstop", false, 0xff116677, 12, 1000, 0, false, 0)] };
            var window = new SetupWindow(new AuditStorageService(), speciesEditor: initial)
                { WindowState = WindowState.Normal, Width = 720, Height = 520 };
            try
            {
                window.Show();
                Redraw(window);
                var apply = Named<Button>(window, "SpeciesApplyButton");
                Assert.True(IsHit(apply, window));
                var count = Assert.Single(window.GetVisualDescendants().OfType<SettingSlider>(),
                    c => AutomationProperties.GetName(c) == "Initial count");
                FocusWithTabs(window, count);
                Press(window, Key.Right, PhysicalKey.ArrowRight);
                Assert.Equal(13m, count.Value);
                Click(window, Named<Button>(window, action));
                Assert.False(window.IsVisible);
                if (startNew is null) Assert.Null(window.EditedOptions);
                else
                {
                    Assert.Equal(startNew.Value, window.StartNewRequested);
                    Assert.Equal(13, Assert.Single(window.EditedOptions!.Species).InitialCount);
                }
                Assert.Equal(12, Assert.Single(initial.Species).InitialCount);
            }
            finally { if (window.IsVisible) window.Close(); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task CompactSetupReachesImportedSpeciesAndSettingsDialogs()
    {
        await DesktopTestApplication.Session.Dispatch(() =>
        {
            var storage = new AuditStorageService { DnaFiles = [new DesktopTextFile("Compact specimen.txt", "start\nstop")] };
            var window = new SetupWindow(storage) { WindowState = WindowState.Normal, Width = 720, Height = 520 };
            try
            {
                window.Show();
                Redraw(window);
                var roster = Named<ScrollViewer>(window, "SpeciesRosterScroll");
                var add = Named<Button>(window, "AddDnaButton");
                ScrollUntil(window, roster, add, -1);
                Click(window, add);
                Assert.Contains(window.Species, row => row.Name == "Compact specimen.txt");
                var editor = Assert.Single(roster.GetVisualDescendants().OfType<Expander>(),
                    control => AutomationProperties.GetName(control) == "Edit Compact specimen.txt settings");
                ScrollUntil(window, roster, editor, -1);
                Click(window, editor);
                var rate = Assert.Single(roster.GetVisualDescendants().OfType<Button>(),
                    control => control.Content?.ToString() == "DB2 mutation rates…" &&
                        control.Tag is SetupSpeciesRow { Name: "Compact specimen.txt" });
                ScrollUntil(window, roster, rate, -1);
                Click(window, rate);
                CheckDialog<MutationRatesWindow>("OneIn", "compact-mutation.png");

                Click(window, Named<RadioButton>(window, "CompactWorld"));
                var scroller = Assert.IsType<ScrollViewer>(Named<Border>(window, "WorldSettingsPanel").Child);
                var advanced = Named<Button>(window, "AdvancedSettingsButton");
                ScrollUntil(window, scroller, advanced, -1);
                Click(window, advanced);
                CheckDialog<AdvancedSettingsWindow>("GlobalMutationRate", "compact-advanced.png");
                var global = Named<Button>(window, "GlobalSettingsButton");
                ScrollUntil(window, scroller, global, -1);
                Click(window, global);
                CheckDialog<GlobalSettingsWindow>("GraphUpdates", "compact-global.png");

                void CheckDialog<T>(string setting, string image) where T : Window
                {
                    var dialog = Assert.Single(window.OwnedWindows.OfType<T>());
                    Redraw(dialog);
                    Assert.Equal(new Size(720, 520), dialog.Bounds.Size);
                    Assert.True(IsHit(Named<Button>(dialog, "ApplyButton"), dialog));
                    var field = Named<SettingSlider>(dialog, setting);
                    if (dialog is GlobalSettingsWindow)
                        ScrollUntil(dialog, field.GetVisualAncestors().OfType<ScrollViewer>().First(), field, -1);
                    Assert.True(IsHit(field, dialog));
                    Capture(dialog, image);
                    Click(dialog, Named<Button>(dialog, "CancelButton"));
                    Assert.False(dialog.IsVisible);
                }
            }
            finally
            {
                foreach (var child in window.OwnedWindows.ToArray()) child.Close();
                window.Close();
            }
        }, CancellationToken.None);
    }

    private static SetupWindow OpenSetup(SettingsWorkflowStorage storage, int width, int height)
    {
        var window = new SetupWindow(storage) { WindowState = WindowState.Normal, Width = width, Height = height };
        window.Show();
        Redraw(window);
        return window;
    }

    private static DesktopSettings ThroughSetFile(DesktopSettings settings) =>
        Db2SettingsCodec.Decode(Db2SettingsCodec.Encode(settings));

    private static T Named<T>(Window window, string name) where T : Control => window.FindControl<T>(name)!;

    private static T Part<T>(Control owner, string name) where T : Control =>
        Assert.Single(owner.GetVisualDescendants().OfType<T>(), item => item.Name == name);

    private static void Press(Window window, Key key, PhysicalKey physical, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyPress(key, modifiers, physical, null);
        if (window.IsVisible) window.KeyRelease(key, modifiers, physical, null);
        Dispatcher.UIThread.RunJobs();
    }

    private static void FocusWithTabs(Window window, Control target)
    {
        for (var attempt = 0; attempt < 80 && !target.IsFocused; attempt++)
            Press(window, Key.Tab, PhysicalKey.Tab);
        Assert.Same(target, window.FocusManager.GetFocusedElement());
    }

    private static Point Center(Control control, Window window) =>
        control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;

    private static bool IsHit(Control control, Window window) =>
        window.InputHitTest(Center(control, window)) is Visual hit
        && (ReferenceEquals(hit, control) || control.IsVisualAncestorOf(hit));

    internal static void ScrollUntil(Window window, ScrollViewer scroll, Control target, int direction)
    {
        for (var attempt = 0; attempt < 24 && !IsHit(target, window); attempt++)
        {
            window.MouseWheel(Center(scroll, window), new(0, direction), RawInputModifiers.None);
            Redraw(window);
        }
        Assert.True(IsHit(target, window), $"{target.Name} not reachable at offset {scroll.Offset}; point {Center(target, window)}; hit {window.InputHitTest(Center(target, window))}");
    }

    internal static void Click(Window window, Control control)
    {
        Assert.True(IsHit(control, window), $"{control.Name} has no pointer target");
        var pos = Center(control, window);
        window.MouseDown(pos, MouseButton.Left, RawInputModifiers.None);
        window.MouseUp(pos, MouseButton.Left, RawInputModifiers.None);
        if (window.IsVisible) Redraw(window);
    }

    private static void Redraw(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
    }

    private static void Capture(Window window, string name)
    {
        Redraw(window);
        if (Environment.GetEnvironmentVariable("DARWINBOTS_GUI_AUDIT_DIR") is not { Length: > 0 } dir) return;
        using var frame = Assert.IsAssignableFrom<Bitmap>(window.CaptureRenderedFrame());
        frame.Save(Path.Combine(dir, name));
    }
}
