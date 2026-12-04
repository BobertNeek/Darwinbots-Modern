using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Darwinbots.Desktop.Core;

namespace Darwinbots.Desktop.Views;

internal sealed class ParentDnaComparisonWindow : Window
{
    public ParentDnaComparisonWindow(DnaParentComparison comparison)
    {
        Title = "Compare DNA with parent";
        Width = 545;
        Height = 365;
        MinWidth = 350;
        MinHeight = 260;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var close = new Button
        {
            Name = "CloseParentDnaComparison", Content = "Close", IsDefault = true, IsCancel = true,
            HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0),
        };
        close.Click += (_, _) => Close();
        var heading = new TextBlock
        {
            Text = "Compare DNA with parent", FontSize = 19, FontWeight = FontWeight.SemiBold,
            Margin = new Thickness(0, 0, 0, 8),
        };
        AutomationProperties.SetHeadingLevel(heading, 1);
        var details = new TextBox
        {
            Name = "ParentDnaComparisonDetails", Text = Describe(comparison), IsReadOnly = true,
            AcceptsReturn = true, TextWrapping = TextWrapping.Wrap,
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(details, Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled);
        ScrollViewer.SetVerticalScrollBarVisibility(details, Avalonia.Controls.Primitives.ScrollBarVisibility.Auto);
        AutomationProperties.SetName(details, "DNA comparison result");
        DockPanel.SetDock(heading, Dock.Top);
        DockPanel.SetDock(close, Dock.Bottom);
        Content = new DockPanel { Margin = new Thickness(16), Children = { heading, close, details } };
        Opened += (_, _) => details.Focus(NavigationMethod.Tab);
    }

    internal static string Describe(DnaParentComparison comparison)
    {
        if (comparison.Pair is not { } pair)
            return comparison.Status switch
            {
                DnaParentComparisonStatus.NoParent => "This cell has no recorded parent.",
                DnaParentComparisonStatus.CellUnavailable => "This cell is no longer available. Select a living cell and try again.",
                DnaParentComparisonStatus.ParentUnavailable =>
                    "No living parent can be confirmed for this cell. DNA from its birth isn’t available here.",
                _ => "Parent DNA comparison isn’t available for this world.",
            };

        var lines = new List<string>
        {
            $"Compared with the live parent at cycle {pair.Cycle:N0}, not at birth.",
            $"Selected cell #{pair.Child.AbsoluteId}: {pair.ChildBlocks:N0} DNA blocks.",
            $"Primary parent #{pair.Parent.AbsoluteId}: {pair.ParentBlocks:N0} DNA blocks.",
            "",
        };
        switch (pair.Difference.Kind)
        {
            case DnaDifferenceKind.Same:
                lines.Add("Their DNA instructions match at this cycle.");
                break;
            case DnaDifferenceKind.TooLarge:
                lines.Add($"Their instructions differ, starting at block {pair.Difference.FirstDifferentBlock:N0}. The rest is too large to align here.");
                break;
            default:
                var count = pair.Difference.TotalChanges;
                lines.Add(count == 1 ? "1 DNA block difference." : $"{count:N0} DNA block differences.");
                foreach (var row in pair.Difference.Rows ?? [])
                    lines.Add(row switch
                    {
                        { Operation: DnaChangeOperation.Added, Child: { } child } =>
                            $"Added in selected cell, block {child.Block:N0}: {child.Label}",
                        { Operation: DnaChangeOperation.Removed, Parent: { } parent } =>
                            $"Missing from selected cell, parent block {parent.Block:N0}: {parent.Label}",
                        { Parent: { } parent, Child: { } child } =>
                            $"Changed: parent block {parent.Block:N0} ({parent.Label}) to selected cell block {child.Block:N0} ({child.Label})",
                        _ => throw new InvalidDataException("The engine returned an incomplete DNA change."),
                    });
                if (pair.Difference.Rows is { } shown && shown.Count < count)
                    lines.Add($"Showing the first {shown.Count:N0} differences.");
                break;
        }
        lines.Add("");
        lines.Add("This shows current instructions, not when they changed or what they do.");
        return string.Join(Environment.NewLine, lines);
    }
}
