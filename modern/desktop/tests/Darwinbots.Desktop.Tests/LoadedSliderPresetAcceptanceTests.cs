using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Avalonia.Threading;
using Darwinbots.Desktop.Controls;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.Views;
using Xunit;

namespace Darwinbots.Desktop.Tests;

public sealed class LoadedSliderPresetAcceptanceTests
{
    [Theory]
    [InlineData(777f, 999f, 47, false)]
    [InlineData(16001.5f, 11997.25f, 317, true)]
    public async Task ReopeningAndSavingAPresetDoesNotRetuneTheCulture(float width, float height, int bots, bool editCap)
    {
        var loaded = new DesktopSettings
        {
            WorldWidth = width, WorldHeight = height, OrganismCapacity = bots, VegetablePopulationCap = 17, Seed = 731, TicksPerUpdate=13,
            Species = [new("reference organism", "start stop", false, 0xff123456, 1, 999, 0, false, 0)],
        };
        var storage = new AuditStorageService { SettingsToOpen = DesktopSettings.FromJson(loaded.ToJson()) };
        await DesktopTestApplication.Session.Dispatch(() =>
        {
            var w = new SetupWindow(storage) { WindowState = WindowState.Normal, Width = 1080, Height = 720 };
            try
            {
                w.Show();
                Click("LoadSettingsButton");
                Assert.Equal("SETTINGS LOADED", w.FindControl<TextBlock>("SetupStatus")!.Text);
                var tab = w.FindControl<TabControl>("SimulationSettingsTabs")!;
                tab.SelectedIndex = 1;
                w.UpdateLayout();
                if (editCap)
                {
                    var cap = w.FindControl<SettingSlider>("PopulationCap")!;
                    Assert.True(cap.IsEffectivelyVisible);
                    cap.BringIntoView();
                    Assert.True(cap.Focus());
                    w.KeyPress(Key.Right, RawInputModifiers.None, PhysicalKey.ArrowRight, null);
                    w.KeyRelease(Key.Right, RawInputModifiers.None, PhysicalKey.ArrowRight, null);
                }
                Click("SaveSettingsButton");
                var actual = Assert.IsType<DesktopSettings>(storage.SavedSettings);
                var restored = Db2SettingsCodec.Decode(Db2SettingsCodec.Encode(actual));
                Assert.Equal((width,height,bots + (editCap ? 1 : 0)),(restored.WorldWidth,restored.WorldHeight,restored.OrganismCapacity));
                Assert.Equal((731UL,17,13u),(restored.Seed.GetValueOrDefault(),restored.VegetablePopulationCap,restored.TicksPerUpdate));
                var again=new SetupWindow(new AuditStorageService {SettingsToOpen=restored});
                try
                {
                    again.Show();
                    again.FindControl<Button>("LoadSettingsButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Dispatcher.UIThread.RunJobs();
                    Assert.Equal((decimal)restored.OrganismCapacity,again.FindControl<SettingSlider>("PopulationCap")!.Value);
                    Assert.Equal(13u,again.FindControl<PlaybackSlider>("Speed")!.Ticks);
                }
                finally { again.Close(); }
            }
            finally { if (w.IsVisible) w.Close(); }

            void Click(string name)
            {
                w.FindControl<Button>(name)!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Dispatcher.UIThread.RunJobs();
            }
        }, CancellationToken.None);
    }
}
