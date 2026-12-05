using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.Core.LegacyMenus;
using Darwinbots.Desktop.ViewModels;

namespace Darwinbots.Desktop.Views;

public sealed partial class MainWindow
{
    private void LabDetails_Click(object? sender, RoutedEventArgs e) =>
        UpdateResponsiveLayout(ClientSize.Width);

    private async void InspectCell_Click(object? sender, RoutedEventArgs e) =>
        await ExecuteLegacyMenuCommandAsync(LegacyCommandId.RobotShowInfo);

    private bool IsPondView(bool compact) => (compact || _setup.PreferPondView) && LabDetailsToggle.IsChecked != true;

    private void UpdateCompactPlayfield(bool compact)
    {
        var play = IsPondView(compact);
        _viewModel.ShowPlayStatusSummary(play);
        LabDetailsToggle.IsVisible = compact || _setup.PreferPondView;
        PlayfieldPanel.Classes.Set("compactPlay", play);
        EvolutionStrip.IsVisible = _setup.PreferPondView;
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
        WorldStatusLight.IsVisible = !LabDetailsToggle.IsVisible;
        MainSurfaceGrid.RowDefinitions[3].Height = new GridLength(play ? 0 : 170);
        MainSurfaceGrid.RowDefinitions[4].Height = new GridLength(play ? 0 : 62);
        PlaybackCaption.Text = play ? "WATCH YOUR WORLD" : "PLAYBACK";
        RunButton.Content = play ? "Play" : "RUN";
        PauseButton.Content = play ? "Pause" : "PAUSE";
        UpdateCompactPlaybackAvailability(play);
        RefreshEvolutionNextAction();
    }

    private void BindEvolutionNextAction()
    {
        if (!_setup.PreferPondView) return;
        _viewModel.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName is nameof(MainWindowViewModel.Status) or nameof(MainWindowViewModel.SelectedId)
                or nameof(MainWindowViewModel.EvolutionCell))
                RefreshEvolutionNextAction();
        };
    }

    private void RefreshEvolutionNextAction()
    {
        // This is a paused next action, not a challenge or a score. Only our
        // existing same-pond Workshop identity can make it about this founder.
        var show = _controlsReady && _setup.PreferPondView && LabDetailsToggle.IsChecked != true
            && !_runTimer.IsEnabled && !_tickInFlight && _viewModel.Status != PausingStatus
            && !_loadingSimulation && !_safeModeRecoveryWorld && !RecoveryPanel.IsVisible
            && _session?.LatestSnapshot is { NativeCycle: not null } snapshot
            && _workshopRecipeWorld == WorkshopWorldCut.From(_worldLoadGeneration, snapshot)
            && _viewModel.SelectedOrganism is { Offspring: 0 } actor
            && WorkshopFounderIdentity.From(actor) is { } founder
            && _workshopRecipes.ContainsKey(founder);
        EvolutionNextAction.IsVisible = show;
        RefreshWorkshopEvolutionActions();
    }

    private WorkshopFounderIdentity? WorkshopFounderReturnTarget()
    {
        if (_windowClosed || !_controlsReady || !_startupComplete || !_setup.PreferPondView
            || LabDetailsToggle.IsChecked == true || _loadingSimulation || _safeModeRecoveryWorld
            || RecoveryPanel.IsVisible || _session?.LatestSnapshot is not { } snapshot
            || FindNewestLivingWorkshopFounder(snapshot) is not { } founder
            || WorkshopFounderIdentity.From(_viewModel.SelectedOrganism) == founder
            || WorkshopFounderIdentity.From(_viewModel.FindPresentedOrganism(founder.Key)) != founder)
            return null;
        return founder;
    }

    private void RefreshWorkshopEvolutionActions()
    {
        FindMyFounderButton.IsVisible = WorkshopFounderReturnTarget() is not null;
        RefreshWorkshopFamilyAction();
    }

    private void FindMyFounder_Click(object? sender, RoutedEventArgs e)
    {
        // Recheck both the actual world and the presented frame. A queued click
        // must never follow a new owner of the same slot or a reopened archive.
        if (WorkshopFounderReturnTarget() is not { } founder)
        {
            RefreshWorkshopEvolutionActions();
            return;
        }
        if (ReferenceEquals(FocusManager?.GetFocusedElement(), FindMyFounderButton))
            Viewport.Focus(NavigationMethod.Tab);
        FollowEvolutionCell(founder.Key, "Following your founder.");
    }

    private void FindOffspring_Click(object? sender, RoutedEventArgs e)
    {
        if (_session is not { } session) return;
        var snapshot = session.LatestSnapshot;
        var selected = _viewModel.SelectedOrganism;
        var child = (selected is { Offspring: > 0 } ? PhylogenyModel.LatestLivingChild(snapshot, selected) : null)
            ?? PhylogenyModel.LatestLivingChild(snapshot);
        if (child is not { } key) return;
        FollowEvolutionCell(key, "Following the newest living offspring.");
    }

    private void FollowEvolutionCell(OrganismKey key, string status)
    {
        _playerBotHighlights.Clear();
        _viewModel.Select(key);
        Viewport.SelectKey(key);
        _following = true;
        Viewport.FollowKey(key);
        _viewModel.Status = status;
        RefreshLegacyMenuStates();
    }

    private void UpdateCompactPlaybackAvailability(bool play)
    {
        // Do not invite Play while the initial species or saved world are still
        // being installed: the final startup receipt would hide that action.
        RunButton.IsEnabled = PauseButton.IsEnabled = !play || _startupComplete;
    }
}
