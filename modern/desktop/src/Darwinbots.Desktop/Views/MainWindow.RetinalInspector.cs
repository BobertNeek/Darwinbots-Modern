using Avalonia;
using Avalonia.Controls;
using Darwinbots.Desktop.Controls;

namespace Darwinbots.Desktop.Views;

public sealed partial class MainWindow
{
    private const string RetinalInspectorKey = "retinal-inspector";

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
        item.Click += (_, _) => OpenRetinalInspector();
        return item;
    }

    private void OpenRetinalInspector()
    {
        RetinalInspectionSample? ReadDisplayedBot() => _windowClosed || _loadingSimulation
            || _legacyVideoOff ? null : Viewport.ReadRetinalInspection();
        if (ReadDisplayedBot() is null) return;
        var pane = _toolWindows.ShowOrActivate(RetinalInspectorKey, () =>
        {
            var window = new RetinalInspectorWindow(ReadDisplayedBot, Viewport.SetRetinalInspection,
                () => _liveEnvironment.Waste?.AlzheimerThreshold);
            PlaceRetinalInspector(window);
            return window;
        });
        pane.RefreshReading();
    }

    private void PlaceRetinalInspector(Window inspector)
    {
        var screen = Screens.ScreenFromWindow(this);
        if (screen is null) return;
        var area = screen.WorkingArea;
        var width = (int)Math.Ceiling(inspector.Width * screen.Scaling);
        var height = (int)Math.Ceiling(inspector.Height * screen.Scaling);
        var gap = (int)Math.Round(12 * screen.Scaling);
        var right = Position.X + (int)Math.Ceiling(Bounds.Width * screen.Scaling) + gap;
        var left = Position.X - width - gap;
        var rightFits = right >= area.X && right + width <= area.Right;
        if (!rightFits && (left < area.X || left + width > area.Right)) return;
        inspector.WindowStartupLocation = WindowStartupLocation.Manual;
        inspector.Position = new PixelPoint(rightFits ? right : left,
            Math.Clamp(Position.Y, area.Y, Math.Max(area.Y, area.Bottom - height)));
    }
}
