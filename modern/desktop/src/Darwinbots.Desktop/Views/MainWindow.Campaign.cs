using Avalonia.Controls;
using Avalonia.Interactivity;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.Services;

namespace Darwinbots.Desktop.Views;

public sealed partial class MainWindow
{
    private string? _activeCampaignCheckpoint;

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
                    await session.LoadCampaignAttemptAsync(mission.Id, bytes, mission.ExpectedSha256!, draft.Dna, cancellationToken);
                    _activeCampaignCheckpoint = mission.Checkpoint;
                    return mission.Checkpoint;
                }, beforeLoad: session =>
                {
                    if (_windowClosed || _savingLastExit || _navigationInFlight || generation != _worldLoadGeneration
                        || RecoveryPanel.IsVisible || !ReferenceEquals(owner, session))
                        throw new OperationCanceledException();
                }, cancellationToken: cancellationToken);
                if (!opened.HasValue) throw new InvalidOperationException("The pond changed. Reopen the mission.");
                return $"CAMPAIGN Â· {mission.Title}";
            }, "Start mission");
            workshop.UseMissionStarter(mission.Restrictions);
            workshop.UseDraftLibrary(_storage);
            if (await workshop.ShowDialog<bool>(this))
                _viewModel.Status = workshop.ResultMessage;
        }
        catch (OperationCanceledException) { }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException)
        {
            if (!_windowClosed) _viewModel.Status = $"CAMPAIGN COULD NOT START Â· {error.Message}";
        }
        finally
        {
            if (!_windowClosed) entry?.Focus();
        }
    }

    private async Task ContinueCampaignAsync()
    {
        if (_session is not { } owner || _windowClosed || _savingLastExit || _loadingSimulation
            || _navigationInFlight || RecoveryPanel.IsVisible) return;

        var generation = _worldLoadGeneration;
        var cancellationToken = _recoveryLifetime.Token;
        try
        {
            var opened = await LoadSimulationCoreAsync(async session =>
            {
                await session.ContinueCampaignAttemptAsync(cancellationToken);
                return _activeCampaignCheckpoint;
            }, beforeLoad: session =>
            {
                if (_windowClosed || _savingLastExit || _navigationInFlight || generation != _worldLoadGeneration
                    || RecoveryPanel.IsVisible || !ReferenceEquals(owner, session))
                    throw new OperationCanceledException();
            }, cancellationToken: cancellationToken);
            if (opened.HasValue && !_windowClosed)
            {
                _runTimer.Start();
                _viewModel.Status = "RUNNING";
            }
        }
        catch (OperationCanceledException) { }
        catch (InvalidOperationException error)
        {
            if (!_windowClosed) _viewModel.Status = $"FEEDING TRIAL COULD NOT START · {error.Message}";
        }
    }

    private void PresentCampaignProgress(CampaignProgress? progress)
    {
        var title = progress?.Scenario switch
        {
            "nursery" => "The Nursery",
            "cannibal" => "The Cannibal Problem",
            "leviathan" => "The Armored Leviathan",
            _ => null,
        };
        var wasVisible = CampaignProgressOverlay.IsVisible;
        CampaignProgressOverlay.IsVisible = title is not null;
        if (title is null || progress is null) return;

        var headline = progress.Status switch
        {
            "won" => $"{title} cleared",
            "lost" => $"{title} incomplete",
            "invalid" => "Campaign attempt ended",
            _ => title,
        };
        var objective = progress.Status == "invalid"
            ? progress.Reason == "pond_edited_during_attempt"
                ? "The pond changed during the attempt."
                : "The native scoring run was interrupted."
            : progress.Scenario switch
            {
                "nursery" => NurseryObjective(progress),
                "cannibal" => CannibalObjective(progress),
                "leviathan" => LeviathanObjective(progress),
                _ => "",
            };
        var changed = !wasVisible || CampaignProgressTitle.Text != headline || CampaignProgressObjective.Text != objective;
        CampaignProgressTitle.Text = headline;
        CampaignProgressObjective.Text = objective;
        if (progress.IsFinished || progress.IsBetweenTrials)
        {
            _runTimer.Stop();
            if (changed)
                _viewModel.Status = progress.IsBetweenTrials ? "FEEDING TRIAL READY" : headline;
        }
    }

    private static string NurseryObjective(CampaignProgress progress) => progress.Status switch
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
        _ when progress.Objectives?.LightEntryTick is null => "Swim into the moving light.",
        _ when progress.Objectives?.FirstNaturalBirthTick is null => "Gather light energy and divide.",
        _ => $"Family sustained for {progress.FamilyCycles:N0}/{progress.FamilyCyclesRequired:N0} ticks.",
    };

    private static string CannibalObjective(CampaignProgress progress) => progress.Status switch
    {
        "won" => "Offspring protected and energy collected under competition.",
        "lost" => progress.Reason switch
        {
            "offspring_hit" or "offspring_lost" => "The offspring was not protected.",
            "target_not_observed" => "The hunter did not see the trial target.",
            "no_rival_hit" => "The rival did not compete for the stranger.",
            _ => "The hunter did not collect energy from the stranger.",
        },
        "intermission" => progress.ProtectedOffspring == true
            ? "Offspring protected. Play starts the feeding trial."
            : "Offspring trial incomplete. Play starts the feeding trial.",
        _ when progress.Cannibal?.Arm == "stranger" =>
            $"Feeding trial · {progress.Cannibal.PaidReturns:N0} energy returns",
        _ => $"Protect the offspring · {progress.CompletedTicks:N0}/{progress.Cannibal?.Horizon:N0} cycles",
    };

    private static string LeviathanObjective(CampaignProgress progress) => progress.Status switch
    {
        "won" => "The armored cell is down.",
        "lost" => progress.Reason switch
        {
            "player_defeated" => "Your starter did not survive.",
            "opponent_defeated_without_qualified_attack" => "The final attack did not qualify.",
            _ => "The armored cell survived the time limit.",
        },
        _ when progress.Leviathan?.FirstPaymentTick is null =>
            $"Collect energy through a feeding tie · {progress.CompletedTicks:N0}/{progress.Leviathan?.TickLimit:N0} cycles",
        _ => $"Drain the armored cell · {progress.Leviathan?.Opponent?.Energy:N0} energy left",
    };
}
