using System;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.Core.LegacyMenus;
using Darwinbots.Desktop.Services;
using Darwinbots.Desktop.ViewModels;
using Darwinbots.Desktop.Views;
using Xunit;

namespace Darwinbots.Desktop.Tests;

public sealed class SelectedSimulationExtensionTests
{
    private const BindingFlags Internals = BindingFlags.Instance | BindingFlags.NonPublic;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FixedFormatCommandsNeverOverwriteADifferentSaveFormat(bool legacyExport)
    {
        var profile = Directory.CreateTempSubdirectory("darwinbots-selected-extension-");
        try
        {
            var wrongPath = Path.Combine(profile.FullName, legacyExport ? "prior-world.DB3S" : "prior-world.SIM");
            var rightPath = Path.Combine(profile.FullName, legacyExport ? "export-world.SIM" : "modern-world.DB3S");
            var setup = new WorldSetupOptions
            {
                Backend = "Cpu", Seed = 55, PopulationCapacity = 16,
                GlobalSettings = new GlobalSettings { Main = new GlobalMainSettings { MainDirectory = profile.FullName } },
            };
            var engine = new NativeEngineClient(setup);
            await using var session = new SimulationSession(engine);
            engine.ImportSpecies(new("Prior world", "start stop", false, 0xff123456, 1, 1000, 0, false, 0));
            engine.Tick(3);
            var before = engine.Snapshot();
            var priorWrong = legacyExport ? engine.Save() : engine.SaveLegacy();
            var priorRight = legacyExport ? engine.SaveLegacy() : engine.Save();
            await File.WriteAllBytesAsync(wrongPath, priorWrong);
            await File.WriteAllBytesAsync(rightPath, priorRight);
            engine.Tick(4);
            var expected = engine.Snapshot();

            await DesktopTestApplication.Session.Dispatch(async () =>
            {
                var window = new MainWindow([], setup, NativeEngineClientFactory.Instance,
                    new AvaloniaDesktopStorageService(profile.FullName));
                try
                {
                    DesktopTestApplication.UseSession(window, session);
                    IStorageFile? selected = null;
                    var picks = 0;
                    var provider = StorageProxy.Create<IStorageProvider>((method, _) =>
                    {
                        Assert.Equal(nameof(IStorageProvider.SaveFilePickerAsync), method.Name);
                        picks++;
                        return Task.FromResult(selected);
                    });
                    typeof(TopLevel).GetField("_storageProvider", Internals)!.SetValue(window, provider);
                    window.Show();
                    var model = Assert.IsType<MainWindowViewModel>(window.DataContext);

                    await SaveAsync(); // Canceling the chooser changes nothing.
                    Assert.Equal(1, picks);
                    Assert.Equal(priorWrong, await File.ReadAllBytesAsync(wrongPath));
                    Assert.Equal(priorRight, await File.ReadAllBytesAsync(rightPath));

                    selected = FileChoice(wrongPath);
                    await SaveAsync();
                    var afterReject = await File.ReadAllBytesAsync(wrongPath);
                    Assert.True(priorWrong.AsSpan().SequenceEqual(afterReject),
                        $"{(legacyExport ? "Export Simulation" : "Save toolbar")} overwrote {Path.GetFileName(wrongPath)}: {priorWrong.Length} → {afterReject.Length} bytes. {model.Status}");
                    Assert.Contains(legacyExport ? ".sim" : ".db3s", model.Status, StringComparison.OrdinalIgnoreCase);
                    Assert.Contains("failed", model.Status, StringComparison.OrdinalIgnoreCase);
                    Assert.Equal(2, Directory.GetFiles(profile.FullName).Length);
                    AssertReopens(setup, before, afterReject);

                    selected = FileChoice(rightPath);
                    await SaveAsync();
                    Assert.Equal(3, picks);
                    Assert.Equal(legacyExport ? "DARWINBOTS 2 SIMULATION EXPORTED" : "SAVED", model.Status);
                    var published = await File.ReadAllBytesAsync(rightPath);
                    Assert.False(priorRight.AsSpan().SequenceEqual(published));
                    AssertReopens(setup, expected, published);
                    Assert.Equal(priorWrong, await File.ReadAllBytesAsync(wrongPath));

                    async Task SaveAsync()
                    {
                        if (legacyExport)
                        {
                            var command = typeof(MainWindow).GetMethod("ExecuteLegacyMenuCommandAsync", Internals)!;
                            await (Task)command.Invoke(window, [LegacyCommandId.FileSaveNativeSimulation])!;
                            return;
                        }
                        var current = Assert.IsAssignableFrom<SynchronizationContext>(SynchronizationContext.Current);
                        var probe = new SaveCompletion(current);
                        try
                        {
                            SynchronizationContext.SetSynchronizationContext(probe);
                            window.FindControl<Button>("SaveButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        }
                        finally { SynchronizationContext.SetSynchronizationContext(current); }
                        await probe.Completed.Task.WaitAsync(TimeSpan.FromSeconds(10));
                    }
                }
                finally
                {
                    typeof(MainWindow).GetField("_session", Internals)!.SetValue(window, null);
                    window.Close();
                }
            }, CancellationToken.None);
        }
        finally { profile.Delete(recursive: true); }
    }

    private static IStorageFile FileChoice(string path) => StorageProxy.Create<IStorageFile>((method, _) => method.Name switch
    {
        "get_Path" => new Uri(path),
        "get_Name" => Path.GetFileName(path),
        _ => throw new NotSupportedException(method.Name),
    });

    private static void AssertReopens(WorldSetupOptions setup, EngineSnapshot expected, byte[] bytes)
    {
        using var engine = new NativeEngineClient(setup);
        engine.Load(bytes);
        Assert.Equal(expected.NativeCycle, engine.Snapshot().NativeCycle);
        Assert.Equal(expected.Population, engine.Snapshot().Population);
    }

    private sealed class SaveCompletion(SynchronizationContext inner) : SynchronizationContext
    {
        public TaskCompletionSource Completed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override void Post(SendOrPostCallback callback, object? state) => inner.Post(callback, state);
        public override void OperationCompleted() => Completed.TrySetResult();
    }
}
