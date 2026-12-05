using System.Reflection;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.Views;
using Xunit;

namespace Darwinbots.Desktop.Tests;

public sealed class GraphExportFailureTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LocalGraphExportKeepsThePriorExportAndChartWhenWritingFails(bool database)
    {
        var profile = Directory.CreateTempSubdirectory("db-graph-export-failure-");
        try
        {
            var extension = database ? ".snp" : ".csv";
            var previous = Path.Combine(profile.FullName, "Prior graph" + extension);
            var uncreated = Path.Combine(profile.FullName, "Interrupted graph" + extension);
            var retry = Path.Combine(profile.FullName, "Retried graph" + extension);
            using var native = new NativeEngineClient(backend: "Cpu", capacity: 16, seed: 87);
            native.ImportSpecies(new("Original pond species", "start stop", false, 0xff556677, 1, 1000, 0, false, 0));
            native.Tick(8);
            var snapshot = native.Snapshot();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(18));

            await DesktopTestApplication.Session.Dispatch(async () =>
            {
                var viewModel = new GraphSuiteViewModel();
                var view = new GraphSuiteView(viewModel);
                var owner = new Window { Width = 1080, Height = 720, Content = view };
                view.SetSnapshot(snapshot);
                // Match the product UI flow: the current native world is
                // established before adding the separately recorded graph.
                var imported = viewModel.ImportLegacyGsave([SampleGraph()]);
                var graph = Assert.Single(imported);
                var originalSamples = graph.Samples.ToArray();
                typeof(GraphSuiteView).GetMethod("RefreshChart", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(view, null);
                var expected = database ? viewModel.ExportDatabase(snapshot) : viewModel.ExportCsv();
                var name = database ? "ExportDatabaseButton" : "ExportGraphsButton";
                var selected = previous;
                var attempt = "healthy";
                var writes = 0;
                var selections = 0;
                Exception? escaped = null;

                InjectPicker(owner, () =>
                {
                    selections++;
                    var path = selected;
                    return attempt == "cancel" ? null : Selected(path,
                        () => throw new InvalidOperationException("Local exports should write a disposable sibling, not open the destination."));
                });
                Func<string, Stream> stage = path =>
                {
                    if (attempt == "open-denied") throw new IOException("No space left on device while preparing output.");
                    var stream = File.Open(path, FileMode.CreateNew, FileAccess.Write);
                    if (attempt == "write-denied") return new IncompleteStage(stream, () => writes++);
                    return stream;
                };
                typeof(GraphSuiteView).GetProperty("OpenLocalExportStage", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .SetValue(view, stage);
                DispatcherUnhandledExceptionEventHandler watch = (_, args) =>
                {
                    if (args.Exception is IOException error && error.Message.StartsWith("No space left on device", StringComparison.Ordinal))
                    {
                        escaped = error;
                        args.Handled = true;
                    }
                };
                Dispatcher.UIThread.UnhandledException += watch;
                owner.Show();
                try
                {
                    var export = view.FindControl<Button>(name)!;
                    var status = view.FindControl<TextBlock>("StatusText")!;
                    Click();
                    await Wait(() => File.Exists(previous) && status.Text?.EndsWith("EXPORTED", StringComparison.Ordinal) == true);
                    Assert.Equal(expected, await File.ReadAllTextAsync(previous, timeout.Token));
                    var bytes = await File.ReadAllBytesAsync(previous, timeout.Token);

                    attempt = "cancel";
                    var priorStatus = status.Text;
                    Click();
                    Assert.Equal(2, selections);
                    Assert.Equal(priorStatus, status.Text);
                    await AssertKept();

                    attempt = "open-denied";
                    Click();
                    await Wait(() => escaped is not null || HasFailure("preparing output"));
                    await AssertKept();

                    attempt = "write-denied";
                    Click();
                    await Wait(() => escaped is not null || HasFailure("writing staged output"));
                    Assert.True(writes > 0); // Bytes did reach the disposable stage before the injected error.
                    await AssertKept();

                    selected = uncreated;
                    var priorWrites = writes;
                    Click();
                    await Wait(() => escaped is not null || writes > priorWrites && HasFailure("writing staged output"));
                    Assert.False(File.Exists(uncreated));
                    await AssertKept();

                    selected = retry;
                    attempt = "healthy";
                    Click();
                    await Wait(() => File.Exists(retry) && status.Text?.EndsWith("EXPORTED", StringComparison.Ordinal) == true);
                    Assert.Equal(bytes, await File.ReadAllBytesAsync(retry, timeout.Token));
                    await AssertKept();

                    void Click() => export.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    bool HasFailure(string text) => status.Text?.Contains("EXPORT FAILED", StringComparison.Ordinal) == true
                        && status.Text.Contains(text, StringComparison.Ordinal);
                    async Task AssertKept()
                    {
                        Assert.Null(escaped);
                        Assert.True(owner.IsVisible);
                        Assert.Same(graph, Assert.Single(viewModel.RunningGraphs));
                        Assert.Equal(originalSamples, graph.Samples.ToArray());
                        Assert.Equal(bytes, await File.ReadAllBytesAsync(previous, timeout.Token));
                        Assert.Empty(Directory.GetFiles(profile.FullName, "*.tmp"));
                    }
                    async Task Wait(Func<bool> condition)
                    {
                        while (!condition()) await Task.Delay(10, timeout.Token);
                    }
                }
                finally
                {
                    Dispatcher.UIThread.UnhandledException -= watch;
                    owner.Close();
                }
            }, timeout.Token);
        }
        finally { profile.Delete(recursive: true); }
    }

    [Fact]
    public async Task VirtualGraphExportStillWritesToTheProviderStream()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        await DesktopTestApplication.Session.Dispatch(async () =>
        {
            var model = new GraphSuiteViewModel();
            model.ImportLegacyGsave([SampleGraph()]);
            var view = new GraphSuiteView(model);
            var owner = new Window { Width = 1080, Height = 720, Content = view };
            using var data = new MemoryStream();
            var count = 0;
            InjectPicker(owner, () => Selected("content://virtual-test/Graphs.csv", () =>
            {
                count++;
                return Task.FromResult<Stream>(data);
            }));
            owner.Show();
            try
            {
                var button = view.FindControl<Button>("ExportGraphsButton")!;
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                while (!model.Status.EndsWith("EXPORTED", StringComparison.Ordinal))
                    await Task.Delay(10, timeout.Token);
                Assert.Equal(1, count);
                Assert.Equal(model.ExportCsv(), System.Text.Encoding.UTF8.GetString(data.ToArray()));
            }
            finally { owner.Close(); }
        }, timeout.Token);
    }

    private static string SampleGraph() => LegacyGraphJoin.SerializeNativeSegment("Prior recorded graph",
        [new("Graph pond species", 0xff326978, Enumerable.Range(0, LegacyGraphJoin.SamplesPerSegment).Select(i => 12d + i % 13).ToArray())]);

    private static void InjectPicker(Window owner, Func<IStorageFile?> choose)
    {
        var picker = StorageProxy.Create<IStorageProvider>((method, _) => method.Name switch
        {
            nameof(IStorageProvider.SaveFilePickerAsync) => Task.FromResult(choose()),
            _ => throw new NotSupportedException(method.Name),
        });
        typeof(TopLevel).GetField("_storageProvider", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(owner, picker);
    }

    private static IStorageFile Selected(string name, Func<Task<Stream>> open) =>
        StorageProxy.Create<IStorageFile>((method, _) => method.Name switch
        {
            "get_Name" => Path.GetFileName(name),
            "get_Path" => new Uri(name),
            nameof(IStorageFile.OpenWriteAsync) => open(),
            _ => throw new NotSupportedException(method.Name),
        });

    private sealed class IncompleteStage(Stream underlying, Action writing) : Stream
    {
        public override bool CanRead => false;
        public override bool CanSeek => underlying.CanSeek;
        public override bool CanWrite => true;
        public override long Length => underlying.Length;
        public override long Position { get => underlying.Position; set => underlying.Position = value; }
        public override void Flush() => underlying.Flush();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => underlying.Seek(offset, origin);
        public override void SetLength(long value) => underlying.SetLength(value);
        public override void Write(byte[] buffer, int offset, int count) => throw Fail(buffer.AsSpan(offset, count));
        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken token) =>
            Task.FromException(Fail(buffer.AsSpan(offset, count)));
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken token = default) =>
            ValueTask.FromException(Fail(buffer.Span));
        private IOException Fail(ReadOnlySpan<byte> bytes)
        {
            underlying.Write(bytes[..Math.Min(bytes.Length, 9)]);
            writing();
            return new IOException("No space left on device while writing staged output.");
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing) underlying.Dispose();
            base.Dispose(disposing);
        }
    }
}
