using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Darwinbots.Desktop.Core.LegacyMenus;

namespace Darwinbots.Desktop.Controls;

// The path is taken from the menu tree, not inferred from command names.
public sealed record LabCommandEntry(LegacyCommandId Id, string Label, string Path, string? Shortcut,
    bool Enabled, bool Checked, string? DisabledReason)
{
    // Keep the catalog and its historic gestures unchanged; both spellings
    // remain searchable while the modern index uses the corrected caption.
    public string Title => Id switch
    {
        LegacyCommandId.ObjectsSprial => "Spiral",
        LegacyCommandId.ViewDisplayResourceGuages => "Display Resource Gauges",
        LegacyCommandId.RobotShowPhilogeny => "Show Phylogeny",
        LegacyCommandId.ObjectsHilightTeleporters => "Highlight Teleporters",
        _ => Label,
    };
    public string Detail => !Enabled ? $"{Path}   ·   {DisabledReason ?? "Unavailable"}"
        : Checked ? $"{Path}   ·   On" : Path;

    public override string ToString() => $"{Title}, {Detail}, {Shortcut}".TrimEnd(' ', ',');
}

public sealed partial class LabCommandFinder : Window
{
    private readonly IReadOnlyList<LabCommandEntry> _commands;

    public LabCommandFinder() : this([]) { }

    public LabCommandFinder(IReadOnlyList<LabCommandEntry> commands)
    {
        _commands = commands;
        InitializeComponent();
        RefreshResults();
        Opened += (_, _) => Query.Focus();
        AddHandler(KeyDownEvent, HandleKeys, RoutingStrategies.Tunnel);
    }

    private void Query_Changed(object? sender, TextChangedEventArgs e) => RefreshResults();

    private void RefreshResults()
    {
        if (Results is null) return;
        var terms = (Query.Text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var rows = _commands.Where(c => terms.All(term => Contains(c.Title, term) || Contains(c.Label, term) ||
                                     Contains(c.Path, term) || Contains(c.Shortcut, term)))
            // Prefer commands named in the query over commands that match only a parent menu.
            .OrderByDescending(c => terms.Count(term => Contains(c.Title, term) || Contains(c.Label, term) || Contains(c.Shortcut, term)))
            .ToArray();
        Results.ItemsSource = rows;
        Results.SelectedIndex = rows.Length > 0 ? 0 : -1;
        EmptyHint.IsVisible = rows.Length == 0;
        ResultsLabel.Text = terms.Length == 0 ? $"ALL COMMANDS   /   {rows.Length}"
            : rows.Length == 0 ? "NO MATCHES" : $"MATCHES   /   {rows.Length}";
        RefreshOpenButton();
    }

    private static bool Contains(string? text, string term) =>
        text?.Contains(term, StringComparison.OrdinalIgnoreCase) == true;

    private void Results_SelectionChanged(object? sender, SelectionChangedEventArgs e) => RefreshOpenButton();
    private void RefreshOpenButton()
    {
        if (OpenCommand is not null) OpenCommand.IsEnabled = Results.SelectedItem is LabCommandEntry { Enabled: true };
    }

    private void HandleKeys(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.None) return;
        if (e.Key == Key.Escape) { e.Handled = true; Close(); }
        else if (e.Key == Key.Enter && (Query.IsKeyboardFocusWithin || Results.IsKeyboardFocusWithin))
        {
            e.Handled = true;
            RunSelected();
        }
        else if (Query.IsKeyboardFocusWithin && (e.Key is Key.Down or Key.Up) && Results.ItemCount != 0)
        {
            e.Handled = true;
            Results.SelectedIndex = Math.Clamp(Results.SelectedIndex + (e.Key == Key.Down ? 1 : -1), 0, Results.ItemCount - 1);
            Results.ScrollIntoView(Results.SelectedIndex);
        }
    }

    private void Result_DoubleTapped(object? sender, TappedEventArgs e)
    {
        if (sender is Control { DataContext: LabCommandEntry { Enabled: true } entry }) Close(entry.Id);
    }

    private void RunSelected()
    {
        if (Results.SelectedItem is LabCommandEntry { Enabled: true } entry) Close(entry.Id);
    }

    private void Open_Click(object? sender, RoutedEventArgs e) => RunSelected();
    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close();
}
