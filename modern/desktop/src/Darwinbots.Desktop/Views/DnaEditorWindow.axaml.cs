using Avalonia.Controls;
using Avalonia.Interactivity;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.Services;

namespace Darwinbots.Desktop.Views;

public sealed partial class DnaEditorWindow : Window
{
    private SimulationSession _session = null!;
    private OrganismSnapshot _organism = null!;
    private readonly IDesktopStorageService _storage;
    private MutationProfileUpdate? _mutationProfile;
    internal bool ReturnAfterEdit { get; init; }
    internal OrganismKey? EditedCell { get; private set; }
    private bool _editing;
    private string Draft => Pages.SelectedIndex == 1 ? RpnIde.Text : Editor.Text ?? string.Empty;

    public DnaEditorWindow() : this(AvaloniaDesktopStorageService.Instance)
    {
    }

    private DnaEditorWindow(IDesktopStorageService storage)
    {
        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        InitializeComponent();
        SaveBotButton.IsEnabled = ApplyCloneButton.IsEnabled = ApplyDnaButton.IsEnabled = false;
        Editor.TextChanged += (_, _) =>
        {
            if (RpnIde.Text != (Editor.Text ?? string.Empty))
                RpnIde.Text = Editor.Text ?? string.Empty;
        };
        RpnIde.TextChanged += (_, _) =>
        {
            if ((Editor.Text ?? string.Empty) != RpnIde.Text)
                Editor.Text = RpnIde.Text;
        };
    }

    public DnaEditorWindow(SimulationSession session, OrganismSnapshot organism) :
        this(session, organism, AvaloniaDesktopStorageService.Instance)
    {
    }

    public DnaEditorWindow(
        SimulationSession session,
        OrganismSnapshot organism,
        IDesktopStorageService storage) : this(storage)
    {
        _session = session;
        _organism = organism;
        var snapshot = session.LatestSnapshot;
        var species = organism.Species < snapshot.Species.Count ? snapshot.Species[(int)organism.Species].Name : "Cell";
        Identity.Text = $"Edit DNA   ·   {species}   #{organism.Slot + 1}";
        Opened += LoadDna;
    }

    private async void LoadDna(object? sender, EventArgs e)
    {
        try
        {
            if (ReturnAfterEdit) Pages.SelectedIndex = 1;
            Pages.IsEnabled = false;
            Status.Text = "Reading DNA…";
            var file = await _session.ExportRobotFileAsync(_organism.Slot, _organism.Generation);
            _mutationProfile = file.MutationProfile
                ?? throw new InvalidDataException("Engine returned no mutation profile.");
            var source = ReturnAfterEdit ? DnaStaticAnalyzer.FormatForSplicing(file.Dna) : file.Dna;
            Editor.Text = RpnIde.Text = source;
            var count = DnaStaticAnalyzer.ParseGenes(source).Count;
            Status.Text = count == 1 ? "1 gene loaded" : $"{count} genes loaded";
            Pages.IsEnabled = SaveBotButton.IsEnabled = ApplyCloneButton.IsEnabled = ApplyDnaButton.IsEnabled = true;
        }
        catch (Exception error) { Status.Text = error.Message; }
    }

    private void Back_Click(object? sender, RoutedEventArgs e) => Close();

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (_editing && ReturnAfterEdit) e.Cancel = true;
        base.OnClosing(e);
    }

    private async void Apply_Click(object? sender, RoutedEventArgs e) => await ApplyEditAsync(clone: false);
    private async void Clone_Click(object? sender, RoutedEventArgs e) => await ApplyEditAsync(clone: true);

    private async Task ApplyEditAsync(bool clone)
    {
        if (_editing && ReturnAfterEdit) return;
        var dna = Draft;
        if (string.IsNullOrWhiteSpace(dna))
        {
            Status.Text = "Your DNA is empty. Add a gene first.";
            return;
        }
        try
        {
            _editing = true;
            if (ReturnAfterEdit) Pages.IsEnabled = ApplyDnaButton.IsEnabled = ApplyCloneButton.IsEnabled = false;
            if (clone)
            {
                var bounds = _session.LatestSnapshot.WorldSize;
                var offset = Math.Max(24f, _organism.Radius * 2.2f);
                var x = _organism.Position[0];
                var position = new[] { Math.Clamp(x + (x > bounds[0] / 2 ? -offset : offset), 0, bounds[0]), _organism.Position[1] };
                EditedCell = await _session.CloneWithDnaAsync(_organism.Slot, _organism.Generation, position, dna);
                Status.Text = "Clone released. The original is unchanged.";
            }
            else
            {
                await _session.ReplaceDnaAsync(_organism.Slot, _organism.Generation, dna);
                EditedCell = new(_organism.Slot, _organism.Generation);
                Status.Text = "DNA applied to the selected cell.";
            }
        }
        catch (Exception error) { Status.Text = error.Message; }
        finally
        {
            _editing = false;
            if (ReturnAfterEdit) Pages.IsEnabled = ApplyDnaButton.IsEnabled = ApplyCloneButton.IsEnabled = true;
        }
        if (ReturnAfterEdit && EditedCell is not null) Close();
    }

    private async void Save_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (_mutationProfile is null)
                throw new InvalidOperationException("Load robot DNA and mutation settings before exporting.");
            Status.Text = await _storage.SaveDnaAsync(
                this,
                $"bot-{_organism.Slot}-{_organism.Generation}.txt",
                Draft,
                _mutationProfile) ? "BOT EXPORTED" : "EXPORT CANCELLED";
        }
        catch (Exception error) { Status.Text = $"EXPORT FAILED · {error.Message}"; }
    }
}
