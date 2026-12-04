using System.Reflection;
using Avalonia.Automation;
using Avalonia.Controls;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.ViewModels;
using Darwinbots.Desktop.Views;
using Xunit;

namespace Darwinbots.Desktop.Tests;

public sealed class PausedBackendReceiptTests
{
    [Theory]
    [InlineData(true, "CPU fallback", "GPU NOT ACTIVE · RUNNING ON CPU")]
    [InlineData(false, "Software GPU", "COMPUTE BACKEND · Software GPU")]
    public async Task CompletedOptInPresentsResolvedComputeEvenBeforeTheNextWorldFrame(
        bool rejectGpu, string expectedBadge, string expectedStatus)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await DesktopTestApplication.Session.Dispatch(async () =>
        {
            var factory = new BackendFixtureFactory(rejectGpu);
            var setup = new WorldSetupOptions
            {
                Backend = "Auto",
                Species = [new("Controlled colony", "start stop", false, 0xff239ac0, 1, 1000, 0, false, 0)],
            };
            var window = new MainWindow([], setup, factory, new AuditStorageService())
                { WindowState = WindowState.Normal, Width = 720, Height = 520 };
            try
            {
                var model = Assert.IsType<MainWindowViewModel>(window.DataContext);
                var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var resolved = new TaskCompletionSource<(string Badge, string Status, string Help)>(
                    TaskCreationOptions.RunContinuationsAsynchronously);
                model.PropertyChanged += (_, change) =>
                {
                    if (change.PropertyName != nameof(MainWindowViewModel.Status)) return;
                    if (model.Status.StartsWith("WORLD READY", StringComparison.Ordinal))
                        ready.TrySetResult();
                    if (model.Status.StartsWith("GPU NOT ACTIVE", StringComparison.Ordinal)
                        || model.Status.StartsWith("COMPUTE BACKEND", StringComparison.Ordinal))
                        resolved.TrySetResult((model.BackendBadge, model.Status, model.BackendHelp));
                };

                window.Show();
                await ready.Task.WaitAsync(deadline.Token);
                RenderedSliderInput.ShowLabDetails(window);
                var badge = Assert.IsType<TextBlock>(window.FindControl<TextBlock>("ActiveComputeBackend"));
                Assert.Equal("CPU (Auto)", badge.Text);
                var session = Assert.IsType<SimulationSession>(typeof(MainWindow)
                    .GetField("_session", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window));
                var pausedTick = session.LatestSnapshot.Tick;
                var releaseRedraw = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var frame = session.AdvanceWithNativeRedrawAsync(async () =>
                {
                    // A pause may leave a queued cycle waiting for its redraw. Hold
                    // that publication boundary without relying on dispatcher timing.
                    await releaseRedraw.Task;
                    return (pausedTick, 0UL);
                });
                try
                {
                    var backend = Assert.IsType<Button>(window.FindControl<Button>("BackendButton"));
                    RenderedSliderInput.Click(window, backend);
                    var receipt = await resolved.Task.WaitAsync(deadline.Token);
                    Assert.Equal(expectedStatus, receipt.Status);
                    Assert.Equal(expectedBadge, receipt.Badge);
                    Assert.Equal(expectedBadge, badge.Text);
                    var evidence = rejectGpu ? "Controlled unavailable adapter" : "software adapter on CPU";
                    Assert.Contains(evidence, receipt.Help, StringComparison.Ordinal);
                    Assert.Contains(evidence, AutomationProperties.GetName(badge), StringComparison.Ordinal);
                    Assert.Contains("Switch:Gpu", factory.Engine.Calls);
                    Assert.Equal(pausedTick, session.LatestSnapshot.Tick);
                    Assert.DoesNotContain(factory.Engine.Calls, call => call.StartsWith("Tick:", StringComparison.Ordinal));
                }
                finally
                {
                    releaseRedraw.TrySetResult();
                    await frame;
                }
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    private sealed class BackendFixtureFactory(bool rejectGpu) : IEngineClientFactory
    {
        public BackendFixture Engine { get; } = new(rejectGpu);
        public IEngineClient Create(WorldSetupOptions setup)
        {
            Assert.Equal("Auto", setup.Backend);
            return Engine;
        }
    }

    private sealed class BackendFixture(bool rejectGpu) : AuditEngineClient(includeWorldObjects: false)
    {
        private bool _triedGpu;

        public override EngineCapabilities Capabilities() => !_triedGpu
            ? new(1, "Cpu", true, "Prefer CPU on Auto")
            : rejectGpu ? new(1, "Cpu", false, "Controlled unavailable adapter")
            : new(1, "Gpu", true, null) { Adapter = new("Controlled software renderer", "Vulkan", "Cpu") };

        public override void SwitchBackend(string backend)
        {
            Assert.Equal("Gpu", backend);
            _triedGpu = true;
            if (rejectGpu) Calls.Enqueue($"Switch:{backend}");
            else base.SwitchBackend(backend);
        }
    }
}
