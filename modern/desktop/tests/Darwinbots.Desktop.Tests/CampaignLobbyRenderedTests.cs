using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.ViewModels;
using Darwinbots.Desktop.Views;
using Xunit;

namespace Darwinbots.Desktop.Tests;

public sealed class CampaignLobbyRenderedTests
{
    [Theory]
    [InlineData(1.0)]
    [InlineData(1.5)]
    public async Task BrowseCampaignFromCompactPondAndReturnWithFocus(double scale)
    {
        await DesktopTestApplication.Session.Dispatch(async () =>
        {
            var setup = new WorldSetupOptions
            {
                Backend = "Cpu", Seed = 515, PreferPondView = true, PopulationCapacity = 12,
                Species = [new("Control colony", "start stop", false, 0xff57b6df, 1, 4_000, 0, false, 0)],
            };
            var window = new MainWindow([], setup, NativeEngineClientFactory.Instance, new AuditStorageService())
            {
                WindowState = WindowState.Normal,
                Width = 720,
                Height = 520,
            };
            try
            {
                window.SetRenderScaling(scale);
                window.Show();
                var model = Assert.IsType<MainWindowViewModel>(window.DataContext);
                for (var i = 0; i < 300 && !model.Status.StartsWith("WORLD READY", StringComparison.Ordinal); i++)
                    await Task.Delay(15);
                Assert.StartsWith("WORLD READY", model.Status);
                var entry = Named<Button>(window, "CampaignPondButton");
                RenderedSliderInput.Click(window, entry);
                var lobby = Assert.Single(window.OwnedWindows.OfType<CampaignLobbyWindow>());
                lobby.SetRenderScaling(scale);
                lobby.UpdateLayout();
                var list = Named<ListBox>(lobby, "MissionList");
                Assert.Equal(3, list.ItemCount);
                Assert.Equal("The Nursery", Named<TextBlock>(lobby, "MissionTitle").Text);
                Assert.Same(list.SelectedItem, lobby.FocusManager!.GetFocusedElement());

                RenderedSliderInput.Press(lobby, Key.Down, PhysicalKey.ArrowDown);
                Assert.Equal("The Cannibal Problem", Named<TextBlock>(lobby, "MissionTitle").Text);
                RenderedSliderInput.Press(lobby, Key.Down, PhysicalKey.ArrowDown);
                Assert.Equal("The Armored Leviathan", Named<TextBlock>(lobby, "MissionTitle").Text);
                var installedManifest = Path.Combine(AppContext.BaseDirectory, "Campaign", "m1", "leviathan", "mission.json");
                if (!File.Exists(installedManifest))
                {
                    Assert.False(Named<Button>(lobby, "StartMission").IsEnabled);
                    Assert.Equal("Awaiting scenario qualification.", Named<TextBlock>(lobby, "MissionStatus").Text);
                }

                if (Environment.GetEnvironmentVariable("DARWINBOTS_GUI_AUDIT_DIR") is { Length: > 0 } directory)
                {
                    Directory.CreateDirectory(directory);
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                    using var frame = Assert.IsAssignableFrom<Bitmap>(lobby.CaptureRenderedFrame());
                    frame.Save(Path.Combine(directory, scale == 1.0 ? "campaign-100.png" : "campaign-150.png"),
                        new PngBitmapEncoderOptions());
                }

                RenderedSliderInput.Press(lobby, Key.Escape, PhysicalKey.Escape);
                Assert.False(lobby.IsVisible);
                Assert.Same(entry, window.FocusManager?.GetFocusedElement());
            }
            finally
            {
                foreach (var dialog in window.OwnedWindows.ToArray()) dialog.Close();
                window.Close();
            }
        }, CancellationToken.None);
    }

    private static T Named<T>(Window window, string name) where T : Control =>
        Assert.IsType<T>(window.FindControl<T>(name));
}
