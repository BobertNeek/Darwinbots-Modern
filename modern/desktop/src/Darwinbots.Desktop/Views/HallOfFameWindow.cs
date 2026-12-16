using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Darwinbots.Desktop.Controls;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.Services;

namespace Darwinbots.Desktop.Views;

/// <summary>
/// Phase 6.3: Built-in "Hall of Fame" Bestiary Encyclopedia bundling classic historical
/// Darwinbots specimens with plain-English RPN annotations and one-click pond release.
/// </summary>
public sealed class HallOfFameWindow : Window
{
    private readonly SimulationSession? _session;
    private readonly Action<HallOfFameSpecimen, string>? _onExportGeneCard;
    private readonly ListBox _specimenList = new() { Name = "HallOfFameList" };
    private readonly TextBlock _nameText = new() { FontSize = 22, FontWeight = FontWeight.Bold, Foreground = FieldLab.Title };
    private readonly TextBlock _metaText = new() { FontSize = 12, Foreground = FieldLab.Mint, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _summaryText = new() { FontSize = 13, Foreground = FieldLab.Title, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _rpnTrickText = new() { FontSize = 12, Foreground = FieldLab.Hint, TextWrapping = TextWrapping.Wrap };
    private readonly RpnCodeEditor _codeView = new() { Name = "HallOfFameCodeView", IsReadOnly = true, MinHeight = 130 };
    private readonly TextBlock _statusText = new() { FontSize = 12, Foreground = FieldLab.Mint };
    private readonly Button _releaseButton = new() { Name = "ReleaseBestiaryBotButton", Content = "Release into pond" };
    private readonly Button _exportCardButton = new() { Name = "ExportBestiaryCardButton", Content = "Export gene card" };

    private readonly IReadOnlyList<HallOfFameSpecimen> _specimens;
    private HallOfFameSpecimen _selected = HallOfFameCatalog.Specimens[0];
    private string _selectedDna = string.Empty;

    public HallOfFameWindow(SimulationSession? session, Action<HallOfFameSpecimen, string>? onExportGeneCard = null,
        IReadOnlyList<HallOfFameSpecimen>? winners = null)
    {
        _session = session;
        _onExportGeneCard = onExportGeneCard;

        Width = 960;
        Height = 680;
        MinWidth = 760;
        MinHeight = 540;

        _specimens = winners is { Count: > 0 } ? [.. winners, .. HallOfFameCatalog.Specimens] : HallOfFameCatalog.Specimens;
        _specimenList.ItemsSource = _specimens
            .Select(s => s.FounderEnergy.HasValue ? $"★  {s.Name}" : s.Name)
            .ToArray();
        _specimenList.SelectionChanged += (_, _) => SelectSpecimen(_specimenList.SelectedIndex);

        _releaseButton.Background = FieldLab.Mint;
        _releaseButton.BorderBrush = FieldLab.Edge;
        _releaseButton.Foreground = FieldLab.Water;
        _releaseButton.FontWeight = FontWeight.SemiBold;
        _releaseButton.IsEnabled = _session is not null;
        _releaseButton.Click += async (_, _) => await ReleaseSelectedAsync();

        _exportCardButton.Background = FieldLab.Jade;
        _exportCardButton.BorderBrush = FieldLab.Edge;
        _exportCardButton.Foreground = Brushes.White;
        _exportCardButton.IsVisible = _onExportGeneCard is not null;
        _exportCardButton.Click += (_, _) => _onExportGeneCard?.Invoke(_selected, _selectedDna);

        var header = FieldLab.Header(this, "Bestiary",
            "Explore a champion’s DNA, release its strain in your pond, or save it as a gene card.");

        var sidebar = new Border
        {
            Background = FieldLab.Paper,
            BorderBrush = FieldLab.Edge,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(8),
            Child = _specimenList,
        };

        var trickCard = new Border
        {
            Background = FieldLab.Paper,
            BorderBrush = FieldLab.Edge,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12, 10),
            Child = new StackPanel
            {
                Spacing = 4,
                Children =
                {
                    new TextBlock
                    {
                        Text = "HOW IT LIVES",
                        FontSize = 11,
                        FontWeight = FontWeight.SemiBold,
                        LetterSpacing = 1.0,
                        Foreground = FieldLab.Mint,
                    },
                    _rpnTrickText,
                },
            },
        };

        var actionRow = new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            ItemSpacing = 10, LineSpacing = 6,
            Children = { _releaseButton, _exportCardButton, _statusText },
        };
        _statusText.VerticalAlignment = VerticalAlignment.Center;

        var detailGrid = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,Auto,Auto,*,Auto"),
            RowSpacing = 10,
        };
        var titleBlock = new StackPanel { Spacing = 2, Children = { _nameText, _metaText } };
        detailGrid.Children.Add(titleBlock);
        Grid.SetRow(_summaryText, 1);
        detailGrid.Children.Add(_summaryText);
        Grid.SetRow(trickCard, 2);
        detailGrid.Children.Add(trickCard);
        Grid.SetRow(_codeView, 3);
        detailGrid.Children.Add(_codeView);
        Grid.SetRow(actionRow, 4);
        detailGrid.Children.Add(actionRow);

        Grid.SetColumn(detailGrid, 1);
        var mainGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("260,*"),
            ColumnSpacing = 14,
            Margin = new Thickness(14),
            Children = { sidebar, detailGrid },
        };
        Grid.SetRow(mainGrid, 1);

        Content = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,*"),
            Children = { header, mainGrid },
        };

        _specimenList.SelectedIndex = 0;
    }

    private void SelectSpecimen(int index)
    {
        if (index < 0 || index >= _specimens.Count) return;
        _selected = _specimens[index];
        _selectedDna = HallOfFameCatalog.ResolveDna(_selected);
        var analysis = DnaStaticAnalyzer.Analyze(_selectedDna);
        _nameText.Text = _selected.Name;
        _metaText.Text = $"{_selected.Archetype}   ·   {_selected.Division}   ·   by {_selected.Author}   ·   {analysis.BasePairs} bp   ·   {analysis.Genes.Count} genes";
        _summaryText.Text = _selected.Summary;
        _rpnTrickText.Text = _selected.RpnTrickExplanation.Replace("`", "");
        _codeView.Text = _selectedDna;
        _statusText.Text = string.Empty;
    }

    private async Task ReleaseSelectedAsync()
    {
        if (_session is null) return;
        try
        {
            _releaseButton.IsEnabled = _specimenList.IsEnabled = false;
            var snapshot = _session.LatestSnapshot;
            var name = FounderPlacement.AvailableName(snapshot, _selected.Name);
            var winner = _selected.FounderEnergy.HasValue;
            var import = new SpeciesImport(name, _selectedDna, _selected.IsVegetable, _selected.AccentArgb,
                winner ? 1 : _selected.IsVegetable ? 8 : 5, _selected.ReleaseEnergy,
                !winner && _selected.IsVegetable ? 6 : 0, !winner && _selected.IsVegetable, winner ? 1f : .01f);
            if (winner) import = import with { Placement = FounderPlacement.Find(snapshot), MutationProfile = MutationProfileUpdate.Default };
            await _session.ImportSpeciesAsync(import);
            Close();
        }
        catch (Exception ex)
        {
            _statusText.Text = $"Release failed: {ex.Message}";
        }
        finally
        {
            _releaseButton.IsEnabled = _specimenList.IsEnabled = true;
        }
    }
}
