using Avalonia.Threading;
using Darwinbots.Desktop.Core;

namespace Darwinbots.Desktop.Views;

public sealed partial class MainWindow
{
    private void DisplayFrameProfile(EngineSnapshot snapshot, double drawMilliseconds)
    {
        // Text changes may invalidate layout, so publish after the render callback.
        Dispatcher.UIThread.Post(() =>
        {
            if (_windowClosed) return;
            FrameProfileReadout.Text = $"Sim tick {Duration(snapshot.SimTickMilliseconds)} · "
                + $"FFI transfer {Duration(snapshot.FfiTransferMilliseconds)} · Avalonia draw {Duration(drawMilliseconds)}";
        }, DispatcherPriority.Background);

        static string Duration(double? milliseconds) => milliseconds is { } value ? $"{value:0.00} ms" : "—";
    }
}
