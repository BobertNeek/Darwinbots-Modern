using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.Services;

namespace Darwinbots.Desktop.Controls;

/// <summary>Illustrate the founder's chosen traits with the live pond's cell renderer.</summary>
public sealed class FounderPreview : Control
{
    private readonly DispatcherTimer _animator = new() { Interval = TimeSpan.FromMilliseconds(66) };
    private WorkshopFounderRecipe? _recipe;
    private Color _color;
    private ulong _frame;
    private FlagellumSnapshot[]? _tails;
    private CellPowersSnapshot? _powers;

    public FounderPreview()
    {
        ClipToBounds = true;
        _animator.Tick += (_, _) =>
        {
            if (!IsEffectivelyVisible) return;
            _frame++;
            InvalidateVisual();
        };
        AttachedToVisualTree += (_, _) =>
        {
            if (GamePreferences.Graphics.AmbientWaterMotion && !GamePreferences.Accessibility.DisableCellPulse) _animator.Start();
        };
        DetachedFromVisualTree += (_, _) => _animator.Stop();
    }

    internal void Present(WorkshopFounderRecipe recipe, uint pigment)
    {
        _recipe = recipe;
        _color = Color.FromUInt32(pigment);
        var rack = recipe.SnapInGenes;
        _tails = rack?.Flagella is { } tail
            ? Enumerable.Range(0, tail.Count).Select(i => new FlagellumSnapshot(
                MathF.PI + (float)((tail.MountAngle + (i - (tail.Count - 1) * .5) * tail.Spread) / 200), 1f)).ToArray()
            : null;
        _powers = new CellPowersSnapshot(
            Hairs: (byte)(rack?.SwimHairs?.Density ?? 0), HairPull: rack?.SwimHairs?.PullFood ?? false,
            ArmAngleRad: rack?.StretchyArm?.ReachAngle / 200f, Bubbles: (byte)(rack?.AirBubbles?.FloatLevel ?? 0),
            Glow: (byte)(rack?.GlowDisguise?.FlashPower ?? 0));
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (_recipe is not { } recipe) return;
        var radius = Math.Min(Bounds.Width, Bounds.Height) * (_tails?.Length > 1 ? .17 : .23);
        var plant = recipe.Style == FounderStyle.SunCell;
        var center = new Point(Bounds.Width * (plant ? .5 : .59), Bounds.Height * .49);
        var armor = recipe.SnapInGenes?.Armor;
        OrganicCellRenderer.DrawCell(context, center, radius, -.42 + Math.Sin(_frame * .033) * .11,
            _color, plant, false, _frame, 17, recipe.StartingEnergy / 12_000.0,
            Math.Min(1, (armor?.ShellTarget ?? 0) / 1000.0), Math.Min(1, (armor?.SlimeTarget ?? 0) / 1000.0),
            0, recipe.Thrust / 60.0, flagella: _tails, powers: _powers);
    }
}
