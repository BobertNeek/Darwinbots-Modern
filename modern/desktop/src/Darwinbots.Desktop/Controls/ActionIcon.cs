using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace Darwinbots.Desktop.Controls;

public enum ActionGlyph
{
    None, Play, Pause, Step, NewWorld, CreateWorld, Open, Save, Info,
    AddDna, Duplicate, Apply, ZoomIn, ZoomOut, Graph,
}

/// <summary>Opt-in artwork on ordinary buttons. The original Content, names,
/// focus target and action route remain the button's public contract.</summary>
public sealed class ActionIcon : AvaloniaObject
{
    private static readonly ConditionalWeakTable<Button, Presentation> Presentations = new();

    public static readonly AttachedProperty<ActionGlyph> GlyphProperty =
        AvaloniaProperty.RegisterAttached<ActionIcon, Button, ActionGlyph>("Glyph");

    public static readonly AttachedProperty<string?> LabelProperty =
        AvaloniaProperty.RegisterAttached<ActionIcon, Button, string?>("Label");

    public static readonly AttachedProperty<bool> AlwaysShowLabelsProperty =
        AvaloniaProperty.RegisterAttached<ActionIcon, StyledElement, bool>("AlwaysShowLabels", inherits: true);

    static ActionIcon()
    {
        GlyphProperty.Changed.AddClassHandler<Button>((button, _) =>
        {
            if (GetGlyph(button) != ActionGlyph.None)
                Presentations.GetValue(button, static owner => new Presentation(owner)).Refresh();
        });
        LabelProperty.Changed.AddClassHandler<Button>((button, _) =>
        {
            if (Presentations.TryGetValue(button, out var presentation))
                presentation.Refresh();
        });
    }

    public static ActionGlyph GetGlyph(Button target) => target.GetValue(GlyphProperty);
    public static void SetGlyph(Button target, ActionGlyph value) => target.SetValue(GlyphProperty, value);
    public static string? GetLabel(Button target) => target.GetValue(LabelProperty);
    public static void SetLabel(Button target, string? value) => target.SetValue(LabelProperty, value);
    public static bool GetAlwaysShowLabels(StyledElement target) => target.GetValue(AlwaysShowLabelsProperty);
    public static void SetAlwaysShowLabels(StyledElement target, bool value) => target.SetValue(AlwaysShowLabelsProperty, value);

    private sealed class Presentation
    {
        private readonly Button _owner;
        private readonly ToolTip _hint = new() { IsHitTestVisible = false, Focusable = false };
        private readonly TextBlock _hintTitle = new() { FontWeight = FontWeight.SemiBold };
        private readonly TextBlock _hintDetail = new() { MaxWidth = 250, TextWrapping = TextWrapping.Wrap };
        private TextBlock? _inline;
        private PathIcon? _icon;
        private string? _originalHint;
        private bool _changingTip;

        public Presentation(Button owner)
        {
            _owner = owner;
            _hint.Content = new StackPanel { Spacing = 2, Children = { _hintTitle, _hintDetail } };
            owner.ContentTemplate = new FuncDataTemplate<string>((_, _) =>
            {
                _icon = new PathIcon { Width = 16, Height = 16, IsHitTestVisible = false };
                _inline = new TextBlock { VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
                var visual = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 6,
                    VerticalAlignment = VerticalAlignment.Center,
                    IsHitTestVisible = false,
                    Children = { _icon, _inline },
                };
                Refresh();
                return visual;
            });
            owner.AttachedToVisualTree += (_, _) =>
            {
                if (!owner.IsSet(ToolTip.PlacementProperty))
                    ToolTip.SetPlacement(owner, PlacementMode.Bottom);
                if (!owner.IsSet(ToolTip.VerticalOffsetProperty))
                    ToolTip.SetVerticalOffset(owner, ToolTip.GetPlacement(owner) == PlacementMode.Top ? -8 : 8);
                InstallHint();
                Refresh();
            };
            owner.DetachedFromVisualTree += (_, _) => ToolTip.SetIsOpen(owner, false);
            owner.PropertyChanged += (_, change) =>
            {
                if (change.Property == ContentControl.ContentProperty || change.Property == AlwaysShowLabelsProperty)
                    Refresh();
                else if (change.Property == ToolTip.TipProperty && !_changingTip && owner.IsAttachedToVisualTree())
                {
                    InstallHint();
                    Refresh();
                }
                else if (change.Property == Visual.IsVisibleProperty && !owner.IsVisible)
                    ToolTip.SetIsOpen(owner, false);
            };
            owner.GotFocus += (_, args) =>
            {
                if (args.NavigationMethod is NavigationMethod.Tab or NavigationMethod.Directional
                    && !GetAlwaysShowLabels(owner) && owner.IsEffectivelyVisible && owner.IsEffectivelyEnabled)
                    ToolTip.SetIsOpen(owner, true);
            };
            owner.LostFocus += (_, _) => ToolTip.SetIsOpen(owner, false);
            owner.Click += (_, _) => ToolTip.SetIsOpen(owner, false);
            owner.KeyDown += (_, args) =>
            {
                if (args.Key == Key.Escape) ToolTip.SetIsOpen(owner, false);
            };
        }

        private void InstallHint()
        {
            if (ReferenceEquals(ToolTip.GetTip(_owner), _hint)) return;
            _originalHint = ToolTip.GetTip(_owner) as string;
            _changingTip = true;
            try { ToolTip.SetTip(_owner, _hint); }
            finally { _changingTip = false; }
        }

        public void Refresh()
        {
            var label = GetLabel(_owner) ?? _owner.Content as string ?? string.Empty;
            var showInline = GetAlwaysShowLabels(_owner);
            if (_icon is not null) _icon.Data = GetGeometry(GetGlyph(_owner));
            if (_inline is not null)
            {
                _inline.Text = label;
                _inline.IsVisible = showInline;
            }
            _hintTitle.Text = label;
            _hintDetail.Text = _originalHint;
            _hintDetail.IsVisible = !string.IsNullOrEmpty(_originalHint)
                && !string.Equals(label, _originalHint, StringComparison.OrdinalIgnoreCase);
            if (showInline && _owner.IsFocused)
                ToolTip.SetIsOpen(_owner, false);
        }
    }

    private static Geometry? GetGeometry(ActionGlyph glyph) => GeometryByAction.GetValueOrDefault(glyph);

    // Purpose-drawn monochrome shapes, not fonts: their outline survives theme,
    // small sizes, high DPI, and unavailable fonts without changing meaning.
    private static readonly Dictionary<ActionGlyph, Geometry> GeometryByAction = new()
    {
        [ActionGlyph.Play] = Path("M3 2 L15 8 3 14 Z"),
        [ActionGlyph.Pause] = Path("M3 2 H6.6 V14 H3 Z M9.4 2 H13 V14 H9.4 Z"),
        [ActionGlyph.Step] = Path("M1 2.5 L10.3 8 1 13.5 Z M12.2 2 H15 V14 H12.2 Z"),
        [ActionGlyph.NewWorld] = Path("F0 M2.5 1 H10 L14 5 V15 H2.5 Z M4 2.5 V13.5 H12.5 V5.6 H9.3 V2.5 Z M7.1 6.5 H8.5 V8.8 H10.7 V10.2 H8.5 V12.3 H7.1 V10.2 H5 V8.8 H7.1 Z"),
        [ActionGlyph.CreateWorld] = Path("F0 M7.1 0.8 A6.3 6.3 0 1 0 7.1 13.4 L7.1 11.9 A4.8 4.8 0 1 1 11.9 7.1 H13.4 A6.3 6.3 0 0 0 7.1 0.8 Z M6.9 2.5 H8.1 C6.5 5 6.1 8.6 7.5 11.8 H6 C4.9 8.7 5.1 5.2 6.9 2.5 Z M2.7 6.3 H11.8 V7.7 H2.7 Z M11.4 8.7 H13.1 V11.3 H15.7 V13 H13.1 V15.6 H11.4 V13 H8.8 V11.3 H11.4 Z"),
        [ActionGlyph.Open] = Path("M1 3 H6.5 L8 4.4 H14 V6 H5.6 L2.6 12 H1 Z M6.4 7 H15.8 L12.8 13.5 H3.25 Z"),
        [ActionGlyph.Save] = Path("F0 M2 1 H11.5 L15 4.5 V15 H2 Z M4 2.5 V6.7 H12 V2.8 L11 2.5 Z M5 9 V13.5 H12 V9 Z M9.3 3 H10.6 V5.6 H9.3 Z"),
        [ActionGlyph.Info] = Path("F0 M8 0.8 A7.2 7.2 0 1 0 8 15.2 A7.2 7.2 0 1 0 8 0.8 Z M8 2.4 A5.6 5.6 0 1 1 8 13.6 A5.6 5.6 0 1 1 8 2.4 Z M7.05 7 H8.95 V11.8 H7.05 Z M8 4.15 A1 1 0 1 0 8 6.15 A1 1 0 1 0 8 4.15 Z"),
        [ActionGlyph.AddDna] = Path("M2 1 H3.6 C3.6 5.1 9.5 6 9.5 10.3 C9.5 12.2 8.3 14 6.5 15 H4.2 C6.5 13.4 7.9 12 7.9 10.3 C7.9 6.8 2 5.8 2 1 Z M8.1 1 H9.7 C9.7 5.2 3.6 6.9 3.6 10.3 C3.6 12 4.7 13.5 6.9 15 H4.6 C2.8 13.8 2 12.1 2 10.3 C2 6 8.1 5.1 8.1 1 Z M3 3 H8 V4.4 H3 Z M3 10.4 H8.4 V11.8 H3 Z M12.5 4.9 H14 V7 H16 V8.5 H14 V10.6 H12.5 V8.5 H10.3 V7 H12.5 Z"),
        [ActionGlyph.Duplicate] = Path("F0 M1 1 H11 V3 H2.9 V12 H1 Z M4.9 4 H15 V15 H4.9 Z M6.5 5.5 V13.5 H13.4 V5.5 Z"),
        [ActionGlyph.Apply] = Path("M1.4 7.9 L3.3 6 6.7 9.4 12.7 2.9 14.7 4.7 6.8 13.1 Z"),
        [ActionGlyph.ZoomIn] = Path("F0 M6.5 0.8 A5.7 5.7 0 1 0 6.5 12.2 A5.7 5.7 0 1 0 6.5 0.8 Z M6.5 2.4 A4.1 4.1 0 1 1 6.5 10.6 A4.1 4.1 0 1 1 6.5 2.4 Z M11 10 L15.4 14.4 14.2 15.6 9.8 11.2 Z M5.75 3.9 H7.25 V5.75 H9.1 V7.25 H7.25 V9.1 H5.75 V7.25 H3.9 V5.75 H5.75 Z"),
        [ActionGlyph.ZoomOut] = Path("F0 M6.5 0.8 A5.7 5.7 0 1 0 6.5 12.2 A5.7 5.7 0 1 0 6.5 0.8 Z M6.5 2.4 A4.1 4.1 0 1 1 6.5 10.6 A4.1 4.1 0 1 1 6.5 2.4 Z M11 10 L15.4 14.4 14.2 15.6 9.8 11.2 Z M3.9 5.75 H9.1 V7.25 H3.9 Z"),
        [ActionGlyph.Graph] = Path("M1 1 H2.6 V13.4 H15 V15 H1 Z M3.3 10.7 L6.3 6.7 9 8.5 13.1 2.4 14.5 3.3 9.5 10.8 6.6 8.9 4.6 11.7 Z"),
    };

    private static Geometry Path(string path) => StreamGeometry.Parse(path);
}
