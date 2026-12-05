using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Darwinbots.Desktop.Controls;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.ViewModels;
using Darwinbots.Desktop.Views;
using Xunit;

namespace Darwinbots.Desktop.Tests;

public sealed class NativeShelfCameraBoundaryTests
{
    [Theory]
    [InlineData(859, true)]
    [InlineData(860, false)]
    public async Task OrdinaryWheelStaysWithShelfOrCameraAtBreakpoint(int width,bool compact)
    {
        await DesktopTestApplication.Session.Dispatch(async () =>
        {
            var setup = new WorldSetupOptions {Backend="Cpu",TicksPerUpdate=1,PopulationCapacity=12,
                Seed=19,Species=[new("Witness colony","start stop",false,0xff214f6f,1,1000,0,false,0)]};
            var win = new MainWindow([],setup,NativeEngineClientFactory.Instance,new AuditStorageService())
                {WindowState=WindowState.Normal,Width=width,Height=540};
            try
            {
                var model=Assert.IsType<MainWindowViewModel>(win.DataContext);
                var ready=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                model.PropertyChanged+=(_,e)=>{if(e.PropertyName==nameof(MainWindowViewModel.Status)&&model.Status.StartsWith("WORLD READY",StringComparison.Ordinal))ready.TrySetResult();};
                win.Show();await ready.Task.WaitAsync(TimeSpan.FromSeconds(12));
                RenderedSliderInput.ShowLabDetails(win);
                var shelf=Assert.IsType<ScrollViewer>(win.FindControl<ScrollViewer>("LegacyToolbarScroller"));
                var viewport=Assert.IsType<WorldViewport>(win.FindControl<WorldViewport>("Viewport"));
                var initialZoom=viewport.Zoom;
                void Wheel(Control owner, Point local, Vector delta)
                {
                    var point=owner.TranslatePoint(local,win)!.Value;
                    win.MouseWheel(point,delta,Avalonia.Input.RawInputModifiers.None);
                    Dispatcher.UIThread.RunJobs();win.UpdateLayout();
                }
                // Pointer over the command surface never steers the microscope.
                RenderedSliderInput.Click(win,Assert.IsType<Button>(win.FindControl<Button>("JumpWorld")));
                Assert.InRange(shelf.Offset.X,0,1);
                Wheel(shelf,new(shelf.Viewport.Width*.75,12),new(0,-1));
                Assert.Equal(compact,shelf.Offset.X>1);
                Assert.Equal(initialZoom,viewport.Zoom);
                var offset=shelf.Offset.X;
                // Pointer over the living native world must still zoom it at both widths.
                Wheel(viewport,new(viewport.Bounds.Width*.48,viewport.Bounds.Height*.55),new(0,1));
                Assert.Equal(initialZoom*1.2,viewport.Zoom,precision:4);
                Assert.Equal(offset,shelf.Offset.X,precision:3);
                Assert.Equal(1,model.Population);
            }
            finally {win.Close();}
        },CancellationToken.None);
    }
}
