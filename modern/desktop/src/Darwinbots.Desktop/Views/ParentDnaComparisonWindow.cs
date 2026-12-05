using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Darwinbots.Desktop.Core;

namespace Darwinbots.Desktop.Views;

internal sealed class ParentDnaComparisonWindow : Window
{
    public ParentDnaComparisonWindow(DnaParentComparison comparison, string? workshopStartingRecipe = null)
    {
        var workshopFamily = workshopStartingRecipe is not null && comparison.Pair is not null;
        Title = workshopFamily ? "Your founder’s family DNA" : "Compare DNA with parent";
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
            Text = Title, FontSize = 19, FontWeight = FontWeight.SemiBold,
            Margin = new Thickness(0, 0, 0, 8),
        };
        AutomationProperties.SetHeadingLevel(heading, 1);
        var body = new StackPanel { Spacing = 8 };
        var resultHeadline = Headline(comparison);
        var headline = new TextBlock
        {
            Name = "ParentDnaPlainResult", Text = resultHeadline,
            FontSize = 21, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap, Focusable = true,
        };
        AutomationProperties.SetHeadingLevel(headline, 2);
        AutomationProperties.SetName(headline, resultHeadline);
        body.Children.Add(headline);
        body.Children.Add(new TextBlock
        {
            Name = "ParentDnaWhoAndWhen", Text = Explain(comparison), TextWrapping = TextWrapping.Wrap,
        });
        if (comparison.Pair is { } pair)
        {
            if (workshopFamily)
            {
                body.Children.Add(new TextBlock
                {
                    Name = "WorkshopFamilyWhatMatches", TextWrapping = TextWrapping.Wrap,
                    Text = pair.Difference.Kind == DnaDifferenceKind.Same
                        ? "This offspring has the same DNA instructions as your founder. No DNA differences were found in this pair."
                        : "This offspring’s DNA differs from your founder’s. The comparison does not show when those differences appeared.",
                });
                body.Children.Add(new TextBlock
                {
                    Name = "WorkshopFamilyStartingRecipe", TextWrapping = TextWrapping.Wrap,
                    Text = $"Workshop starting recipe: {workshopStartingRecipe}. Those settings describe how your founder started, not how the offspring behaves.",
                });
            }
            if (pair.Difference.Kind == DnaDifferenceKind.TooLarge)
                body.Children.Add(new TextBlock
                {
                    Text = "The full comparison is too large to show here.", TextWrapping = TextWrapping.Wrap,
                });
            body.Children.Add(new TextBlock
            {
                Name = "ParentDnaInterpretationLimit",
                Text = "This compares their DNA now, not at birth. It doesn’t tell you how either cell behaves.",
                TextWrapping = TextWrapping.Wrap,
            });
            var details = new TextBox
            {
                Name = "ParentDnaComparisonDetails", Text = Describe(pair), IsReadOnly = true,
                AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MaxHeight = 158, IsVisible = false,
            };
            ScrollViewer.SetHorizontalScrollBarVisibility(details, ScrollBarVisibility.Disabled);
            ScrollViewer.SetVerticalScrollBarVisibility(details, ScrollBarVisibility.Auto);
            AutomationProperties.SetName(details, "DNA comparison result");
            var showDetails = new CheckBox
            {
                Name = "ShowParentDnaDetails", Content = "Show DNA details", IsChecked = false,
            };
            AutomationProperties.SetName(showDetails, "Show DNA details");
            showDetails.IsCheckedChanged += (_, _) => details.IsVisible = showDetails.IsChecked == true;
            body.Children.Add(showDetails);
            body.Children.Add(details);
        }

        var scroll = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = body,
        };
        DockPanel.SetDock(heading, Dock.Top);
        DockPanel.SetDock(close, Dock.Bottom);
        Content = new DockPanel { Margin = new Thickness(16), Children = { heading, close, scroll } };
        Opened += (_, _) => headline.Focus(NavigationMethod.Tab);
    }

    private static string Headline(DnaParentComparison comparison)
    {
        if (comparison.Pair is not { } pair)
            return comparison.Status switch
            {
                DnaParentComparisonStatus.NoParent => "No parent recorded",
                DnaParentComparisonStatus.CellUnavailable => "This cell is no longer available",
                DnaParentComparisonStatus.ParentUnavailable => "Couldn’t confirm a living parent",
                _ => "DNA comparison unavailable",
            };

        return pair.Difference switch
        {
            { Kind: DnaDifferenceKind.Same } => "Their DNA code matches",
            { Kind: DnaDifferenceKind.TooLarge } => "Their DNA code differs",
            { TotalChanges: 1, Rows: { Count: 1 } rows } => rows[0].Operation switch
            {
                DnaChangeOperation.Added => "One extra piece of DNA in this cell",
                DnaChangeOperation.Removed => "One fewer piece of DNA in this cell",
                _ => "One piece of DNA is different",
            },
            { TotalChanges: 1 } => "One piece of DNA is different",
            { TotalChanges: > 1 } difference => $"{difference.TotalChanges:N0} pieces of DNA are different",
            _ => "Their DNA code differs",
        };
    }

    private static string Explain(DnaParentComparison comparison)
    {
        if (comparison.Pair is { } pair)
            return $"Cell #{pair.Child.AbsoluteId} and its parent #{pair.Parent.AbsoluteId} {AtCut(pair.Cycle)}.";

        return comparison.Status switch
        {
            DnaParentComparisonStatus.NoParent => "The game has no parent on record for this cell.",
            DnaParentComparisonStatus.CellUnavailable => "Select a living cell and try again.",
            DnaParentComparisonStatus.ParentUnavailable =>
                "The game needs both cells to compare their DNA. It can’t look up DNA from birth here.",
            _ => "The game couldn’t compare this cell’s DNA with its parent in this world.",
        };
    }

    private static string AtCut(int cycle) =>
        cycle == -1 ? "before the first cycle" : $"at cycle {cycle:N0}";

    private static string Describe(LiveDnaParentPair pair)
    {
        var lines = new List<string>
        {
            $"Compared with the live parent {AtCut(pair.Cycle)}, not at birth.",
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
