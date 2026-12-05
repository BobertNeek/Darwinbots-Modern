using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Darwinbots.Desktop.Controls;
using Darwinbots.Desktop.Core;

namespace Darwinbots.Desktop.Views;

internal sealed class RetinalInspectorWindow : Window
{
    private const int GenesPerPage = 18;
    private const int ResourceScale = 32_000;
    private readonly Func<RetinalInspectionSample?> _read;
    private readonly Action<bool, bool> _setInspection;
    private readonly Func<int?> _readWasteThreshold;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(125) };
    private readonly TextBlock _subject = new() { Name = "RetinalSubject", TextWrapping = TextWrapping.Wrap };
    private readonly CheckBox _track = new() { Name = "TrackRetinalCell", Content = "Track cell", IsChecked = true };
    private readonly TextBlock _eyeDetail = new() { Name = "RetinalEyeReading", TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _geneSummary = new() { Name = "RetinalGeneStatus", TextWrapping = TextWrapping.Wrap };
    private readonly RetinalConeDiagram _diagram = new() { Name = "RetinalConeDiagram", Height = 120, IsHitTestVisible = false };
    private readonly UniformGrid _eyeGrid = new() { Columns = 3 };
    private readonly UniformGrid _geneGrid = new() { Columns = 2 };
    private readonly RadioButton[] _eyes = new RadioButton[9];
    private readonly TextBlock[] _genes = new TextBlock[GenesPerPage];
    private readonly Button _previousPage = new() { Content = "Previous genes", IsEnabled = false };
    private readonly Button _nextPage = new() { Content = "Next genes", IsEnabled = false };
    private readonly StackPanel _pages = new() { Orientation = Orientation.Horizontal, Spacing = 6 };
    private readonly TextBlock _wasteWarning = new()
    {
        Name = "RetinalWasteWarning", TextWrapping = TextWrapping.Wrap,
        Foreground = new SolidColorBrush(Color.FromUInt32(0xffa56a23)), IsVisible = false,
    };
    private readonly StackPanel _resources = new() { Name = "RetinalResourceRows", Spacing = 8, Margin = new Thickness(12) };
    private readonly List<(string Name, ProgressBar Bar, TextBlock Value, Func<OrganismSnapshot, long> Read)> _resourceRows = [];
    private RetinalInspectionSample? _sample;
    private int? _wasteThreshold;
    private bool _shown;
    private int _eye = -1;
    private int _genePage;

    public RetinalInspectorWindow(Func<RetinalInspectionSample?> read, Action<bool, bool> setInspection,
        Func<int?> readWasteThreshold)
    {
        _read = read;
        _setInspection = setInspection;
        _readWasteThreshold = readWasteThreshold;
        Title = "Eyes and genes";
        Width = 414;
        Height = 490;
        MinWidth = 320;
        MinHeight = 325;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        for (var i = 0; i < _eyes.Length; i++)
        {
            var eyeIndex = i;
            var button = new RadioButton { Name = $"RetinalEye{i + 1}", GroupName = "RetinalEye",
                Padding = new Thickness(3, 1), MinHeight = 23, HorizontalAlignment = HorizontalAlignment.Left };
            button.Click += (_, _) =>
            {
                if (_sample?.Vision is null) return;
                _eye = eyeIndex;
                RefreshEyes();
            };
            _eyes[i] = button;
            _eyeGrid.Children.Add(button);
        }
        for (var i = 0; i < _genes.Length; i++)
        {
            var gene = new TextBlock { Name = $"RetinalGeneRow{i + 1}", TextWrapping = TextWrapping.Wrap };
            _genes[i] = gene;
            _geneGrid.Children.Add(gene);
        }
        _previousPage.Click += (_, _) => { _genePage--; RefreshGenes(); };
        _nextPage.Click += (_, _) => { _genePage++; RefreshGenes(); };
        _pages.Children.Add(_previousPage);
        _pages.Children.Add(_nextPage);

        var eyesAndGenes = new StackPanel { Spacing = 6, Margin = new Thickness(12), Children =
        {
            TitleLine("Nine eyes"),
            _diagram,
            _eyeGrid,
            _eyeDetail,
            TitleLine("Active genes"),
            _geneSummary,
            _geneGrid,
            _pages,
        } };
        _resources.Children.Add(new TextBlock { Text = "Bar scale 0–32,000", TextWrapping = TextWrapping.Wrap });
        AddResource("Energy", bot => bot.Energy);
        AddResource("Body", bot => bot.Body);
        AddResource("Shell", bot => bot.Shell);
        AddResource("Slime", bot => bot.Slime);
        AddResource("Venom", bot => bot.Venom);
        AddResource("Poison", bot => bot.Poison);
        AddResource("Waste", TotalWaste);
        _resources.Children.Add(_wasteWarning);

        var tabs = new TabControl { Name = "RetinalTabs", Items =
        {
            new TabItem { Header = "Eyes and genes", FontSize = 14, Content = new ScrollViewer { Content = eyesAndGenes } },
            new TabItem { Header = "Resources", FontSize = 14, Content = new ScrollViewer { Content = _resources } },
        } };
        tabs.SelectedIndex = 0;
        var heading = new StackPanel { Margin = new Thickness(12, 10, 12, 4), Children = { _subject, _track } };
        var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), Children = { heading, tabs } };
        Grid.SetRow(tabs, 1);
        Content = layout;
        _track.IsCheckedChanged += (_, _) => UpdateInspection();
        _timer.Tick += (_, _) => RefreshReading();
        PropertyChanged += (_, change) =>
        {
            if (change.Property != IsVisibleProperty) return;
            UpdateInspection();
            if (IsVisible) { RefreshReading(); _timer.Start(); }
            else { _timer.Stop(); _sample = null; _shown = false; }
        };
        Closed += (_, _) =>
        {
            _timer.Stop();
            _setInspection(false, false);
        };

        static TextBlock TitleLine(string text) => new() { Text = text, FontWeight = FontWeight.Bold, FontSize = 15 };
    }

    private void UpdateInspection() => _setInspection(IsVisible, _track.IsChecked == true);

    internal void RefreshReading()
    {
        var incoming = _read();
        var previous = _sample;
        var threshold = _readWasteThreshold();
        if (_shown && threshold == _wasteThreshold && (incoming is null && previous is null
            || incoming is { } a && previous is { } b && a.Tick == b.Tick
            && a.NativeCycle == b.NativeCycle && ReferenceEquals(a.Actor, b.Actor))) return;

        _shown = true;
        _sample = incoming;
        _wasteThreshold = threshold;
        if (incoming is not { } sample || previous is not { } cached
            || sample.Actor.Slot != cached.Actor.Slot || sample.Actor.Generation != cached.Actor.Generation
            || sample.Actor.SimulationId != cached.Actor.SimulationId || sample.Actor.UniqueId != cached.Actor.UniqueId
            || sample.Tick < cached.Tick || sample.NativeCycle < cached.NativeCycle)
        {
            _eye = -1;
            _genePage = 0;
        }
        SetText(_subject, incoming is { } live
            ? $"Cell {live.Actor.Slot}:{live.Actor.Generation} · Shown tick {live.Tick:N0}"
            : "Click a live cell in the pond to inspect it.");
        RefreshEyes();
        RefreshGenes();
        RefreshResources(incoming?.Actor, threshold);
    }

    private void RefreshEyes()
    {
        var unavailable = _sample?.Actor switch
        {
            { NativeCanSee: false } => "Vision is disabled for this cell. Previous eye readings are hidden.",
            { NativeCanExecuteDna: false } => "DNA execution is disabled, so this cell's eyes do not update.",
            _ => null,
        };
        var vision = _sample?.VisibleVision;
        _diagram.IsVisible = _eyeGrid.IsVisible = vision is not null;
        if (vision is null)
        {
            _diagram.SetVision(null, -1);
            foreach (var button in _eyes)
            {
                button.IsChecked = false;
                button.Content = string.Empty;
                AutomationProperties.SetName(button, string.Empty);
            }
            SetText(_eyeDetail, unavailable ?? (_sample is null ? string.Empty : "No eye data was published for this cell."));
            return;
        }

        var inspect = _eye < 0 ? vision.FocusEye : _eye;
        _diagram.SetVision(vision, inspect);
        for (var i = 0; i < _eyes.Length; i++)
        {
            var isFocus = i == vision.FocusEye;
            var value = vision.Eyes[i].Value;
            var label = $"{i + 1}: {value}{(isFocus ? " •" : "")}";
            var button = _eyes[i];
            if (!Equals(button.Content, label))
            {
                button.Content = label;
                AutomationProperties.SetName(button, $"Eye {i + 1}, reading {value}{(isFocus ? ", bot's focus eye" : "")}");
            }
            if (button.IsChecked != (i == inspect)) button.IsChecked = i == inspect;
        }

        var eye = vision.Eyes[inspect];
        const double degrees = 180 / Math.PI;
        var status = _sample?.Actor is { NativeCanSee: true, NativeCanExecuteDna: true }
            ? string.Empty : "\nThe engine did not publish the full vision status; readings may be retained.";
        SetText(_eyeDetail, $"Eye {inspect + 1} · signal {eye.Value} · range {eye.Range:0.##} sim units · bearing {eye.CenterRadians * degrees:0.#}° · width {eye.HalfWidthRadians * 2 * degrees:0.#}°\nBot focuses with eye {vision.FocusEye + 1}.{status}");
    }

    private void AddResource(string name, Func<OrganismSnapshot, long> read)
    {
        var label = new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center };
        var bar = new ProgressBar
        {
            Maximum = ResourceScale, Height = 6, MinHeight = 0, VerticalAlignment = VerticalAlignment.Center,
            Foreground = new SolidColorBrush(Color.FromUInt32(0xff508e66)),
        };
        var value = new TextBlock
        {
            Name = $"RetinalResource{name}", TextAlignment = TextAlignment.Right, MinWidth = 56,
        };
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("60,*,Auto"), ColumnSpacing = 8,
            Children = { label, bar, value } };
        Grid.SetColumn(bar, 1);
        Grid.SetColumn(value, 2);
        _resourceRows.Add((name, bar, value, read));
        _resources.Children.Add(row);
    }

    private void RefreshResources(OrganismSnapshot? actor, int? threshold)
    {
        _resources.IsVisible = actor is not null;
        if (actor is null) return;
        foreach (var (name, bar, value, read) in _resourceRows)
        {
            var amount = read(actor);
            bar.Value = Math.Clamp(amount, 0, ResourceScale);
            var text = amount.ToString("N0");
            if (value.Text == text) continue;
            value.Text = text;
            AutomationProperties.SetName(value, name == "Waste" ? $"Total waste {text}" : $"{name} {text}");
        }
        // The engine rounds excess waste divided by four to an even integer.
        // The resource snapshot reports whole units after the waste phase.
        var risk = actor.NativeCanExecuteDna == true && threshold is > 0 && TotalWaste(actor) > (long)threshold.Value + 2;
        _wasteWarning.IsVisible = risk;
        SetText(_wasteWarning, risk ? $"Alzheimer’s risk · Total waste exceeds the pond threshold of {threshold:N0}." : string.Empty);
    }

    private static long TotalWaste(OrganismSnapshot bot) =>
        Math.Max(0L, bot.Waste) + Math.Max(0L, bot.PermanentWaste);

    private void RefreshGenes()
    {
        var flags = _sample?.CurrentGenes?.Activations;
        var count = flags is null ? 0 : flags.Length - 1;
        _genePage = Math.Clamp(_genePage, 0, Math.Max(0, (count - 1) / GenesPerPage));
        var first = _genePage * GenesPerPage;
        var visible = Math.Min(GenesPerPage, count - first);
        _pages.IsVisible = count > GenesPerPage;
        _previousPage.IsEnabled = _genePage > 0;
        _nextPage.IsEnabled = first + visible < count;
        _geneGrid.IsVisible = visible > 0;
        var dnaDisabled = _sample?.Actor.NativeCanExecuteDna == false;
        SetText(_geneSummary, count > 0
            ? (dnaDisabled ? "DNA is now disabled. Activity was recorded earlier in this tick." : "Recorded by the bot's DNA interpreter.")
                + $" Genes {first + 1}–{first + visible} of {count}."
            : _sample is null ? string.Empty : dnaDisabled
                ? "DNA execution is disabled. No gene activity sample for this tick."
                : "No gene activity sample for this tick.");
        for (var i = 0; i < _genes.Length; i++)
        {
            var row = _genes[i];
            row.IsVisible = i < visible;
            if (!row.IsVisible) { SetText(row, string.Empty); continue; }
            // The one-based VM bitmap uses slot zero as a sentinel.
            var number = first + i + 1;
            var active = flags![number];
            row.FontWeight = active ? FontWeight.Bold : FontWeight.Normal;
            SetText(row, active ? $"Gene {number} · Active" : $"Gene {number} · Off");
        }
    }

    private static void SetText(TextBlock block, string text)
    {
        if (block.Text == text) return;
        block.Text = text;
        AutomationProperties.SetName(block, text);
    }
}
