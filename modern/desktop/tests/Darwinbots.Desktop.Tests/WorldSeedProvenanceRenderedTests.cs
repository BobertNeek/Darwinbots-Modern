using System.Globalization;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.Services;
using Darwinbots.Desktop.ViewModels;
using Darwinbots.Desktop.Views;
using Xunit;

namespace Darwinbots.Desktop.Tests;

public sealed class WorldSeedProvenanceRenderedTests
{
    [Fact]
    public async Task ALongNamedModernArchiveReopensWithItsExactSeedAndActualBackendVisibleAt720()
    {
        var profile = Directory.CreateTempSubdirectory("darwinbots-experiment-seed-");
        try
        {
            const ulong seed = 9_007_199_254_740_993UL;
            var exact = seed.ToString(CultureInfo.InvariantCulture);
            var path = Path.Combine(profile.FullName,
                "Darwinbots edited algae and starter colony comparison at tick zero with a long experiment label and control group.db3s");
            await DesktopTestApplication.Session.Dispatch(async () =>
            {
                var setup = new WorldSetupOptions
                {
                    Backend = "Cpu", Seed = seed, PopulationCapacity = 16, TicksPerUpdate = 1,
                    Species = [new("Provenance colony", "start stop", false, 0xff239ac0, 1, 1000, 0, false, 0)],
                    GlobalSettings = new() { Main = new() { MainDirectory = profile.FullName } },
                };
                MainWindow Open(WorldSetupOptions options, IDesktopStorageService storage) =>
                    new([], options, NativeEngineClientFactory.Instance, storage)
                    { WindowState = WindowState.Normal, Width = 720, Height = 520 };

                var original = Open(setup, new AvaloniaDesktopStorageService(profile.FullName));
                var picker = StorageProxy.Create<IStorageProvider>((method, _) => method.Name switch
                {
                    nameof(IStorageProvider.SaveFilePickerAsync) => Task.FromResult<IStorageFile?>(StorageProxy.Create<IStorageFile>((member, _) => member.Name switch
                    {
                        "get_Name" => Path.GetFileName(path),
                        "get_Path" => new Uri(path),
                        _ => throw new NotSupportedException(member.Name),
                    })),
                    _ => throw new NotSupportedException(method.Name),
                });
                typeof(TopLevel).GetField("_storageProvider", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(original, picker);
                bool startedWithVisibleSeed;
                try
                {
                    await OnStatus(original, status => status.StartsWith("WORLD READY", StringComparison.Ordinal), original.Show);
                    RenderedSliderInput.ShowLabDetails(original);
                    Capture(original, "experiment-created-720.png");
                    startedWithVisibleSeed = ShowsSeed(original, exact);
                    var save = Assert.IsType<Button>(original.FindControl<Button>("SaveButton"));
                    await OnStatus(original, status => status == "SAVED", () => RenderedSliderInput.Click(original, save));
                    Assert.True(File.Exists(path));
                }
                finally
                {
                    // The named archive is under test, not the separately
                    // generated last-session resume files produced on close.
                    typeof(MainWindow).GetField("_skipLastExitCheckpoint", BindingFlags.Instance | BindingFlags.NonPublic)!
                        .SetValue(original, true);
                    original.Close();
                }

                using (var independent = new NativeEngineClient(backend: "Cpu", capacity: 16, seed: 2))
                {
                    var bytes = await File.ReadAllBytesAsync(path);
                    Assert.True(bytes.AsSpan().StartsWith("DB3S"u8));
                    independent.Load(bytes);
                    Assert.Equal(seed, independent.ReadConfiguration().Seed);
                }

                var reopened = Open(new WorldSetupOptions { LoadSavePath = path, Seed = 42, PopulationCapacity = 16 },
                    new AuditStorageService());
                try
                {
                    await OnStatus(reopened, status => status == "LOADED", reopened.Show);
                    RenderedSliderInput.ShowLabDetails(reopened);
                    var backend = Assert.IsType<TextBlock>(reopened.FindControl<TextBlock>("ActiveComputeBackend"));
                    Assert.True(backend.IsEffectivelyVisible);
                    Assert.Equal("CPU", backend.Text);
                    Capture(reopened, "experiment-reopened-720.png");
                    Assert.True(ShowsSeed(reopened, exact),
                        $"The save retains exact seed {exact}, but the reopened 720px world never displays it. Created view also displays it: {startedWithVisibleSeed}.");
                    Assert.True(startedWithVisibleSeed, "The newly created world did not display its exact seed.");
                }
                finally { reopened.Close(); }
            }, CancellationToken.None);
        }
        finally { profile.Delete(recursive: true); }
    }

    private static bool ShowsSeed(Window window, string exact) =>
        window.GetVisualDescendants().OfType<TextBlock>().Any(text => text.IsEffectivelyVisible
            && text.Text is { } visible && visible.Contains("seed", StringComparison.OrdinalIgnoreCase)
            && visible.Contains(exact, StringComparison.Ordinal));

    private static async Task OnStatus(MainWindow window, Func<string, bool> matches, Action action)
    {
        var model = Assert.IsType<MainWindowViewModel>(window.DataContext);
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Check(object? sender, System.ComponentModel.PropertyChangedEventArgs change)
        {
            if (change.PropertyName == nameof(MainWindowViewModel.Status) && matches(model.Status)) ready.TrySetResult();
        }
        model.PropertyChanged += Check;
        try
        {
            action();
            if (!matches(model.Status))
            {
                try { await ready.Task.WaitAsync(TimeSpan.FromSeconds(10)); }
                catch (TimeoutException) { Assert.Fail($"Unexpected experiment status: {model.Status}"); }
            }
        }
        finally { model.PropertyChanged -= Check; }
    }

    private static void Capture(Window window, string name)
    {
        window.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        if (Environment.GetEnvironmentVariable("DARWINBOTS_GUI_AUDIT_DIR") is not { Length: > 0 } folder) return;
        using var frame = Assert.IsAssignableFrom<Bitmap>(window.CaptureRenderedFrame());
        Assert.Equal(new PixelSize(720, 520), frame.PixelSize);
        frame.Save(Path.Combine(folder, name));
    }
}
