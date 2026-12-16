using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Darwinbots.Desktop.Controls;
using Darwinbots.Desktop.Core;

namespace Darwinbots.Desktop.Views;

/// <summary>
/// Phase 3.2: In-Pond Selective Breeder Gene Splicer.
/// Pick Bot A and Bot B directly from living organisms in the pond, inspect their gene blocks
/// side-by-side, splice any gene from A into B, and release the Hybrid Strain into the pond.
/// </summary>
public sealed class GeneSplicerWindow : Window
{
    private readonly SimulationSession _session;
    private readonly List<OrganismSnapshot> _living;
    private readonly ComboBox _botASelector = new() { Name = "SplicerBotASelector", HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ComboBox _botBSelector = new() { Name = "SplicerBotBSelector", HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ListBox _genesAList = new() { Name = "SplicerGenesAList", MaxHeight = 150 };
    private readonly ListBox _genesBList = new() { Name = "SplicerGenesBList", MaxHeight = 150 };
    private readonly TextBox _hybridName = new() { Name = "SplicerHybridName", Text = "Hybrid Strain", MaxLength = 36 };
    private readonly RpnCodeEditor _hybridEditor = new() { Name = "SplicerHybridEditor", MinHeight = 200 };
    private readonly TextBlock _status = new() { Name = "SplicerStatus", Foreground = FieldLab.Hint, FontSize = 12 };
    private readonly Button _spliceButton = new() { Name = "SpliceGeneButton", Content = "Add donor gene" };
    private readonly Button _resetButton = new() { Name = "ResetHybridButton", Content = "Reset hybrid" };
    private readonly Button _releaseButton = new() { Name = "ReleaseHybridButton", Content = "Release hybrid" };

    private IReadOnlyList<DnaGeneBlock> _genesA = [];
    private IReadOnlyList<DnaGeneBlock> _genesB = [];
    private string _botBDna = string.Empty;
    private int _splicedCount;

    public GeneSplicerWindow(SimulationSession session, OrganismKey? initialBotA = null)
    {
        _session = session;
        var snapshot = session.LatestSnapshot;
        _living = snapshot.Organisms
            .Where(o => o.Exists && !o.IsCorpse && !o.IsHidden)
            .OrderByDescending(o => initialBotA is { } key && key == new OrganismKey(o.Slot, o.Generation))
            .ThenBy(o => o.Vegetable)
            .ThenByDescending(o => o.Energy)
            .ToList();

        Width = 920;
        Height = 720;
        MinWidth = 760;
        MinHeight = 580;

        var labels = _living.Select(o =>
        {
            var species = o.Species < snapshot.Species.Count ? snapshot.Species[(int)o.Species].Name : $"Species {o.Species}";
            return $"{species}  ·  Cell {o.UniqueId}  ·  {o.Energy:N0} E  ·  {o.GeneCount} genes";
        }).ToArray();

        _botASelector.ItemsSource = labels;
        _botBSelector.ItemsSource = labels;
        _botASelector.SelectionChanged += async (_, _) => await LoadBotAAsync();
        _botBSelector.SelectionChanged += async (_, _) => await LoadBotBAsync();

        _spliceButton.Background = FieldLab.Jade;
        _spliceButton.Foreground = Brushes.White;
        _spliceButton.FontWeight = FontWeight.SemiBold;
        _spliceButton.Click += (_, _) => SpliceSelectedGene();

        _resetButton.Click += (_, _) => ResetHybrid();

        _releaseButton.Background = FieldLab.Mint;
        _releaseButton.Foreground = FieldLab.Water;
        _releaseButton.FontWeight = FontWeight.SemiBold;
        _releaseButton.Click += async (_, _) => await ReleaseHybridAsync();

        var header = FieldLab.Header(this, "Gene splicer",
            "Pick a donor gene to add to the recipient’s DNA. You can edit the hybrid before releasing it.");

        var panelA = BuildBotPanel("DONOR", "#92EAB5", _botASelector, _genesAList);
        var panelB = BuildBotPanel("RECIPIENT", "#EDC47B", _botBSelector, _genesBList);
        Grid.SetColumn(panelB, 1);

        var splitGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,*"),
            ColumnSpacing = 12,
            Children = { panelA, panelB },
        };

        var actionBar = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 10,
            Margin = new Thickness(0, 4, 0, 4),
            Children =
            {
                _spliceButton,
                _resetButton,
                new TextBlock { Text = "Hybrid name", VerticalAlignment = VerticalAlignment.Center, Foreground = FieldLab.Hint },
                _hybridName,
            },
        };
        _hybridName.Width = 220;

        var body = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,Auto,*"),
            RowSpacing = 8,
            Margin = new Thickness(14),
            Children = { splitGrid },
        };
        Grid.SetRow(actionBar, 1);
        Grid.SetRow(_hybridEditor, 2);
        body.Children.Add(actionBar);
        body.Children.Add(_hybridEditor);
        Grid.SetRow(body, 1);

        var footerGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            ColumnSpacing = 12,
            Children = { _status, _releaseButton },
        };
        Grid.SetColumn(_releaseButton, 1);
        _status.VerticalAlignment = VerticalAlignment.Center;

        var footer = new Border
        {
            Background = FieldLab.Paper,
            BorderBrush = FieldLab.Edge,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(14, 10),
            Child = footerGrid,
        };
        Grid.SetRow(footer, 2);

        Content = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,*,Auto"),
            Children = { header, body, footer },
        };

        if (_living.Count > 0)
        {
            var indexA = initialBotA is { } key
                ? _living.FindIndex(o => o.Slot == key.Slot && o.Generation == key.Generation)
                : 0;
            if (indexA < 0) indexA = 0;
            var indexB = _living.FindIndex(o => o.Species != _living[indexA].Species);
            if (indexB < 0) indexB = _living.Count > 1 ? (indexA + 1) % _living.Count : indexA;
            _botASelector.SelectedIndex = indexA;
            _botBSelector.SelectedIndex = indexB;
        }
        else
        {
            _status.Text = "Release a cell in the pond before splicing.";
            _spliceButton.IsEnabled = false;
            _releaseButton.IsEnabled = false;
        }
    }

    private static Border BuildBotPanel(string title, string accentHex, ComboBox selector, ListBox geneList)
    {
        return new Border
        {
            Background = FieldLab.Water,
            BorderBrush = FieldLab.Edge,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10),
            Child = new StackPanel
            {
                Spacing = 6,
                Children =
                {
                    new TextBlock
                    {
                        Text = title,
                        FontSize = 11,
                        FontWeight = FontWeight.Bold,
                        LetterSpacing = 1.0,
                        Foreground = new SolidColorBrush(Color.Parse(accentHex)),
                    },
                    selector,
                    geneList,
                },
            },
        };
    }

    private async Task LoadBotAAsync()
    {
        if (_botASelector.SelectedIndex < 0 || _botASelector.SelectedIndex >= _living.Count) return;
        var slot = _botASelector.SelectedIndex;
        var bot = _living[slot];
        _genesA = [];
        _genesAList.ItemsSource = null;
        _spliceButton.IsEnabled = false;
        try
        {
            var dna = await _session.ExportDnaAsync(bot.Slot, bot.Generation);
            if (slot != _botASelector.SelectedIndex) return;
            _genesA = DnaStaticAnalyzer.ParseGenes(dna);
            _spliceButton.IsEnabled = _genesA.Count > 0 && _botBDna.Length > 0;
            _genesAList.ItemsSource = _genesA.Select(g => $"{g.Index}  ·  {g.Title.Replace($"Gene {g.Index}: ", "")}").ToArray();
            if (_genesA.Count > 0) _genesAList.SelectedIndex = 0;
            _status.Text = $"Donor ready  ·  {_genesA.Count} genes";
        }
        catch (Exception ex)
        {
            _status.Text = $"Couldn’t read the donor’s DNA. {ex.Message}";
        }
    }

    private async Task LoadBotBAsync()
    {
        if (_botBSelector.SelectedIndex < 0 || _botBSelector.SelectedIndex >= _living.Count) return;
        var slot = _botBSelector.SelectedIndex;
        var bot = _living[slot];
        _releaseButton.IsEnabled = _spliceButton.IsEnabled = _resetButton.IsEnabled = false;
        _genesBList.ItemsSource = null;
        _botBDna = _hybridEditor.Text = string.Empty;
        try
        {
            var dna = await _session.ExportDnaAsync(bot.Slot, bot.Generation);
            if (slot != _botBSelector.SelectedIndex) return;
            _botBDna = DnaStaticAnalyzer.FormatForSplicing(dna);
            _spliceButton.IsEnabled = _genesA.Count > 0;
            _releaseButton.IsEnabled = _resetButton.IsEnabled = true;
            _genesB = DnaStaticAnalyzer.ParseGenes(_botBDna);
            _genesBList.ItemsSource = _genesB.Select(g => $"{g.Index}  ·  {g.Title.Replace($"Gene {g.Index}: ", "")}").ToArray();
            _splicedCount = 0;
            _hybridEditor.Text = _botBDna;
            _status.Text = $"Recipient ready  ·  {_genesB.Count} genes";
        }
        catch (Exception ex)
        {
            _status.Text = $"Couldn’t read the recipient’s DNA. {ex.Message}";
        }
    }

    private void SpliceSelectedGene()
    {
        if (_genesAList.SelectedIndex < 0 || _genesAList.SelectedIndex >= _genesA.Count)
        {
            _status.Text = "Select a donor gene first.";
            return;
        }
        var donorGene = _genesA[_genesAList.SelectedIndex];
        var current = string.IsNullOrWhiteSpace(_hybridEditor.Text) ? _botBDna : _hybridEditor.Text;
        _hybridEditor.Text = DnaStaticAnalyzer.SpliceGene(current, donorGene);
        _splicedCount++;
        _status.Text = $"Added {donorGene.Title}  ·  {_splicedCount} added";
    }

    private void ResetHybrid()
    {
        _splicedCount = 0;
        _hybridEditor.Text = _botBDna;
        _status.Text = "Restored the recipient’s original DNA.";
    }

    private async Task ReleaseHybridAsync()
    {
        var dna = _hybridEditor.Text.Trim();
        if (string.IsNullOrWhiteSpace(dna))
        {
            _status.Text = "Hybrid DNA is empty.";
            return;
        }
        var name = string.IsNullOrWhiteSpace(_hybridName.Text) ? "Hybrid Strain" : _hybridName.Text.Trim();
        try
        {
            _releaseButton.IsEnabled = false;
            var vegetable = _botBSelector.SelectedIndex >= 0 && _living[_botBSelector.SelectedIndex].Vegetable;
            var species = new SpeciesImport(name, dna, vegetable, 0xffc084fc, 4, 5_000, 0, false, 0.02f);
            await _session.ImportSpeciesAsync(species);
            _status.Text = $"Released hybrid strain '{name}' into the pond!";
            Close();
        }
        catch (Exception ex)
        {
            _status.Text = $"Release failed: {ex.Message}";
        }
        finally
        {
            _releaseButton.IsEnabled = true;
        }
    }
}
