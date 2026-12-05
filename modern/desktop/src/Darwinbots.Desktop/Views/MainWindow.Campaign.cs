using Avalonia.Controls;
using Avalonia.Interactivity;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.Services;

namespace Darwinbots.Desktop.Views;

public sealed partial class MainWindow
{
    private async void Campaign_Click(object? sender, RoutedEventArgs e) =>
        await OpenCampaignAsync(Path.Combine(AppContext.BaseDirectory, "Campaign", "m1"), sender as Button);

    private async Task OpenCampaignAsync(string catalogDirectory, Button? entry)
    {
        if (_session is not { } owner || _windowClosed || _savingLastExit || _loadingSimulation
            || _navigationInFlight || RecoveryPanel.IsVisible) return;

        var generation = _worldLoadGeneration;
        var cancellationToken = _recoveryLifetime.Token;
        var missions = CampaignCatalog.Read(catalogDirectory);
        var lobby = new CampaignLobbyWindow(missions, ClientSize);
        try
        {
            if (await lobby.ShowDialog<CampaignMission?>(this) is not { } mission) return;
            var bytes = await mission.ReadCheckpointAsync(cancellationToken);
            var workshop = new BotWorkshopWindow(async draft =>
            {
                var opened = await LoadSimulationCoreAsync(async session =>
                {
                    await session.LoadNurseryAttemptAsync(bytes, mission.ExpectedSha256!, draft.Dna, cancellationToken);
                    return mission.Checkpoint;
                }, beforeLoad: session =>
                {
                    if (_windowClosed || _savingLastExit || _navigationInFlight || generation != _worldLoadGeneration
                        || RecoveryPanel.IsVisible || !ReferenceEquals(owner, session))
                        throw new OperationCanceledException();
                }, cancellationToken: cancellationToken);
                if (!opened.HasValue) throw new InvalidOperationException("The pond changed. Reopen the mission.");
                return $"CAMPAIGN · {mission.Title}";
            }, "Start mission");
            workshop.UseMissionStarter(mission.Restrictions);
            workshop.UseDraftLibrary(_storage);
            if (await workshop.ShowDialog<bool>(this))
                _viewModel.Status = workshop.ResultMessage;
        }
        catch (OperationCanceledException) { }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException)
        {
            if (!_windowClosed) _viewModel.Status = $"CAMPAIGN COULD NOT START · {error.Message}";
        }
        finally
        {
            if (!_windowClosed) entry?.Focus();
        }
    }

    private void PresentCampaignProgress(CampaignProgress? progress)
    {
        CampaignProgressOverlay.IsVisible = progress?.Scenario == "nursery";
        if (!CampaignProgressOverlay.IsVisible || progress is null) return;
        CampaignProgressTitle.Text = progress.Status switch
        {
            "won" => "The Nursery cleared",
            "lost" => "The Nursery incomplete",
            "invalid" => "Nursery attempt ended",
            _ => "The Nursery",
        };
        CampaignProgressObjective.Text = progress.Status switch
        {
            "won" => $"Family established by tick {progress.CompletedTicks:N0}.",
            "lost" => progress.Reason switch
            {
                "did_not_swim_into_moving_light" => "The founder did not reach the moving light.",
                "not_enough_measured_solar" => "The founder gathered too little light energy.",
                "no_natural_birth" => "The founder did not divide.",
                "shots_or_tie_feeding_not_allowed" => "This mission prohibits shots and tie feeding.",
                _ => "The family did not sustain its population.",
            },
            "invalid" => progress.Reason == "pond_edited_during_attempt"
                ? "The pond changed during the attempt." : "The native scoring run was interrupted.",
            _ when progress.Objectives.LightEntryTick is null => "Swim into the moving light.",
            _ when progress.Objectives.FirstNaturalBirthTick is null => "Gather light energy and divide.",
            _ => $"Family sustained for {progress.FamilyCycles:N0}/{progress.FamilyCyclesRequired:N0} ticks.",
        };
        if (progress.IsFinished)
        {
            _runTimer.Stop();
            _viewModel.Status = CampaignProgressTitle.Text;
        }
    }
}
