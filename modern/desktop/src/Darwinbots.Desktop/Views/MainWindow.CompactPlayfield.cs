using Avalonia.Controls;
using Avalonia.Interactivity;
using Darwinbots.Desktop.Core.LegacyMenus;

namespace Darwinbots.Desktop.Views;

public sealed partial class MainWindow
{
    private void LabDetails_Click(object? sender, RoutedEventArgs e) =>
        UpdateCompactPlayfield(ClientSize.Width < CompactRuntimeWidth);

    private async void InspectCell_Click(object? sender, RoutedEventArgs e) =>
        await ExecuteLegacyMenuCommandAsync(LegacyCommandId.RobotShowInfo);

    private void UpdateCompactPlayfield(bool compact)
    {
        var play = compact && LabDetailsToggle.IsChecked != true;
        LabDetailsToggle.IsVisible = compact;
        PlayfieldPanel.Classes.Set("compactPlay", play);
        Viewport.ShowSelectionDiagnostics = !play;
        CompactPlayGuide.IsVisible = play;
        CompactWorldFiles.IsVisible = play;
        InspectCellButton.IsVisible = play;
        LegacyToolbarScroller.IsVisible = !play;
        LabToolJumps.IsVisible = !play;
        TimingInstrument.IsVisible = !play;
        PlaybackPacing.IsVisible = !play;
        OpenedWorldSeed.IsVisible = !play;
        StepButton.IsVisible = !play;
        TurboButton.IsVisible = !play;
        LabInstruments.IsVisible = !play;
        LabStatusStrip.IsVisible = !play;
        InterfaceTitle.IsVisible = !compact;
        WorldStatusLight.IsVisible = !compact;
        MainSurfaceGrid.RowDefinitions[3].Height = new GridLength(play ? 0 : 170);
        MainSurfaceGrid.RowDefinitions[4].Height = new GridLength(play ? 0 : 62);
        PlaybackCaption.Text = play ? "WATCH YOUR WORLD" : "PLAYBACK";
        RunButton.Content = play ? "Play" : "RUN";
        PauseButton.Content = play ? "Pause" : "PAUSE";
        UpdateCompactPlaybackAvailability(play);
    }

    private void UpdateCompactPlaybackAvailability(bool play)
    {
        // Do not invite Play while the initial species or saved world are still
        // being installed: the final startup receipt would hide that action.
        RunButton.IsEnabled = PauseButton.IsEnabled = !play || _startupComplete;
    }
}
