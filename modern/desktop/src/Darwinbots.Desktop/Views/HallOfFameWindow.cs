using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Darwinbots.Desktop.Controls;
using Darwinbots.Desktop.Core;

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
    private readonly TextBlock _nameText = new() { FontSize = 22, FontWeight = FontWeight.Bold, Foreground = new SolidColorBrush(Color.Parse("#F1F5F7")) };
    private readonly TextBlock _metaText = new() { FontSize = 12, Foreground = new SolidColorBrush(Color.Parse("#7ED0C1")) };
    private readonly TextBlock _summaryText = new() { FontSize = 13, Foreground = new SolidColorBrush(Color.Parse("#E6EEF2")), TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _rpnTrickText = new() { FontSize = 12, Foreground = new SolidColorBrush(Color.Parse("#D5E0E6")), TextWrapping = TextWrapping.Wrap };
    private readonly RpnCodeEditor _codeView = new() { Name = "HallOfFameCodeView", IsReadOnly = true, MinHeight = 220 };
    private readonly TextBlock _statusText = new() { FontSize = 12, Foreground = new SolidColorBrush(Color.Parse("#8AD4A8")) };
    private readonly Button _releaseButton = new() { Name = "ReleaseBestiaryBotButton", Content = "Release into Pond" };
    private readonly Button _exportCardButton = new() { Name = "ExportBestiaryCardButton", Content = "Export PNG Gene Card" };

    private HallOfFameSpecimen _selected = HallOfFameCatalog.Specimens[0];
    private string _selectedDna = string.Empty;

    public HallOfFameWindow(SimulationSession? session, Action<HallOfFameSpecimen, string>? onExportGeneCard = null)
    {
        _session = session;
        _onExportGeneCard = onExportGeneCard;

        Title = "Hall of Fame · Classic Darwinbots Bestiary";
        Width = 960;
        Height = 680;
        MinWidth = 760;
        MinHeight = 540;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.Parse("#2C343A"));
        Foreground = new SolidColorBrush(Color.Parse("#F1F5F7"));

        _specimenList.ItemsSource = HallOfFameCatalog.Specimens
            .Select(s => $"{s.Name}  [{s.Division}]")
            .ToArray();
        _specimenList.SelectionChanged += (_, _) => SelectSpecimen(_specimenList.SelectedIndex);

        _releaseButton.Background = new SolidColorBrush(Color.Parse("#3F8E67"));
        _releaseButton.BorderBrush = new SolidColorBrush(Color.Parse("#6CC093"));
        _releaseButton.Foreground = Brushes.White;
        _releaseButton.FontWeight = FontWeight.SemiBold;
        _releaseButton.IsEnabled = _session is not null;
        _releaseButton.Click += async (_, _) => await ReleaseSelectedAsync();

        _exportCardButton.Background = new SolidColorBrush(Color.Parse("#3F4C56"));
        _exportCardButton.BorderBrush = new SolidColorBrush(Color.Parse("#5F7280"));
        _exportCardButton.Foreground = Brushes.White;
        _exportCardButton.IsVisible = _onExportGeneCard is not null;
        _exportCardButton.Click += (_, _) => _onExportGeneCard?.Invoke(_selected, _selectedDna);

        var header = new Border
        {
            Background = new SolidColorBrush(Color.Parse("#343D44")),
            BorderBrush = new SolidColorBrush(Color.Parse("#566570")),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(16, 12),
            Child = new StackPanel
            {
                Spacing = 3,
                Children =
                {
                    new TextBlock
                    {
                        Text = "HALL OF FAME · HISTORICAL SPECIMEN BESTIARY",
                        FontSize = 17,
                        FontWeight = FontWeight.Bold,
                        LetterSpacing = 1.0,
                        Foreground = new SolidColorBrush(Color.Parse("#E4B96E")),
                    },
                    new TextBlock
                    {
                        Text = "Study legendary Darwinbots 2 champions, inspect their RPN techniques in plain English, or release them directly into your pond.",
                        FontSize = 12,
                        Foreground = new SolidColorBrush(Color.Parse("#BCC8D0")),
                    },
                },
            },
        };

        var sidebar = new Border
        {
            Background = new SolidColorBrush(Color.Parse("#343D44")),
            BorderBrush = new SolidColorBrush(Color.Parse("#566570")),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(8),
            Child = _specimenList,
        };

        var trickCard = new Border
        {
            Background = new SolidColorBrush(Color.Parse("#37434B")),
            BorderBrush = new SolidColorBrush(Color.Parse("#566875")),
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
                        Text = "HOW ITS RPN TRICKS WORK",
                        FontSize = 11,
                        FontWeight = FontWeight.SemiBold,
                        LetterSpacing = 1.0,
                        Foreground = new SolidColorBrush(Color.Parse("#7ED0C1")),
                    },
                    _rpnTrickText,
                },
            },
        };

        var actionRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 10,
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
        if (index < 0 || index >= HallOfFameCatalog.Specimens.Count) return;
        _selected = HallOfFameCatalog.Specimens[index];
        _selectedDna = HallOfFameCatalog.ResolveDna(_selected);
        var analysis = DnaStaticAnalyzer.Analyze(_selectedDna);
        _nameText.Text = _selected.Name;
        _metaText.Text = $"{_selected.Archetype} · Division: {_selected.Division} · Author: {_selected.Author} · {analysis.BasePairs} bp · {analysis.Genes.Count} genes";
        _summaryText.Text = _selected.Summary;
        _rpnTrickText.Text = _selected.RpnTrickExplanation;
        _codeView.Text = _selectedDna;
        _statusText.Text = string.Empty;
    }

    private async Task ReleaseSelectedAsync()
    {
        if (_session is null) return;
        try
        {
            _releaseButton.IsEnabled = false;
            var import = new SpeciesImport(
                _selected.Name,
                _selectedDna,
                _selected.IsVegetable,
                _selected.AccentArgb,
                _selected.IsVegetable ? 8 : 5,
                _selected.IsVegetable ? 7_000 : 5_000,
                _selected.IsVegetable ? 6 : 0,
                _selected.IsVegetable,
                0.01f);
            await _session.ImportSpeciesAsync(import);
            _statusText.Text = $"Released {_selected.Name} into the live pond!";
        }
        catch (Exception ex)
        {
            _statusText.Text = $"Release failed: {ex.Message}";
        }
        finally
        {
            _releaseButton.IsEnabled = true;
        }
    }
}
