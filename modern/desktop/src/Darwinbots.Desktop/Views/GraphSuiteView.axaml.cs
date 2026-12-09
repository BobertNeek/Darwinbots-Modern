using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.Controls;

namespace Darwinbots.Desktop.Views;

public sealed partial class GraphSuiteView : UserControl
{
    private GraphSuiteViewModel _viewModel;
    private GraphSeriesViewModel? _displayedSeries;
    private EngineSnapshot _snapshot = EngineSnapshot.Empty;

    public GraphSuiteView() : this(new GraphSuiteViewModel())
    {
    }

    public GraphSuiteView(GraphSuiteViewModel viewModel)
    {
        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        InitializeComponent();
        DataContext = _viewModel;
        RefreshChart();
    }

    public GraphSuiteViewModel ViewModel => _viewModel;
    public event Action<GraphSeriesViewModel>? GraphWindowRequested;
    internal Func<GraphMetric, GraphSeriesViewModel?>? ReopenGraphRequested { get; set; }
    internal Func<Func<Task<bool>>, Task>? ResetAllRequestedAsync { get; set; }
    internal Func<string, Stream> OpenLocalExportStage { get; set; } = CreateLocalExportStage;

    public void SetSnapshot(EngineSnapshot snapshot)
    {
        _snapshot = snapshot ?? throw new ArgumentNullException(nameof(snapshot));
        _viewModel.Update(snapshot);
        RefreshChart();
    }

    private async void OpenGraph_Click(object? sender, RoutedEventArgs e)
    {
        if (_viewModel.SelectedChoice.Action == GraphMenuAction.ResetAllGraphs)
        {
            await ConfirmResetGraphsAsync();
            return;
        }
        if (_viewModel.SelectedChoice.Metric is { } metric && ReopenGraphRequested?.Invoke(metric) is { } existing)
        {
            _displayedSeries = existing;
            RefreshChart();
            return;
        }
        var opened = _viewModel.OpenSelectedGraph();
        if (opened is not null)
        {
            _displayedSeries = opened;
            GraphWindowRequested?.Invoke(opened);
        }
        RefreshChart();
    }

    private async void ResetGraphs_Click(object? sender, RoutedEventArgs e) => await ConfirmResetGraphsAsync();

    private async Task ConfirmResetGraphsAsync()
    {
        if (TopLevel.GetTopLevel(this) is not Window owner) return;
        if (ResetAllRequestedAsync is { } reset) await reset(ConfirmAsync);
        else if (await ConfirmAsync()) _viewModel.ResetAllGraphs();
        RefreshChart();

        Task<bool> ConfirmAsync() => owner.IsVisible
            ? new LegacyConfirmationWindow("Graph", "Are you sure you want to reset all graphs?", okCancel: true)
                .ShowDialog<bool>(owner)
            : Task.FromResult(false);
    }

    private void ListGraphs_Click(object? sender, RoutedEventArgs e) => _viewModel.ListAllRunningGraphs();

    private async void ExportGraphs_Click(object? sender, RoutedEventArgs e) =>
        await ExportAsync("GRAPH CSV", "Export Darwinbots graph data", "darwinbots-graphs.csv",
            new FilePickerFileType("CSV graph data") { Patterns = ["*.csv"] }, _viewModel.ExportCsv);

    private void JoinCompare_Click(object? sender, RoutedEventArgs e)
    {
        var selected = _viewModel.RunningGraphs.Where(value => value.IsSelected).ToArray();
        _viewModel.JoinAndCompare(selected);
        RefreshChart();
    }

    private async void ImportLegacy_Click(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is not { } owner) return;
        try
        {
            var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Import legacy Graph Join segments",
                AllowMultiple = true,
                FileTypeFilter = [new FilePickerFileType("Legacy Graph Join save") { Patterns = ["*.gsave"] }],
            });
            if (files.Count == 0) return;
            var contents = new List<string>(files.Count);
            foreach (var file in files.OrderBy(value => value.Name, StringComparer.OrdinalIgnoreCase))
            {
                await using var stream = await file.OpenReadAsync();
                using var reader = new StreamReader(stream);
                contents.Add(await reader.ReadToEndAsync());
            }
            _viewModel.ImportLegacyGsave(contents);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            _viewModel.ReportLegacyImportFailure(error.Message);
            return;
        }
        RefreshChart();
    }

    private async void ExportDatabase_Click(object? sender, RoutedEventArgs e) =>
        await ExportAsync("DATABASE SNAPSHOT", "Export Darwinbots database snapshot", "darwinbots-snapshot.snp",
            new FilePickerFileType("Darwinbots database snapshot") { Patterns = ["*.snp", "*.csv"] },
            () => _viewModel.ExportDatabase(_snapshot));

    private async Task ExportAsync(string label, string title, string fileName, FilePickerFileType type, Func<string> contents)
    {
        if (TopLevel.GetTopLevel(this) is not { } owner) return;
        try
        {
            var file = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = title, SuggestedFileName = fileName, FileTypeChoices = [type],
            });
            if (file is null) return;

            var text = contents();
            if (file.TryGetLocalPath() is { } localPath)
                await WriteLocalExportAsync(localPath, text);
            else
            {
                // A virtual provider grants access only to its own stream;
                // it does not necessarily support a staged replacement.
                await using var stream = await file.OpenWriteAsync();
                stream.SetLength(0);
                await WriteTextAsync(stream, text);
            }
            _viewModel.ReportExportResult(label);
        }
        catch (OperationCanceledException) { }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            _viewModel.ReportExportResult(label, error.Message);
        }
    }

    private async Task WriteLocalExportAsync(string path, string contents)
    {
        var parent = Path.GetDirectoryName(path) ?? throw new IOException("Choose a local folder for the export.");
        UnixFileMode? originalMode = null;
        if (File.Exists(path))
        {
            if ((File.GetAttributes(path) & FileAttributes.ReadOnly) != 0)
                throw new IOException("This export is read-only. Choose another filename.");
            if (!OperatingSystem.IsWindows()) originalMode = File.GetUnixFileMode(path);
        }
        // Keep the previous export intact until the new text is fully written,
        // flushed and closed. A unique sibling keeps publication on the same volume.
        var temporary = Path.Combine(parent, $".darwinbots-graph-export-{Guid.NewGuid():N}.tmp");
        var staged = false;
        try
        {
            await using (var stream = OpenLocalExportStage(temporary))
            {
                staged = true;
                await WriteTextAsync(stream, contents);
            }
            if (!OperatingSystem.IsWindows() && originalMode is { } mode) File.SetUnixFileMode(temporary, mode);
            File.Move(temporary, path, overwrite: true);
            staged = false;
        }
        finally
        {
            if (staged) File.Delete(temporary);
        }
    }

    private static Stream CreateLocalExportStage(string filename)
    {
        var options = new FileStreamOptions
        {
            Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None,
            Options = FileOptions.Asynchronous,
        };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        return new FileStream(filename, options);
    }

    private static async Task WriteTextAsync(Stream stream, string text)
    {
        await using var writer = new StreamWriter(stream, leaveOpen: true);
        await writer.WriteAsync(text);
    }

    private void ViewGraph_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: GraphSeriesViewModel graph })
        {
            _displayedSeries = graph;
            RefreshChart();
            if (graph.Id.StartsWith("legacy-", StringComparison.Ordinal) || ReopenGraphRequested?.Invoke(graph.Metric) is null)
                GraphWindowRequested?.Invoke(graph);
        }
    }

    private void Close_Click(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is Window window) window.Close();
    }

    internal IReadOnlyList<GraphSeriesViewModel> SeriesFor(GraphSeriesViewModel graph)
    {
        if (graph.Id.StartsWith("legacy-", StringComparison.Ordinal))
        {
            return _viewModel.RunningGraphs.Where(candidate =>
                candidate.Id.StartsWith("legacy-", StringComparison.Ordinal)
                && string.Equals(candidate.ImportGroup, graph.ImportGroup, StringComparison.Ordinal)).ToArray();
        }

        return _viewModel.RunningGraphs.Where(candidate =>
            !candidate.Id.StartsWith("legacy-", StringComparison.Ordinal)
            && candidate.Metric == graph.Metric
            && candidate.UsesSampleOrder == graph.UsesSampleOrder).ToArray();
    }

    internal void RefreshChart()
    {
        var selected = _displayedSeries ?? _viewModel.RunningGraphs.LastOrDefault();
        SeriesChart.SetSeries(selected is null ? [] : SeriesFor(selected));
    }
}
