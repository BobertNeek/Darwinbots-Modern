using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Avalonia;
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

public sealed class ResidentLabRenderedTests
{
    [Fact]
    public Task RealColonyBatchesAndPaintsPacketsWhilePausedCameraIsReadOnly()
        => DesktopTestApplication.Session.Dispatch(async () =>
        {
            var window = new ResidentLabWindow();
            window.Show();
            try
            {
                T Find<T>(string name) where T : Control => window.GetVisualDescendants().OfType<T>()
                    .Single(control => control.Name == name);
                var status = Find<TextBlock>("ResidentStatus");
                var diagnostics = Assert.IsType<TextBlock>(window.GetVisualDescendants().OfType<Expander>()
                    .Single(item => Equals(item.Header, "Lab details")).Content);
                var start = Find<Button>("NewResidentColony");
                var play = Find<Button>("PlayResidentColony");
                var canvas = Find<Control>("ResidentWorldCanvas");
                Click(window, Center(start, window));
                await Until(() => play.IsEnabled || status.Text?.StartsWith("Could not") == true, () => status.Text);
                Assert.StartsWith("Colony ready.", status.Text);
                Assert.Contains("Committed tick 0", diagnostics.Text);
                Click(window, Center(play, window));
                await Until(() => Regex.IsMatch(diagnostics.Text ?? "", @"\b[1-9]\d* live packets\b")
                    || status.Text?.StartsWith("The Lab stopped") == true, () => $"{status.Text}\n{diagnostics.Text}");
                Assert.Equal("Pause", play.Content);
                Click(window, Center(play, window));
                await Until(() => play.IsEnabled && Equals(play.Content, "Play"), () => status.Text);
                var paused = diagnostics.Text!;
                var tick = uint.Parse(Regex.Match(paused, @"Committed tick (\d+)").Groups[1].Value);
                Assert.True(tick >= 16 && tick % 16 == 0, paused);
                Assert.Contains("state readbacks", paused);

                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                using var rendered = Assert.IsAssignableFrom<Bitmap>(window.CaptureRenderedFrame());
                if (Environment.GetEnvironmentVariable("DB2_RESIDENT_TEST_IMAGE") is { Length: > 0 } image)
                    rendered.Save(image);
                var origin = canvas.TranslatePoint(default, window)!.Value;
                var area = new PixelRect((int)Math.Ceiling(origin.X), (int)Math.Ceiling(origin.Y),
                    (int)canvas.Bounds.Width - 2, (int)canvas.Bounds.Height - 2);
                Assert.NotNull(FindColor(rendered, area, 0xff, 0xc6, 0x6d)
                    ?? FindColor(rendered, area, 0x88, 0xf2, 0xd0));
                var cell = FindColor(rendered, area, 0x7a, 0xc2, 0x7a)
                    ?? FindColor(rendered, area, 0x66, 0xca, 0xdc);
                Assert.True(cell.HasValue, "No actual living cell was drawn.");
                Click(window, cell!.Value);
                Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(),
                    text => text.Text?.Contains("·  Energy ") == true);

                var center = Center(canvas, window);
                window.MouseWheel(center, new Vector(0, 1), RawInputModifiers.None);
                window.MouseDown(center, MouseButton.Right, RawInputModifiers.None);
                var dragged = center + new Vector(35, 19);
                window.MouseMove(dragged, RawInputModifiers.RightMouseButton);
                window.MouseUp(dragged, MouseButton.Right, RawInputModifiers.None);
                Click(window, Center(Find<Button>("FitResidentView"), window));
                await Task.Delay(450);
                Assert.Equal(paused, diagnostics.Text);
            }
            finally { window.Close(); }
        }, CancellationToken.None);

    [Fact]
    public Task GpuTurboPondRunsBatchesAndDisplaysMutableDnaTelemetry()
        => DesktopTestApplication.Session.Dispatch(async () =>
        {
            var window = new ResidentLabWindow(ResidentLabProfile.TurboPond);
            window.Show();
            try
            {
                T Find<T>(string name) where T : Control => window.GetVisualDescendants().OfType<T>()
                    .Single(control => control.Name == name);
                var status = Find<TextBlock>("ResidentStatus");
                var diagnostics = Assert.IsType<TextBlock>(window.GetVisualDescendants().OfType<Expander>()
                    .Single(item => Equals(item.Header, "Lab details")).Content);
                var start = Find<Button>("NewResidentColony");
                var play = Find<Button>("PlayResidentColony");
                Click(window, Center(start, window));
                await Until(() => play.IsEnabled || status.Text?.StartsWith("Could not") == true, () => status.Text);
                Assert.StartsWith("Colony ready.", status.Text);
                Assert.Contains("GPU Mutable DNA", diagnostics.Text);
                Assert.Contains("Capacity 1024", diagnostics.Text);
                Click(window, Center(play, window));
                await Until(() => Regex.IsMatch(diagnostics.Text ?? "", @"Committed tick ([6-9]\d|\d{3,})")
                    || status.Text?.StartsWith("The Lab stopped") == true, () => $"{status.Text}\n{diagnostics.Text}");
                Assert.Contains("ticks/s", status.Text);
                Assert.Contains("GPU mutations", status.Text);
                Click(window, Center(play, window));
                await Until(() => play.IsEnabled && Equals(play.Content, "Play"), () => status.Text);
            }
            finally { window.Close(); }
        }, CancellationToken.None);

    [Fact]
    public Task LiveGameSwitchesBackAndForthBetweenCpuAndGpuTurboMode()
        => DesktopTestApplication.Session.Dispatch(async () =>
        {
            var options = new WorldSetupOptions
            {
                Backend = "Cpu",
                Seed = 77,
                PreferPondView = true,
                Species =
                [
                    new("Alga", "cond\n*.nrg 5500 >\nstart\n50 .repro store\nstop\nend", true, 0xff4c963b, 30, 5_000, 10, true, 1f),
                    new("Animal", "cond\n*.eye5 20 >\nstart\n15 .up store\n-1 .shoot store\nstop\ncond\n*.eye5 0 =\nstart\n50 .aimdx store\nstop\nend", false, 0xff239ac0, 12, 5_000, 4, true, 1f),
                ],
            };
            var window = new MainWindow([], options, NativeEngineClientFactory.Instance, new AuditStorageService())
            {
                WindowState = WindowState.Normal,
                Width = 960,
                Height = 640,
            };
            try
            {
                window.Show();
                var model = Assert.IsType<Darwinbots.Desktop.ViewModels.MainWindowViewModel>(window.DataContext);
                await Until(() => model.Status.StartsWith("WORLD READY", StringComparison.Ordinal), () => model.Status);

                // Reveal the classic lab toolbar and verify both classic & Bio-Lab HUD buttons stay in sync.
                RenderedSliderInput.ShowLabDetails(window);
                var stepBtn = window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "StepButton");
                var gpuBtn = window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "GpuTurboPondButton");
                Assert.Equal("GPU TURBO", gpuBtn.Content);
                RenderedSliderInput.Click(window, stepBtn);
                await Until(() => model.Tick >= 1, () => $"tick={model.Tick} status={model.Status}");

                // Click the actual GPU TURBO button on MainWindow -> switches live game onto RTX GPU!
                RenderedSliderInput.Click(window, gpuBtn);
                await Until(() => Equals(gpuBtn.Content, "GPU TURBO ON") || model.Status.StartsWith("GPU TURBO FAILED"),
                    () => $"btn={gpuBtn.Content} status={model.Status}");
                Assert.Equal("GPU TURBO ON", gpuBtn.Content);
                Assert.StartsWith("GPU TURBO ON", model.Status);

                // Step while running live in GPU Turbo Mode!
                var tickOnGpuStart = model.Tick;
                RenderedSliderInput.Click(window, stepBtn);
                await Until(() => model.Tick > tickOnGpuStart, () => $"tick={model.Tick} status={model.Status}");
                Assert.True(model.Population > 0);

                // Click the GPU TURBO ON button again -> smoothly syncs the live pond back to Classic CPU!
                var tickBeforeCpu = model.Tick;
                RenderedSliderInput.Click(window, gpuBtn);
                await Until(() => Equals(gpuBtn.Content, "GPU TURBO"), () => $"btn={gpuBtn.Content} status={model.Status}");
                Assert.Equal("GPU TURBO", gpuBtn.Content);
                Assert.Equal("GPU TURBO OFF · CLASSIC CPU", model.Status);

                // Continue stepping cleanly on Classic CPU!
                RenderedSliderInput.Click(window, stepBtn);
                await Until(() => model.Tick > tickBeforeCpu, () => $"tick={model.Tick} status={model.Status}");
                Assert.True(model.Population > 0);
            }
            finally { window.Close(); }
        }, CancellationToken.None);

    private static Point Center(Control control, Window window)
        => control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;

    private static void Click(Window window, Point point)
    {
        window.MouseMove(point, RawInputModifiers.None);
        window.MouseDown(point, MouseButton.Left, RawInputModifiers.None);
        window.MouseUp(point, MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }

    private static async Task Until(Func<bool> ready, Func<string?> details)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        try
        {
            while (!ready()) await Task.Delay(25, deadline.Token);
        }
        catch (OperationCanceledException)
        {
            Assert.Fail($"Resident Lab did not reach the requested state: {details()}");
        }
    }

    private static Point? FindColor(Bitmap frame, PixelRect area, byte red, byte green, byte blue)
    {
        var stride = checked(area.Width * 4);
        var length = checked(stride * area.Height);
        var memory = Marshal.AllocHGlobal(length);
        try
        {
            frame.CopyPixels(area, memory, length, stride);
            var pixels = new byte[length];
            Marshal.Copy(memory, pixels, 0, length);
            for (var i = 0; i < pixels.Length; i += 4)
            {
                if (pixels[i + 1] == green
                    && ((pixels[i] == red && pixels[i + 2] == blue)
                        || (pixels[i] == blue && pixels[i + 2] == red)))
                    return new Point(area.X + i % stride / 4 + .5, area.Y + i / stride + .5);
            }
            return null;
        }
        finally { Marshal.FreeHGlobal(memory); }
    }
}
