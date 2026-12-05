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
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.Services;
using Darwinbots.Desktop.Views;
using Xunit;

namespace Darwinbots.Desktop.Tests;

public sealed class StartupOpenIntentTests
{
    private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic;

    [Theory]
    [InlineData("newer-open")]
    [InlineData("newer-cancel")]
    [InlineData("new-world")]
    public async Task ADeferredOpenCannotOverrideANewerSetupIntent(string newerIntent)
    {
        var profile = Directory.CreateTempSubdirectory("darwinbots-open-intent-");
        try
        {
            var oldPath = Path.Combine(profile.FullName, "old valid colony.db3s");
            var newPath = Path.Combine(profile.FullName, "new valid colony.db3s");
            var oldBytes = Save(17, 7);
            var newBytes = Save(31, 11);
            await File.WriteAllBytesAsync(oldPath, oldBytes);
            await File.WriteAllBytesAsync(newPath, newBytes);
            var storage = new AvaloniaDesktopStorageService(profile.FullName);
            await DesktopTestApplication.Session.Dispatch(async () =>
            {
                var windows = new List<Window>();
                var selected = new List<WorldSetupOptions>();
                var initial = newerIntent == "newer-open"
                    ? new SetupWindow(storage)
                    : Assert.IsType<SetupWindow>(typeof(App).GetMethod("CreateStartupWindow",
                        BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null,
                        [Array.Empty<string>(), storage, (Action<Window>)windows.Add]));
                initial.WorldCreated += selected.Add;
                var first = new TaskCompletionSource<IReadOnlyList<IStorageFile>>(TaskCreationOptions.RunContinuationsAsynchronously);
                var second = new TaskCompletionSource<IReadOnlyList<IStorageFile>>(TaskCreationOptions.RunContinuationsAsynchronously);
                var requests = new Queue<Task<IReadOnlyList<IStorageFile>>>([first.Task, second.Task]);
                var entered = 0;
                var provider = StorageProxy.Create<IStorageProvider>((method, _) =>
                {
                    Assert.Equal(nameof(IStorageProvider.OpenFilePickerAsync), method.Name);
                    entered++;
                    return requests.Dequeue();
                });
                typeof(TopLevel).GetField("_storageProvider", Fields)!.SetValue(initial, provider);
                try
                {
                    initial.Show();
                    var priorPending = ClickOpen(initial);
                    Assert.Equal(1, entered);
                    if (newerIntent == "new-world")
                    {
                        initial.FindControl<MenuItem>("NewWorldMenuItem")!.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                        // This action changes the draft; leave setup visible to catch a stale request
                        // even before a player gets a chance to press Start New.
                        Assert.True(initial.IsVisible);
                    }
                    else
                    {
                        var recentPending = ClickOpen(initial);
                        Assert.Equal(2, entered);
                        second.SetResult(newerIntent == "newer-open" ? [PickedFile(newPath)] : []);
                        await recentPending.WaitAsync(TimeSpan.FromSeconds(5));
                        if (newerIntent == "newer-open")
                        {
                            var selectedPath = Assert.Single(selected).LoadSavePath;
                            Assert.Equal(newPath, selectedPath);
                            using var loaded = new NativeEngineClient(new WorldSetupOptions { Backend = "Cpu" });
                            loaded.Load(await File.ReadAllBytesAsync(selectedPath!));
                            Assert.Equal(11ul, loaded.Snapshot().Tick);
                        }
                        Assert.True(initial.IsVisible);
                    }

                    first.SetResult([PickedFile(oldPath)]);
                    await priorPending.WaitAsync(TimeSpan.FromSeconds(5));
                    var expectedPublications = newerIntent == "newer-open" ? 1 : 0;
                    Assert.True(selected.Count == expectedPublications,
                        $"Stale {Path.GetFileName(oldPath)} opened after {newerIntent}; setup published {selected.Count} world(s).");
                    Assert.Empty(windows);
                    Assert.True(initial.IsVisible);
                    Assert.Equal(oldBytes, await File.ReadAllBytesAsync(oldPath));
                    Assert.Equal(newBytes, await File.ReadAllBytesAsync(newPath));
                }
                finally
                {
                    first.TrySetResult([]);
                    second.TrySetResult([]);
                    foreach (var main in windows.OfType<MainWindow>())
                    {
                        var session = (SimulationSession?)typeof(MainWindow).GetField("_session", Fields)!.GetValue(main);
                        typeof(MainWindow).GetField("_session", Fields)!.SetValue(main, null);
                        if (main.IsVisible) main.Close();
                        if (session is not null) await session.DisposeAsync();
                    }
                    if (initial.IsVisible) initial.Close();
                }
            }, CancellationToken.None);
        }
        finally { profile.Delete(recursive: true); }
    }

    private static IStorageFile PickedFile(string path) => StorageProxy.Create<IStorageFile>((method, _) => method.Name switch
    {
        "get_Path" => new Uri(path),
        "get_Name" => Path.GetFileName(path),
        _ => throw new NotSupportedException(method.Name),
    });

    private static byte[] Save(ulong seed, uint ticks)
    {
        using var engine = new NativeEngineClient(new WorldSetupOptions { Backend = "Cpu", Seed = seed, PopulationCapacity = 16 });
        engine.ImportSpecies(new($"Saved colony {seed}", "start stop", false, 0xff123456, 1, 1000, 0, false, 0));
        engine.Tick(ticks);
        return engine.Save();
    }

    private static Task ClickOpen(SetupWindow window)
    {
        var current = Assert.IsAssignableFrom<SynchronizationContext>(SynchronizationContext.Current);
        var probe = new OpenCompletion(current);
        try
        {
            SynchronizationContext.SetSynchronizationContext(probe);
            window.FindControl<MenuItem>("OpenSaveMenuItem")!.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        }
        finally { SynchronizationContext.SetSynchronizationContext(current); }
        return probe.Completed.Task;
    }

    private sealed class OpenCompletion(SynchronizationContext inner) : SynchronizationContext
    {
        public TaskCompletionSource Completed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override void Post(SendOrPostCallback callback, object? state) => inner.Post(callback, state);
        public override void OperationCompleted() => Completed.TrySetResult();
    }

}
