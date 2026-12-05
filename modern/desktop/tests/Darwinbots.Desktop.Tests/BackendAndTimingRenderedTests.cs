using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Darwinbots.Desktop.Controls;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.ViewModels;
using Darwinbots.Desktop.Views;
using Xunit;

namespace Darwinbots.Desktop.Tests;

public sealed class BackendAndTimingRenderedTests
{
    [Fact]
    public async Task SteppingInThePondReportsTickTransferAndActualDrawDurations()
    {
        await DesktopTestApplication.Session.Dispatch(async () =>
        {
            var options = new WorldSetupOptions
            {
                Backend = "Cpu", Seed = 49, PreferPondView = true,
                Species = [new("Cell", "start stop end", false, 0xffa6d398, 4, 4_000, 0, false, 0)],
            };
            var window = new MainWindow([], options, NativeEngineClientFactory.Instance, new AuditStorageService())
                { WindowState = WindowState.Normal, Width = 720, Height = 520 };
            try
            {
                window.Show();
                var model = Assert.IsType<MainWindowViewModel>(window.DataContext);
                await WaitFor(() => model.Status.StartsWith("WORLD READY", StringComparison.Ordinal), () => model.Status);
                RenderedSliderInput.ShowLabDetails(window);
                var readout = Set<TextBlock>(window, "FrameProfileReadout");
                Assert.True(readout.IsEffectivelyVisible);
                Capture(window, "frame-profile-startup-720.png");
                await WaitFor(() => readout.Text?.StartsWith("Sim tick —", StringComparison.Ordinal) == true,
                    () => readout.Text ?? "No frame profile");

                var before = model.Tick;
                RenderedSliderInput.Click(window, Set<Button>(window, "StepButton"));
                await WaitFor(() => model.Tick > before, () => model.Status);
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                await WaitFor(() => readout.Text is { } text && !text.Contains('—'), () => readout.Text ?? "No frame profile");
                Assert.Matches(@"^Sim tick \d+[.,]\d{2} ms · FFI transfer \d+[.,]\d{2} ms · Avalonia draw \d+[.,]\d{2} ms$", readout.Text!);
                Capture(window, "frame-profile-stepped-720.png");
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task LaunchFromSetupMakesTickRateAndGpuOptInLegible()
    {
        await DesktopTestApplication.Session.Dispatch(async () =>
        {
            var setup = new SetupWindow(new AuditStorageService())
                { WindowState = WindowState.Normal, Width = 720, Height = 520 };
            WorldSetupOptions? request = null;
            setup.WorldCreated += options => request = options;
            try
            {
                setup.Show();
                RenderedSliderInput.Click(setup, Set<RadioButton>(setup, "CompactWorld"));
                var choice = Set<ComboBox>(setup, "Backend");
                Assert.Equal(0, choice.SelectedIndex);
                Assert.Equal("Auto", Assert.IsType<ComboBoxItem>(choice.SelectedItem).Content);
                Assert.Contains("opt-in", AutomationProperties.GetHelpText(choice), StringComparison.Ordinal);
                Assert.Contains("fall back", AutomationProperties.GetHelpText(choice), StringComparison.Ordinal);
                Capture(setup, "compute-setup-720.png");
                RenderedSliderInput.Click(setup, Set<Button>(setup, "CreateWorldButton"));
            }
            finally { setup.Close(); }

            var initial = Assert.IsType<WorldSetupOptions>(request);
            Assert.Equal("Auto", initial.Backend);
            var window = new MainWindow([], initial, NativeEngineClientFactory.Instance, new AuditStorageService())
                { WindowState = WindowState.Normal, Width = 720, Height = 520 };
            try
            {
                window.Show();
                var model = Assert.IsType<MainWindowViewModel>(window.DataContext);
                var badge = Set<TextBlock>(window, "ActiveComputeBackend");
                var tickRate = Set<TextBlock>(window, "SimulationTickRate");
                var snapshotRate = Set<TextBlock>(window, "SnapshotUpdateRate");
                await WaitFor(() => model.Status.Contains("WORLD READY", StringComparison.Ordinal), () => model.Status);
                RenderedSliderInput.ShowLabDetails(window);
                Assert.Equal("Cpu", model.Backend, ignoreCase: true);
                Assert.Contains("CPU", badge.Text, StringComparison.Ordinal);
                Assert.Contains("not display FPS", ToolTip.GetTip(tickRate)?.ToString(), StringComparison.Ordinal);
                Assert.Contains("not rendered frames", ToolTip.GetTip(snapshotRate)?.ToString(), StringComparison.Ordinal);
                Assert.Contains("Measured simulation ticks per second", AutomationProperties.GetName(tickRate), StringComparison.Ordinal);
                var pacing = Set<PlaybackSlider>(window, "RuntimeSpeed");
                Assert.Contains("ticks per simulation update", ToolTip.GetTip(pacing)?.ToString(), StringComparison.Ordinal);
                // Pick the real 1-tick preset before running. The default MAX
                // batch can take longer than this smoke's deadline in debug.
                Assert.True(pacing.Focus());
                for (var i = 0; i < 3; i++) RenderedSliderInput.Press(window, Key.Left, PhysicalKey.ArrowLeft);
                Assert.Equal(1u, pacing.Ticks);
                RenderedSliderInput.Click(window, Set<Button>(window, "RunButton"));
                await WaitFor(() => model.TicksPerSecond > 0 && model.SnapshotsPerSecond > 0,
                    () => $"{model.Status}: tick {model.Tick}, {model.TicksPerSecond} ticks/s, {model.SnapshotsPerSecond} snap/s");
                Assert.Contains("ticks/s", tickRate.Text, StringComparison.Ordinal);
                Assert.Contains("snap/s", snapshotRate.Text, StringComparison.Ordinal);
                var lastJump = Set<Button>(window, "JumpSpecimens");
                var jumpEnd = lastJump.TranslatePoint(new Point(lastJump.Bounds.Width, 0), window)!.Value.X;
                var instrumentStart = badge.TranslatePoint(default, window)!.Value.X;
                Assert.True(jumpEnd <= instrumentStart, "The timing instrument overlaps the compact tools.");
                Capture(window, "compute-live-rate-720.png");
                RenderedSliderInput.Click(window, Set<Button>(window, "PauseButton"));

                Assert.True(pacing.Focus());
                RenderedSliderInput.Press(window, Key.Home, PhysicalKey.Home);
                RenderedSliderInput.Press(window, Key.Right, PhysicalKey.ArrowRight);
                Assert.Contains("5 TICKS/UPDATE", model.Status, StringComparison.Ordinal);

                var backend = Set<Button>(window, "BackendButton");
                Assert.Contains("try GPU", AutomationProperties.GetHelpText(backend), StringComparison.Ordinal);
                // Observe the actual instant when completion is announced. A
                // later repaint may not erase an initially contradictory receipt.
                (string Status, string Backend, string Badge)? atCompletion = null;
                model.PropertyChanged += (_, args) =>
                {
                    if (args.PropertyName == nameof(model.Status) && atCompletion is null
                        && (model.Status.StartsWith("COMPUTE BACKEND", StringComparison.Ordinal)
                            || model.Status.StartsWith("GPU NOT ACTIVE", StringComparison.Ordinal)))
                        atCompletion = (model.Status, model.Backend, model.BackendBadge);
                };
                RenderedSliderInput.Click(window, backend);
                await WaitFor(() => atCompletion.HasValue, () => model.Status);
                var observed = atCompletion!.Value;
                Assert.NotEqual("CPU (Auto)", observed.Badge);
                if (observed.Status.StartsWith("COMPUTE BACKEND", StringComparison.Ordinal))
                {
                    Assert.Equal("Gpu", observed.Backend, ignoreCase: true);
                    Assert.Equal($"COMPUTE BACKEND · {observed.Badge}", observed.Status);
                }
                else
                {
                    Assert.Equal("Cpu", observed.Backend, ignoreCase: true);
                    Assert.Equal("CPU fallback", observed.Badge);
                }
                if (model.Backend.Equals("Gpu", StringComparison.OrdinalIgnoreCase))
                {
                    Assert.Contains(badge.Text, new[] { "Software GPU", "Hardware GPU", "Virtual GPU", "GPU (unverified)" });
                    Assert.Contains("Active:", AutomationProperties.GetName(badge), StringComparison.Ordinal);
                    if (badge.Text == "Software GPU")
                        Assert.Contains("software adapter on CPU", AutomationProperties.GetName(badge), StringComparison.Ordinal);
                }
                else
                {
                    Assert.Equal("CPU fallback", badge.Text);
                    Assert.Contains("GPU NOT ACTIVE", model.Status, StringComparison.Ordinal);
                    Assert.Contains("GPU path was unavailable", AutomationProperties.GetName(badge), StringComparison.Ordinal);
                }
                Capture(window, "compute-opt-in-720.png");
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    [Fact]
    public void LegacyCapabilitiesSeparateAutoFallbackSelectedCpuAndUnverifiedGpu()
    {
        var model = new MainWindowViewModel();
        void Show(string backend, EngineCapabilities? cap) =>
            model.Update(EngineSnapshot.Empty with { Backend = backend, ComputeCapabilities = cap });
        Show("Cpu", new(1, "Cpu", true, "Old Auto policy reason"));
        Assert.Equal("CPU (Auto)", model.BackendBadge);
        Assert.DoesNotContain("benchmark", model.BackendHelp, StringComparison.OrdinalIgnoreCase);
        Show("Cpu", new(1, "Cpu", false, "a driver could not open"));
        Assert.Equal("CPU fallback", model.BackendBadge);
        Assert.Contains("a driver could not open", model.BackendHelp, StringComparison.Ordinal);
        Show("Cpu", new(1, "Cpu", false, null));
        Assert.Equal("CPU", model.BackendBadge);
        Show("Gpu", new(1, "Gpu", true, null));
        Assert.Equal("GPU (unverified)", model.BackendBadge);
        Show("Gpu", null);
        Assert.Contains("hardware acceleration is unverified", model.BackendHelp, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Cpu", "Software GPU")]
    [InlineData("DiscreteGpu", "Hardware GPU")]
    [InlineData("IntegratedGpu", "Hardware GPU")]
    [InlineData("VirtualGpu", "Virtual GPU")]
    [InlineData("Other", "GPU (unverified)")]
    public void BackendBadgeUsesAdapterTypeNotTheGpuPathName(string type, string expected)
    {
        var payload = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new
        {
            version = 1, active = "Gpu", gpu_available = true, fallback_reason = (string?)null,
            adapter = new { name = "Example adapter", api = "Vulkan", device_type = type },
        });
        var report = EngineCapabilities.FromJson(payload);
        var model = new MainWindowViewModel();
        model.Update(EngineSnapshot.Empty with { Backend = "Gpu", ComputeCapabilities = report });
        Assert.Equal(expected, model.BackendBadge);
        Assert.Contains("Example adapter (Vulkan)", model.BackendHelp, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{"version":1,"active":"Gpu","gpu_available":true,"fallback_reason":null}""")]
    [InlineData("""{"version":1,"active":"Gpu","gpu_available":true,"fallback_reason":null,"adapter":null}""")]
    [InlineData("""{"version":1,"active":"Gpu","gpu_available":true,"fallback_reason":null,"adapter":{"name":"Incomplete","device_type":42}}""")]
    public void MissingOrIncompleteOptionalAdapterDoesNotClaimAcceleration(string payload)
    {
        var report = EngineCapabilities.FromJson(System.Text.Encoding.UTF8.GetBytes(payload));
        Assert.Equal(1, report.Version);
        Assert.Null(report.Adapter);
        var model = new MainWindowViewModel();
        model.Update(EngineSnapshot.Empty with { Backend = "Gpu", ComputeCapabilities = report });
        Assert.Equal("GPU (unverified)", model.BackendBadge);
    }

    private static T Set<T>(Window window, string name) where T : Control => Assert.IsType<T>(window.FindControl<T>(name));

    private static async Task WaitFor(Func<bool> check, Func<string> status)
    {
        for (var i = 0; i < 400 && !check(); i++) await Task.Delay(15);
        Assert.True(check(), status());
    }

    private static void Capture(Window window, string file)
    {
        window.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        using var frame = Assert.IsAssignableFrom<Bitmap>(window.CaptureRenderedFrame());
        Assert.Equal(new PixelSize(720, 520), frame.PixelSize);
        if (Environment.GetEnvironmentVariable("DARWINBOTS_GUI_AUDIT_DIR") is { Length: > 0 } dir)
        {
            Directory.CreateDirectory(dir);
            frame.Save(Path.Combine(dir, file));
        }
    }
}
