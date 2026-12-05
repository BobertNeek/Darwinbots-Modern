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
using Darwinbots.Desktop.ViewModels;
using Darwinbots.Desktop.Views;
using Xunit;

namespace Darwinbots.Desktop.Tests;

public sealed class ToolbarDnaBatchAtomicityTests
{
    private const BindingFlags Internals = BindingFlags.Instance | BindingFlags.NonPublic;

    [Fact]
    public async Task BadSecondDnaFileDoesNotCommitTheFirstAndCanBeRetried()
    {
        var profile = Directory.CreateTempSubdirectory("darwinbots-toolbar-import-atomic-");
        try
        {
            var good = Path.Combine(profile.FullName, "01-healthy.txt");
            var bad = Path.Combine(profile.FullName, "02-import.txt");
            await File.WriteAllTextAsync(good, "start 20 .up store stop");
            await File.WriteAllTextAsync(bad, "start 32768 stop");
            var resident = new SpeciesImport("Resident", "start stop", false, 0xff195485, 1, 1000, 0, false, 0);
            var setup = new WorldSetupOptions
            {
                Backend = "Cpu", Seed = 11, PopulationCapacity = 16, Species = [resident],
                GlobalSettings = new GlobalSettings { Main = new GlobalMainSettings { MainDirectory = profile.FullName } },
            };
            var engine = new NativeEngineClient(setup);
            await using var session = new SimulationSession(engine);
            await session.ImportSpeciesAsync(resident);

            await DesktopTestApplication.Session.Dispatch(async () =>
            {
                var window = new MainWindow([], setup, NativeEngineClientFactory.Instance,
                    new AvaloniaDesktopStorageService(profile.FullName));
                try
                {
                    DesktopTestApplication.UseSession(window, session);
                    var files = new[] { DnaFile(good), DnaFile(bad) };
                    var picker = StorageProxy.Create<IStorageProvider>((method, _) => method.Name switch
                    {
                        nameof(IStorageProvider.OpenFilePickerAsync) => Task.FromResult<IReadOnlyList<IStorageFile>>(files),
                        _ => throw new NotSupportedException(method.Name),
                    });
                    typeof(TopLevel).GetField("_storageProvider", Internals)!.SetValue(window, picker);
                    window.Show();
                    var view = Assert.IsType<MainWindowViewModel>(window.DataContext);
                    var before = session.LatestSnapshot;
                    var bytes = await session.SaveAsync();
                    var roster = Assert.IsAssignableFrom<IEnumerable<SpeciesImport>>(
                        typeof(MainWindow).GetField("_insertionSpecies", Internals)!.GetValue(window));
                    var selector = window.FindControl<ComboBox>("InsertionSpeciesSelector")!;
                    Assert.NotNull(before.NativeCycle);
                    Assert.Equal(resident.Name, Assert.IsType<SpeciesImport>(selector.SelectedItem).Name);

                    ClickImport();
                    await WaitAsync(() => view.Status.StartsWith("IMPORT FAILED", StringComparison.Ordinal));
                    Assert.Contains("native DNA Integer overflow", view.Status);
                    Assert.True(before.Population == session.LatestSnapshot.Population,
                        $"Failed batch changed the population from {before.Population} to {session.LatestSnapshot.Population}. {view.Status}");
                    Assert.Equal(before.Species.Select(value => value.Name),
                        session.LatestSnapshot.Species.Select(value => value.Name));
                    Assert.Equal(new[] { resident.Name }, roster.Select(value => value.Name));
                    Assert.Equal(resident.Name, Assert.IsType<SpeciesImport>(selector.SelectedItem).Name);
                    Assert.Equal(bytes, await session.SaveAsync());

                    await File.WriteAllTextAsync(bad, "start 30 .up store stop");
                    ClickImport();
                    await WaitAsync(() => view.Status == "IMPORTED 02-import.txt");
                    Assert.Equal(before.Population + 2, session.LatestSnapshot.Population);
                    Assert.Equal(new[] { resident.Name, "01-healthy", "02-import" }, roster.Select(value => value.Name));
                    Assert.Equal("02-import", Assert.IsType<SpeciesImport>(selector.SelectedItem).Name);

                    using var direct = new NativeEngineClient(setup);
                    foreach (var species in roster) direct.ImportSpecies(species);
                    Assert.Equal(Placements(direct.Snapshot()), Placements(session.LatestSnapshot));

                    void ClickImport() => window.FindControl<Button>("ImportButton")!
                        .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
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

    private static IEnumerable<(uint Species, float X, float Y)> Placements(EngineSnapshot snapshot) =>
        snapshot.Organisms.Select(robot => (robot.Species, robot.Position[0], robot.Position[1]));

    private static IStorageFile DnaFile(string path) => StorageProxy.Create<IStorageFile>((method, _) => method.Name switch
    {
        "get_Name" => Path.GetFileName(path),
        "get_Path" => new Uri(path),
        nameof(IStorageFile.OpenReadAsync) => Task.FromResult<Stream>(File.OpenRead(path)),
        _ => throw new NotSupportedException(method.Name),
    });

    private static async Task WaitAsync(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (!condition()) await Task.Delay(10, timeout.Token);
    }
}
