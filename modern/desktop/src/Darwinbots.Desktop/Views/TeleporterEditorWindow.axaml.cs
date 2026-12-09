using Avalonia.Controls;
using Avalonia.Interactivity;
using Darwinbots.Desktop.Core;

namespace Darwinbots.Desktop.Views;

public sealed partial class TeleporterEditorWindow : Window
{
    private TeleporterSnapshot _original;
    private bool _loading;

    internal bool HasPendingEdits { get; private set; }

    public TeleporterEditorWindow() : this(new TeleporterSnapshot(0, [0f, 0f], 1f, [0f, 0f]))
    {
    }

    public TeleporterEditorWindow(TeleporterSnapshot teleporter)
    {
        _original = teleporter ?? throw new ArgumentNullException(nameof(teleporter));
        InitializeComponent();
        WireDirtyHandlers();
        LoadTeleporter(teleporter);
    }

    private void WireDirtyHandlers()
    {
        void MarkEdited() { if (!_loading) HasPendingEdits = true; }
        Mode.SelectionChanged += (_, _) => MarkEdited();
        foreach (var numeric in new[] { CenterX, CenterY, DestinationX, DestinationY })
            numeric.ValueChanged += (_, _) => MarkEdited();
        foreach (var slider in new[] { Radius, PollInterval, Capacity, BackflowLimit })
            slider.ValueChanged += (_, _) => MarkEdited();
        foreach (var box in new[] { TeleportVegetables, TeleportCorpses, TeleportHeterotrophs, FixedPosition, RespectShapes })
            box.IsCheckedChanged += (_, _) => MarkEdited();
        foreach (var text in new[] { Path, InboundPath, OutboundPath })
            text.TextChanged += (_, _) => MarkEdited();
    }

    internal void LoadTeleporter(TeleporterSnapshot teleporter)
    {
        if (teleporter.Internet || string.Equals(teleporter.Mode.Trim(), "internet", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("This legacy teleporter cannot be edited.", nameof(teleporter));
        _loading = true;
        try
        {
            _original = teleporter;
            Result = null;
            Mode.SelectedIndex = ModeIndex(teleporter.Mode);
            CenterX.Value = (decimal)teleporter.Center.ElementAtOrDefault(0);
            CenterY.Value = (decimal)teleporter.Center.ElementAtOrDefault(1);
            DestinationX.Value = (decimal)teleporter.Destination.ElementAtOrDefault(0);
            DestinationY.Value = (decimal)teleporter.Destination.ElementAtOrDefault(1);
            DestinationX.IsEnabled = DestinationY.IsEnabled = !teleporter.RandomDestination;
            RandomDestinationNotice.IsVisible = teleporter.RandomDestination;
            Radius.Value = (decimal)teleporter.Radius;
            PollInterval.Value = teleporter.PollInterval;
            Capacity.Value = teleporter.Capacity;
            BackflowLimit.Value = teleporter.BackflowLimit;
            BackflowLimit.IsEnabled = !teleporter.RandomDestination;
            TeleportVegetables.IsChecked = teleporter.TeleportVegetables;
            TeleportCorpses.IsChecked = teleporter.TeleportCorpses;
            TeleportHeterotrophs.IsChecked = teleporter.TeleportHeterotrophs;
            FixedPosition.IsChecked = teleporter.FixedPosition;
            RespectShapes.IsChecked = teleporter.RespectShapes;
            Path.Text = teleporter.Path;
            InboundPath.Text = teleporter.InboundPath;
            OutboundPath.Text = teleporter.OutboundPath;
            RefreshStatistics(teleporter);
            HasPendingEdits = false;
        }
        finally
        {
            _loading = false;
        }
    }

    internal void RefreshStatistics(TeleporterSnapshot teleporter) =>
        Statistics.Text = $"Sent {teleporter.Sent:N0} · received {teleporter.Received:N0}";

    public TeleporterSnapshot? Result { get; private set; }
    internal uint TeleporterId => _original.Id;

    private static int ModeIndex(string? mode) => mode?.Trim().ToLowerInvariant() switch
    {
        "inbound" => 1,
        "outbound" => 2,
        _ => 0,
    };

    private void Apply_Click(object? sender, RoutedEventArgs e)
    {
        Result = BuildResult(_original);
        Close();
    }

    internal TeleporterSnapshot BuildResult(TeleporterSnapshot current)
    {
        float[] center =
        [
            ReadGeometry(CenterX, _original.Center.ElementAtOrDefault(0), current.Center.ElementAtOrDefault(0)),
            ReadGeometry(CenterY, _original.Center.ElementAtOrDefault(1), current.Center.ElementAtOrDefault(1)),
        ];
        float[] destination =
        [
            ReadGeometry(DestinationX, _original.Destination.ElementAtOrDefault(0), current.Destination.ElementAtOrDefault(0)),
            ReadGeometry(DestinationY, _original.Destination.ElementAtOrDefault(1), current.Destination.ElementAtOrDefault(1)),
        ];
        return ObjectEditorPolicy.BuildTeleporterPayload(
            current,
            Mode.SelectedIndex switch
            {
                1 => "inbound",
                2 => "outbound",
                _ => "intrasim",
            },
            center,
            ReadGeometry(Radius, _original.Radius, current.Radius, fallback: 1m),
            destination,
            (uint)(PollInterval.Value ?? 1m),
            (int)(Capacity.Value ?? 1m),
            (uint)(BackflowLimit.Value ?? 0m),
            TeleportVegetables.IsChecked == true,
            TeleportCorpses.IsChecked == true,
            TeleportHeterotrophs.IsChecked == true,
            FixedPosition.IsChecked == true,
            RespectShapes.IsChecked == true,
            Path.Text?.Trim() ?? string.Empty,
            InboundPath.Text?.Trim() ?? string.Empty,
            OutboundPath.Text?.Trim() ?? string.Empty);
    }

    // Preserve live coordinates and imported Single precision when an input still shows its initial value.
    private static float ReadGeometry(NumericUpDown input, float original, float current, decimal fallback = 0m) =>
        input.Value == (decimal)original ? current : (float)(input.Value ?? fallback);

    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close();
}
