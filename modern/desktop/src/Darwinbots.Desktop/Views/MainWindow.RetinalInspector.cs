using Avalonia.Controls;
using Darwinbots.Desktop.Controls;

namespace Darwinbots.Desktop.Views;

public sealed partial class MainWindow
{
    private MenuItem CreateRetinalInspectorMenuItem(ContextMenu owner)
    {
        var item = new MenuItem
        {
            Name = "InspectEyesAndGenesMenuItem",
            Header = "Inspect eyes and genes",
        };
        RetinalInspectionSample? ReadDisplayedBot() => _windowClosed || _loadingSimulation
            || _legacyVideoOff ? null : Viewport.ReadRetinalInspection();
        owner.Opened += (_, _) => item.IsEnabled = ReadDisplayedBot() is not null;
        item.Click += (_, _) =>
        {
            if (ReadDisplayedBot() is null) return;
            var pane = _toolWindows.ShowOrActivate("retinal-inspector", () => new RetinalInspectorWindow(ReadDisplayedBot));
            pane.RefreshReading();
        };
        return item;
    }
}
