using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.Views;
using Xunit;

namespace Darwinbots.Desktop.Tests;

public sealed class LegacyGraphImportFailureTests
{
    [Fact]
    public async Task TruncatedLegacyGraphDoesNotEscapeTheButtonOrPoisonAHealthyRetry()
    {
        var profile = Directory.CreateTempSubdirectory("darwinbots-graph-import-");
        try
        {
            var good = Path.Combine(profile.FullName, "01-good.gsave");
            var bad = Path.Combine(profile.FullName, "02-truncated.gsave");
            var missing = Path.Combine(profile.FullName, "03-disappeared.gsave");
            File.WriteAllText(good, LegacyGraphJoin.SerializeNativeSegment("Healthy graph",
                [new("Bot", 0xff326978, Enumerable.Repeat(42d, LegacyGraphJoin.SamplesPerSegment).ToArray())]));
            File.WriteAllText(bad, "Truncated graph\r\n123:Bot,\r\n42\r\n");
            var selections = new Queue<IReadOnlyList<IStorageFile>>();
            selections.Enqueue([]);
            selections.Enqueue([LocalGraph(good), LocalGraph(bad)]);
            selections.Enqueue([LocalGraph(missing)]);
            selections.Enqueue([LocalGraph(good)]);

            await DesktopTestApplication.Session.Dispatch(async () =>
            {
                var model = new GraphSuiteViewModel();
                var running = model.OpenSelectedGraph();
                Assert.NotNull(running);
                var view = new GraphSuiteView(model);
                var owner = new Window { Content = view, Width = 1100, Height = 650 };
                var storage = StorageProxy.Create<IStorageProvider>((method, _) => method.Name switch
                {
                    nameof(IStorageProvider.OpenFilePickerAsync) => Task.FromResult(selections.Dequeue()),
                    _ => throw new NotSupportedException(method.Name),
                });
                typeof(TopLevel).GetField("_storageProvider", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .SetValue(owner, storage);
                Exception? escaped = null;
                DispatcherUnhandledExceptionEventHandler catchExpectedRed = (_, args) =>
                {
                    if (args.Exception is InvalidDataException { Message: "Legacy graph save is missing data rows." }
                        || args.Exception is FileNotFoundException { FileName: var file } && file == missing)
                    {
                        escaped = args.Exception;
                        args.Handled = true;
                    }
                };
                var dispatcher = Dispatcher.UIThread;
                dispatcher.UnhandledException += catchExpectedRed;
                try
                {
                    owner.Show();
                    var import = view.FindControl<Button>("ImportLegacyButton")!;
                    var status = view.FindControl<TextBlock>("StatusText")!;
                    var original = model.Status;
                    import.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Assert.Equal(3, selections.Count);
                    Assert.Equal(original, model.Status);
                    Assert.Same(running, Assert.Single(model.RunningGraphs));

                    import.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await WaitAsync(() => escaped is not null || model.Status.StartsWith("LEGACY GRAPH IMPORT FAILED", StringComparison.Ordinal));
                    Assert.Same(running, Assert.Single(model.RunningGraphs));
                    Assert.Null(escaped);
                    Assert.Contains("missing data rows", model.Status);
                    Assert.Equal(model.Status, status.Text);
                    Assert.True(owner.IsVisible);

                    import.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await WaitAsync(() => escaped is not null || model.Status.Contains("03-disappeared.gsave", StringComparison.Ordinal));
                    Assert.Null(escaped);
                    Assert.Same(running, Assert.Single(model.RunningGraphs));
                    Assert.Equal(model.Status, status.Text);

                    import.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await WaitAsync(() => model.RunningGraphs.Count == 2);
                    Assert.Empty(selections);
                    Assert.Same(running, model.RunningGraphs[0]);
                    var imported = model.RunningGraphs[1];
                    Assert.Contains("Healthy graph", imported.Title);
                    Assert.Equal(LegacyGraphJoin.SamplesPerSegment, imported.Samples.Count);
                    Assert.Equal(42d, imported.Samples[0].Value);
                    Assert.StartsWith("IMPORTED", status.Text);
                }
                finally
                {
                    dispatcher.UnhandledException -= catchExpectedRed;
                    owner.Close();
                }
            }, CancellationToken.None);
        }
        finally { profile.Delete(recursive: true); }
    }

    private static IStorageFile LocalGraph(string path) => StorageProxy.Create<IStorageFile>((method, _) => method.Name switch
    {
        "get_Name" => Path.GetFileName(path),
        nameof(IStorageFile.OpenReadAsync) => Task.FromResult<Stream>(File.OpenRead(path)),
        _ => throw new NotSupportedException(method.Name),
    });

    private static async Task WaitAsync(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (!condition()) await Task.Delay(10, timeout.Token);
    }
}
