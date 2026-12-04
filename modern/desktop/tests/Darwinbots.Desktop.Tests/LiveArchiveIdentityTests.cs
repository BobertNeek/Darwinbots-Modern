using System.Globalization;
using System.Reflection;
using Avalonia.Automation;
using Avalonia.Platform.Storage;
using Darwinbots.Desktop.Services;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.VisualTree;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.ViewModels;
using Darwinbots.Desktop.Views;
using Xunit;

namespace Darwinbots.Desktop.Tests;

public sealed class LiveArchiveIdentityTests
{
    // File-menu reseeding offers a new *restart metadata* seed even before the
    // chooser returns. Neither that nor a failed load changes which world opened.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFailedF2KeepsTheVisiblyOpenedSeedAndF7AdvancesTheRetainedWorld(bool newSeedOnLoad)
    {
        const ulong archivedSeed = ulong.MaxValue;
        byte[] saved;
        using (var source = new NativeEngineClient(backend: "Cpu", capacity: 16, seed: archivedSeed))
        {
            source.ImportSpecies(new("Archive two", "start stop", false, 0xff557799, 2, 1900, 0, false, 0));
            source.Tick(5);
            saved = source.Save();
        }
        var profile = Directory.CreateTempSubdirectory("darwinbots-opened-identity-");
        try
        {
            await DesktopTestApplication.Session.Dispatch(async () =>
            {
                var storage = new AuditStorageService();
                var opts = new WorldSetupOptions
                {
                    Backend = "Cpu", Seed = 0, TicksPerUpdate = 1, PopulationCapacity = 16,
                    Species = [new("Initial one", "start stop", false, 0xff776644, 1, 1900, 0, false, 0)],
                    GlobalSettings = new() { Main = new() { MainDirectory = profile.FullName } },
                };
                var window = new MainWindow([], opts, NativeEngineClientFactory.Instance, storage, newSeedOnLoad: newSeedOnLoad)
                    { WindowState = WindowState.Normal, Width = 720, Height = 520 };
                var model = Assert.IsType<MainWindowViewModel>(window.DataContext);
                try
                {
                    window.Show();
                    await Until(() => model.Status.StartsWith("WORLD READY", StringComparison.Ordinal));
                    var session = Assert.IsType<SimulationSession>(
                        typeof(MainWindow).GetField("_session", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window));
                    var entrySeed = Assert.IsType<TextBlock>(window.FindControl<TextBlock>("OpenedWorldSeed"));
                    Assert.False(entrySeed.IsEffectivelyVisible);
                    RenderedSliderInput.ShowLabDetails(window);
                    CheckOpenedLabel(0);
                    Assert.Equal(1, session.LatestSnapshot.Population);

                    storage.OpenedSimulation = saved;
                    Press(Key.F2, PhysicalKey.F2);
                    await Until(() => model.Status == "LOADED");
                    CheckOpenedLabel(archivedSeed);
                    Assert.Equal(archivedSeed, (await session.ReadConfigurationAsync())!.Seed);
                    Assert.Equal(2, session.LatestSnapshot.Population);
                    var openedCycle = Assert.IsType<int>(session.LatestSnapshot.NativeCycle);

                    storage.OpenedSimulation = saved[..^12];
                    Press(Key.F2, PhysicalKey.F2);
                    await Until(() => model.Status.Contains("failed", StringComparison.OrdinalIgnoreCase));
                    Assert.Equal(openedCycle, session.LatestSnapshot.NativeCycle);
                    Assert.Equal(2, session.LatestSnapshot.Population);
                    CheckOpenedLabel(archivedSeed);
                    if (!newSeedOnLoad) Assert.Equal(archivedSeed, (await session.ReadConfigurationAsync())!.Seed);

                    Press(Key.F7, PhysicalKey.F7);
                    await Until(() => session.LatestSnapshot.NativeCycle == openedCycle + 1);
                    CheckOpenedLabel(archivedSeed);
                    Assert.Equal(2, session.LatestSnapshot.Population);
                }
                finally
                {
                    typeof(MainWindow).GetField("_skipLastExitCheckpoint", BindingFlags.Instance | BindingFlags.NonPublic)!
                        .SetValue(window, true);
                    window.Close();
                }

                void CheckOpenedLabel(ulong seed)
                {
                    var label = Assert.IsType<TextBlock>(window.FindControl<TextBlock>("OpenedWorldSeed"));
                    Assert.True(label.IsEffectivelyVisible);
                    Assert.Equal($"Seed {seed.ToString(CultureInfo.InvariantCulture)}", label.Text);
                    window.UpdateLayout();
                    var origin = label.TranslatePoint(default, window)!.Value;
                    Assert.InRange(origin.X, 0, 720 - label.Bounds.Width);
                    Assert.InRange(origin.Y, 0, 520 - label.Bounds.Height);
                }
                void Press(Key key, PhysicalKey physical)
                {
                    window.KeyPress(key, RawInputModifiers.None, physical, null);
                    window.KeyRelease(key, RawInputModifiers.None, physical, null);
                }
                async Task Until(Func<bool> ready)
                {
                    var end = DateTime.UtcNow.AddSeconds(10);
                    while (!ready())
                    {
                        Assert.True(DateTime.UtcNow < end, "Unexpected live state: " + model.Status);
                        await Task.Delay(8);
                    }
                }
            }, CancellationToken.None);
        }
        finally { profile.Delete(true); }
    }

    [Fact]
    public async Task NamedAndStreamArchivesNeverDisplayAStaleOrPrivatePath()
    {
        var profile = Directory.CreateTempSubdirectory("darwinbots-named-sim-");
        try
        {
            string Save(string name, int population)
            {
                var path = Path.Combine(profile.FullName, name);
                using var native = new NativeEngineClient(backend: "Cpu", capacity: 16, seed: (ulong)population);
                native.ImportSpecies(new("Name control", "start stop", false, 0xff447766, population, 1500, 0, false, 0));
                File.WriteAllBytes(path, native.Save());
                return path;
            }
            var amber = Save("Archive-provenance-matched-native-world-compact-and-expanded-clipped-with-AMBER-CONTROL.db3s", 1);
            var cobalt = Save("Archive-provenance-matched-native-world-compact-and-expanded-clipped-with-COBALT-CHALLENGER.db3s", 2);
            var unnamed = Save("Opaque-provider.db3s", 3);
            var bad = Path.Combine(profile.FullName, "neither-a-world-nor-a-title.db3s");
            File.WriteAllBytes(bad, File.ReadAllBytes(cobalt)[..15]);
            await DesktopTestApplication.Session.Dispatch(async () =>
            {
                var options = new WorldSetupOptions { LoadSavePath = amber, PopulationCapacity = 16,
                    GlobalSettings = new() { Main = new() { MainDirectory = profile.FullName, NewSeedOnLoad = false } } };
                var window = new MainWindow([], options, NativeEngineClientFactory.Instance, new AvaloniaDesktopStorageService(profile.FullName))
                    { Width=720, Height=520, WindowState=WindowState.Normal };
                var selected = cobalt;
                var picker = StorageProxy.Create<IStorageProvider>((m, _) => m.Name == nameof(IStorageProvider.OpenFilePickerAsync)
                    ? Task.FromResult<IReadOnlyList<IStorageFile>>([StorageProxy.Create<IStorageFile>((f, _) => f.Name switch {
                        nameof(IStorageFile.OpenReadAsync) => Task.FromResult<Stream>(File.OpenRead(selected)),
                        "get_Name" => Path.GetFileName(selected),
                        "get_Path" => selected == unnamed ? new Uri("content://test-provider/opaque") : new Uri(selected),
                        _ => throw new NotSupportedException(f.Name) })])
                    : throw new NotSupportedException(m.Name));
                const BindingFlags flags = BindingFlags.Instance|BindingFlags.NonPublic;
                typeof(TopLevel).GetField("_storageProvider",flags)!.SetValue(window,picker);
                var model = Assert.IsType<MainWindowViewModel>(window.DataContext);
                var label = Assert.IsType<TextBlock>(window.FindControl<TextBlock>("OpenedWorldArchive"));
                async Task Observe(Action action, int count, bool rejected=false)
                {
                    action();
                    var deadline = DateTime.UtcNow.AddSeconds(10);
                    // The previous successful command can also have said LOADED.
                    // The native population is published earlier than graph/selection
                    // rehydration; don't mistake that intermediate frame for command completion.
                    var loadInFlight = typeof(MainWindow).GetField("_loadingSimulation", flags)!;
                    while ((bool)loadInFlight.GetValue(window)! || model.Population != count || !(rejected ? model.Status.Contains("failed", StringComparison.OrdinalIgnoreCase) : model.Status=="LOADED"))
                    {
                        Assert.True(DateTime.UtcNow < deadline, $"Timed out: {model.Status} ({model.Population} organisms).");
                        await Task.Delay(10);
                    }
                }
                void Open()
                {
                    window.KeyPress(Key.F2,RawInputModifiers.None,PhysicalKey.F2,null);
                    window.KeyRelease(Key.F2,RawInputModifiers.None,PhysicalKey.F2,null);
                }
                void Named(string value)
                {
                    var file=Path.GetFileName(value);
                    Assert.Contains(file,window.Title);
                    Assert.Contains(file,label.Text);
                    Assert.Contains(file,AutomationProperties.GetName(label));
                    Assert.DoesNotContain(profile.FullName,window.Title);
                    Assert.DoesNotContain(profile.FullName,label.Text);
                }
                void VisibleFrame(string value,bool failure=false)
                {
                    window.UpdateLayout();
                    Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                    Named(value);
                    var status=Assert.IsType<TextBlock>(window.FindControl<TextBlock>("WorldStatusMessage"));
                    Assert.True(status.IsEffectivelyVisible && label.IsEffectivelyVisible);
                    Assert.InRange(label.Bounds.Width,100,window.Width);
                    Assert.InRange(label.TranslatePoint(new Point(0,0),window)!.Value.Y,0,window.Height-label.Bounds.Height);
                    Assert.Equal(Avalonia.Media.TextTrimming.LeadingCharacterEllipsis,label.TextTrimming);
                    Assert.Equal("Polite",AutomationProperties.GetLiveSetting(status).ToString());
                    if(failure)
                    {
                        Assert.Contains("failed",status.Text!,StringComparison.OrdinalIgnoreCase);
                        Assert.Equal(status.Text,AutomationProperties.GetHelpText(status));
                    }
                }
                async Task ToggleLab(bool dwell=false)
                {
                    var toggle=Assert.IsType<Avalonia.Controls.Primitives.ToggleButton>(window.FindControl<Avalonia.Controls.Primitives.ToggleButton>("LabDetailsToggle"));
                    window.UpdateLayout();
                    Assert.True(toggle.IsEffectivelyVisible);
                    // Hit-test a frame actually presented after the file result/layout switch.
                    // This does not scroll to, focus, reposition or programmatically click the button.
                    Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                    using var observedFrame=window.CaptureRenderedFrame();
                    Assert.NotNull(observedFrame);
                    var pt=toggle.TranslatePoint(new Point(toggle.Bounds.Width/2,toggle.Bounds.Height/2),window)!.Value;
                    if(dwell)
                    {
                        window.MouseMove(new Point(pt.X-120,pt.Y-100), RawInputModifiers.None);
                        window.MouseMove(pt, RawInputModifiers.None);
                        var timer=System.Diagnostics.Stopwatch.StartNew();
                        while(!ToolTip.GetIsOpen(toggle) && timer.Elapsed < TimeSpan.FromSeconds(4))
                            await Task.Delay(20);
                        Assert.True(ToolTip.GetIsOpen(toggle), "The ordinary hover help must be visible before checking first-click access.");
                        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                    }
                    var hit=Assert.IsAssignableFrom<Visual>(window.InputHitTest(pt));
                    Assert.True(hit==toggle || toggle.IsVisualAncestorOf(hit), $"Lab toggle inaccessible; pt={pt}, client={window.ClientSize}, toggle={toggle.Bounds}, hit={string.Join(" / ",hit.GetSelfAndVisualAncestors().OfType<Control>().Select(c=>c.GetType().Name+":"+c.Name).Take(8))}, status={model.Status}, active={toggle.IsChecked}");
                    var oldChecked=toggle.IsChecked;
                    window.MouseDown(pt,MouseButton.Left,RawInputModifiers.None);
                    window.MouseUp(pt,MouseButton.Left,RawInputModifiers.None);
                    Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                    Assert.NotEqual(oldChecked,toggle.IsChecked);
                }
                try
                {
                    await Observe(window.Show,1);VisibleFrame(amber);
                    await ToggleLab(); VisibleFrame(amber); await ToggleLab(); VisibleFrame(amber);
                    window.Width=1280;VisibleFrame(amber);window.Width=720;VisibleFrame(amber);
                    await Observe(Open,2);VisibleFrame(cobalt);
                    selected=bad;await Observe(Open,2,true);VisibleFrame(cobalt,true);await ToggleLab(dwell:true);VisibleFrame(cobalt,true);await ToggleLab();VisibleFrame(cobalt,true);
                    selected=unnamed;await Observe(Open,3);
                    Assert.Equal("File name unavailable",label.Text);Assert.Equal("Darwinbots Modern",window.Title);
                    selected=bad;await Observe(Open,3,true);
                    Assert.Equal("File name unavailable",label.Text);Assert.Equal("Darwinbots Modern",window.Title);
                }
                finally
                {
                    typeof(MainWindow).GetField("_skipLastExitCheckpoint",flags)!.SetValue(window,true);
                    window.Close();
                }
            }, CancellationToken.None);
        }
        finally { profile.Delete(true); }
    }
}
