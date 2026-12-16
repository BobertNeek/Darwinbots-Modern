using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Darwinbots.Desktop.Survival;
using ShapePath = Avalonia.Controls.Shapes.Path;

namespace Darwinbots.Desktop.Views;

public sealed partial class SurvivalWindow
{
    private static readonly string[] QuestNames = ["Connections", "Rapid breeding", "Big body"];
    private static readonly (string Color, string Geometry)[] Symbols =
    [
        ("#82E9ED", "M12,1 A3,3 0 1 0 12.01,1 M4,16 A3,3 0 1 0 4.01,16 M20,16 A3,3 0 1 0 20.01,16 M10,6 L5,16 M14,6 L19,16 M7,19 H17"),
        ("#88E6AF", "M2,8 Q3,5 6,5 H21 L16,1 M21,5 L16,10 M22,16 Q21,19 18,19 H3 L8,23 M3,19 L8,14"),
        ("#FFAC8F", "M7,10 A6,6 0 1 0 7.01,10 M17,2 A6,6 0 1 0 17.01,2 M6,16 H8 M16,8 H18"),
        ("#D7A7FB", "M6,18 C0,12 16,0 20,6 C26,12 11,24 6,18 Z M2,6 V1 H7 M2,1 L7,6 M17,23 H22 V18 M17,18 L22,23"),
        ("#91D5FD", "M1,16 C10,-1 13,16 23,2 M0,21 C10,6 15,21 24,8 M2,10 C11,-1 14,9 20,1"),
        ("#95ECBE", "M12,1 A11,11 0 1 0 12.01,1 M12,6 V18 M6,12 H18")
    ];

    private sealed record PartRow(Trait Part, Border Box, ShapePath Icon, TextBlock Label, TextBlock Cost,
        Button Minus, TextBlock Rank, Button Plus);

    private readonly List<PartRow> _parts = [];
    private readonly List<Button> _habitats = [];
    private readonly List<Button> _routes = [];
    private bool _habitatOpen;
    private static IBrush Tint(string color) => new SolidColorBrush(Color.Parse(color));

    private static ShapePath Symbol(Trait part, double size)
    {
        var icon = Symbols[(int)part];
        return new ShapePath
        {
            Data = Geometry.Parse(icon.Geometry), Stroke = Tint(icon.Color), Stretch = Stretch.Uniform,
            Width = size, Height = size, StrokeThickness = 1.8, StrokeLineCap = PenLineCap.Round,
            VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false
        };
    }

    private void CreateChoices()
    {
        var routeCount = _pilot ? TrialSpec.All.Length : QuestNames.Length;
        for (var i = 0; i < routeCount; i++)
        {
            var index = i;
            var name = _pilot ? TrialSpec.All[i].Name : QuestNames[i];
            var group = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            if (!_pilot) group.Children.Add(Symbol(new[] { Trait.Ties, Trait.Division, Trait.Growth }[i], 24));
            group.Children.Add(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center });
            group.Children.Add(new ShapePath
            {
                Width = 12, Height = 10, Stretch = Stretch.Uniform, VerticalAlignment = VerticalAlignment.Center,
                Data = Geometry.Parse("M1,6 L5,10 L13,1"), Stroke = Tint("#FFDD88"), StrokeThickness = 2,
                IsVisible = false
            });
            var button = new Button { Content = group, Margin = new Thickness(2), Name = $"Route{i}" };
            button.Classes.Add("segment");
            AutomationProperties.SetName(button, name);
            button.Click += (_, _) => { if (_route != index) SwitchTo(index, _method); };
            _routes.Add(button);
            RouteButtons.Children.Add(button);
        }
        if (_pilot) return;
        foreach (var part in Enum.GetValues<Trait>())
        {
            var row = CreateRow(part);
            _parts.Add(row);
            Parts.Children.Add(row.Box);
        }
        foreach (var habitat in Enum.GetValues<Habitat>())
        {
            var (name, effect) = EvolutionPond.Habitats[(int)habitat];
            var button = new Button { Name = $"Habitat{habitat}", Content = name, Margin = new Thickness(2) };
            button.Classes.Add("small");
            ToolTip.SetTip(button, effect);
            button.Click += (_, _) => { Quest!.SetHabitat(habitat); Refresh(); };
            _habitats.Add(button);
            Habitats.Children.Add(button);
        }
    }

    private PartRow CreateRow(Trait part)
    {
        var spec = SurvivalGenes.Parts[(int)part];
        var icon = Symbol(part, 24);
        var name = new TextBlock { Text = spec.Name, FontSize = 16, VerticalAlignment = VerticalAlignment.Center };
        var cost = new TextBlock { FontSize = 13, Foreground = Tint("#F5D481") };
        var info = new StackPanel { Children = { name, cost }, VerticalAlignment = VerticalAlignment.Center };
        Button Step(int direction)
        {
            var button = new Button
            {
                Name = (direction > 0 ? "Add" : "Refund") + part, Content = direction > 0 ? "+" : "−",
                VerticalAlignment = VerticalAlignment.Center
            };
            button.Classes.Add("step");
            AutomationProperties.SetName(button, (direction > 0 ? "Buy " : "Refund ") + spec.Name);
            button.Click += (_, _) => { Quest!.Change(part, direction); Refresh(); };
            return button;
        }
        var minus = Step(-1);
        var plus = Step(1);
        var rank = new TextBlock
        {
            FontSize = 16, FontWeight = FontWeight.SemiBold, TextAlignment = TextAlignment.Center,
            MinWidth = 18, VerticalAlignment = VerticalAlignment.Center
        };
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto,Auto"), ColumnSpacing = 7 };
        foreach (var item in new Control[] { icon, info, minus, rank, plus })
        {
            Grid.SetColumn(item, grid.Children.Count);
            grid.Children.Add(item);
        }
        var box = new Border
        {
            CornerRadius = new CornerRadius(8), Background = Tint("#0D312D"), BorderBrush = Tint("#305951"),
            BorderThickness = new Thickness(1), Padding = new Thickness(9, 4), Child = grid
        };
        ToolTip.SetTip(box, spec.Effect);
        return new(part, box, icon, name, cost, minus, rank, plus);
    }

    private void ResizePanels(Size size)
    {
        var small = size.Width < 980;
        var shortView = size.Height < 710;
        var slim = small || shortView;
        var width = Math.Clamp(size.Width * .286, 260, 420);
        Workspace.ColumnDefinitions[1].Width = new GridLength(width);
        Workspace.Margin = new Thickness(slim ? 6 : 14, slim ? 6 : 12);
        Workspace.RowSpacing = slim ? 5 : 10;
        Workspace.ColumnSpacing = slim ? 6 : 12;
        SidePane.Padding = new Thickness(slim ? 7 : 13);
        GoalPanel.Margin = new Thickness(slim ? 9 : 16, slim ? 6 : 12);
        ModeTitle.FontSize = small ? 22 : shortView ? 27 : 34;
        ModeTitle.Margin = new Thickness(0, 0, small ? 80 : 0, 0);
        GoalTitle.FontSize = small ? 17 : 21;
        GoalHint.FontSize = slim ? 13 : 15;
        StageCounter.FontSize = slim ? 13 : 15;
        foreach (var stat in new[] { StatFirst, StatSecond, StatThird }) stat.FontSize = slim ? 13 : 16;
        foreach (var title in new[] { TraitsTitle, HabitatTitle }) title.FontSize = slim ? 18 : 22;
        Credits.FontSize = slim ? 15 : 18;
        RouteButtons.Columns = _pilot ? small ? 4 : 8 : 3;
        RouteButtons.Rows = _pilot && small ? 2 : 1;
        foreach (var button in _routes)
        {
            button.FontSize = slim || _pilot ? 14 : 18;
            button.MinHeight = slim ? 32 : 42;
            if (!_pilot && button.Content is StackPanel panel) panel.Children[0].IsVisible = !small;
        }
        foreach (var row in _parts)
        {
            row.Box.Padding = new Thickness(slim ? 5 : 9, shortView ? 0 : small ? 2 : 4);
            row.Icon.Width = row.Icon.Height = slim ? 18 : 24;
            row.Label.FontSize = slim ? 14 : 16;
            row.Cost.FontSize = slim ? 12 : 13;
        }
        Parts.Spacing = shortView ? 2 : small ? 3 : 5;
        QuestTools.Spacing = TraitPanel.Spacing = slim ? 4 : 7;
        CompactSections.IsVisible = !_pilot && (size.Height < 745 || small && size.Height < 805);
        ShowSection(_habitatOpen);
    }

    private void ShowSection(bool habitat)
    {
        _habitatOpen = habitat;
        var compact = CompactSections.IsVisible;
        Mark(ShowTraits, !habitat);
        Mark(ShowHabitat, habitat);
        TraitPanel.IsVisible = !compact || !habitat;
        HabitatPanel.IsVisible = !compact || habitat;
        SelectionHint.IsVisible = compact;
        if (compact) SideScroll.Offset = default;
    }
}
