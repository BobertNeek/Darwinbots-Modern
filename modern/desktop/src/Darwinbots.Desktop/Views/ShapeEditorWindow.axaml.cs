using System.Globalization;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Darwinbots.Desktop.Core;

namespace Darwinbots.Desktop.Views;

public sealed partial class ShapeEditorWindow : Window
{
    private readonly ObstacleSnapshot _original;

    public ShapeEditorWindow() : this(new ObstacleSnapshot(0, [0f, 0f], [1f, 1f]))
    {
    }

    public ShapeEditorWindow(ObstacleSnapshot obstacle, bool shapesVisible = false)
    {
        _original = obstacle ?? throw new ArgumentNullException(nameof(obstacle));
        InitializeComponent();
        ShapesVisibleToggle.IsChecked = shapesVisible;
        MinimumX.Value = (decimal)obstacle.Minimum.ElementAtOrDefault(0);
        MinimumY.Value = (decimal)obstacle.Minimum.ElementAtOrDefault(1);
        MaximumX.Value = (decimal)obstacle.Maximum.ElementAtOrDefault(0);
        MaximumY.Value = (decimal)obstacle.Maximum.ElementAtOrDefault(1);
        ColorText.Text = $"#{obstacle.Color:X8}";
        OpacityValue.Value = (decimal)obstacle.Opacity;
        DriftX.Value = (decimal)obstacle.Drift.ElementAtOrDefault(0);
        DriftY.Value = (decimal)obstacle.Drift.ElementAtOrDefault(1);
        VisionPolicy.SelectedIndex = obstacle.VisionPolicy.Equals("see_through", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        ShotPolicy.SelectedIndex = obstacle.ShotPolicy.ToLowerInvariant() switch
        {
            "pass_through" => 1,
            "reflect" => 2,
            _ => 0,
        };
    }

    public ObstacleSnapshot? Result { get; private set; }
    public bool ShapesVisible => ShapesVisibleToggle.IsChecked == true;

    private void Apply_Click(object? sender, RoutedEventArgs e)
    {
        ValidationErrorText.IsVisible = false;
        ValidationErrorText.Text = string.Empty;

        var rawColor = (ColorText.Text ?? string.Empty).Trim().TrimStart('#');
        if (rawColor.Length == 6) rawColor = "FF" + rawColor;
        if (rawColor.Length != 8 || !uint.TryParse(rawColor, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var color))
        {
            ShowValidationError("Enter a valid 6- or 8-digit ARGB hex color (e.g. #FF4488CC).");
            return;
        }

        var minX = (float)(MinimumX.Value ?? 0m);
        var minY = (float)(MinimumY.Value ?? 0m);
        var maxX = (float)(MaximumX.Value ?? 0m);
        var maxY = (float)(MaximumY.Value ?? 0m);
        if (minX >= maxX || minY >= maxY)
        {
            ShowValidationError("Minimum X and Y must be strictly less than Maximum X and Y.");
            return;
        }

        try
        {
            Result = ObjectEditorPolicy.BuildObstaclePayload(
                _original,
                [minX, minY],
                [maxX, maxY],
                color,
                (float)(OpacityValue.Value ?? 1m),
                [(float)(DriftX.Value ?? 0m), (float)(DriftY.Value ?? 0m)],
                VisionPolicy.SelectedIndex == 1 ? "see_through" : "opaque",
                ShotPolicy.SelectedIndex switch
                {
                    1 => "pass_through",
                    2 => "reflect",
                    _ => "absorb",
                });
            Close();
        }
        catch (ArgumentException ex)
        {
            ShowValidationError(ex.Message);
        }
    }

    private void ShowValidationError(string message)
    {
        ValidationErrorText.Text = message;
        ValidationErrorText.IsVisible = true;
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close();
}
