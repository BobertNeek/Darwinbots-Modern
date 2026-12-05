using Avalonia.Controls;
using Avalonia.Interactivity;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.Services;

namespace Darwinbots.Desktop.Views;

public sealed partial class MainWindow
{
    private static readonly TimeSpan CampaignCycleInterval = TimeSpan.FromMilliseconds(200);
    private (CampaignMission Mission, WorkshopFounderRecipe Recipe)? _activeCampaign;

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
            await OpenCampaignWorkshopAsync(mission, owner, generation, cancellationToken);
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

    private async void ReviseCampaign_Click(object? sender, RoutedEventArgs e)
    {
        if (_activeCampaign is not { } current || _session is not { } owner
            || owner.LatestSnapshot.CampaignProgress is null || _windowClosed || _savingLastExit
            || _loadingSimulation || _navigationInFlight || RecoveryPanel.IsVisible
            || OwnedWindows.OfType<BotWorkshopWindow>().Any(window => window.IsVisible))
            return;

        _viewModel.Status = PauseSimulation().Status;
        try
        {
            var refit = owner.LatestSnapshot.CampaignProgress?.CanRefitStage == true;
            await OpenCampaignWorkshopAsync(current.Mission, owner, _worldLoadGeneration,
                _recoveryLifetime.Token, current.Recipe, refit);
        }
        catch (OperationCanceledException) { }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException)
        {
            if (!_windowClosed) _viewModel.Status = $"CAMPAIGN COULD NOT RESTART · {error.Message}";
        }
    }

    private async Task OpenCampaignWorkshopAsync(CampaignMission mission, SimulationSession owner,
        int generation, CancellationToken cancellationToken, WorkshopFounderRecipe? retry = null, bool refit = false)
    {
        var bytes = refit ? null : await mission.ReadCheckpointAsync(cancellationToken);
        var workshop = new BotWorkshopWindow(async (draft, recipe) =>
        {
            var opened = await LoadSimulationCoreAsync(async session =>
            {
                if (bytes is null)
                    await session.RefitCampaignAttemptAsync(draft.Dna, cancellationToken);
                else
                    await session.LoadCampaignAttemptAsync(mission.NativeScenario, bytes, mission.ExpectedSha256!,
                        draft.Dna, cancellationToken);
                _activeCampaign = (mission, recipe);
                return mission.Checkpoint;
            }, beforeLoad: session =>
            {
                if (_windowClosed || _savingLastExit || _navigationInFlight || generation != _worldLoadGeneration
                    || RecoveryPanel.IsVisible || !ReferenceEquals(owner, session))
                    throw new OperationCanceledException();
            }, cancellationToken: cancellationToken);
            if (!opened.HasValue) throw new InvalidOperationException("The pond changed. Reopen the mission.");
            if (_turbo) SetTurboMode(false);
            PresentCampaignProgress(owner.LatestSnapshot.CampaignProgress);
            return $"CAMPAIGN · {mission.Title}";
        }, null);
        workshop.UseMissionStarter(mission.Restrictions, retry, refit);
        workshop.UseDraftLibrary(_storage);
        if (await workshop.ShowDialog<bool>(this))
            _viewModel.Status = workshop.ResultMessage;
    }

    private async void ContinueCampaign_Click(object? sender, RoutedEventArgs e) =>
        await ContinueCampaignAsync();

    private async Task ContinueCampaignAsync()
    {
        if (_session is not { } owner || _windowClosed || _savingLastExit || _loadingSimulation
            || _navigationInFlight || RecoveryPanel.IsVisible) return;
        if (owner.LatestSnapshot.CampaignProgress?.Fen is { } fen)
        {
            var next = fen.RetryAvailable ? "retry" : fen.Phase switch
            {
                "station" => "leave_station",
                "arrival" => "open_marsh",
                _ => null,
            };
            if (next is null)
                _viewModel.Status = "SELECT A LIVING DAUGHTER IN THE POND, THEN CHOOSE A ROUTE";
            else
                await UseFenActionAsync(new(next), resume: true);
            return;
        }

        var generation = _worldLoadGeneration;
        var cancellationToken = _recoveryLifetime.Token;
        try
        {
            var opened = await LoadSimulationCoreAsync(async session =>
            {
                await session.ContinueCampaignAttemptAsync(cancellationToken);
                return _activeCampaign?.Mission.Checkpoint;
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
            if (!_windowClosed) _viewModel.Status = $"CAMPAIGN STAGE COULD NOT START · {error.Message}";
        }
    }

    private void PresentCampaignProgress(CampaignProgress? progress)
    {
        var title = progress?.Scenario switch
        {
            "nursery" => "The Nursery",
            "cannibal" => "The Cannibal Problem",
            "leviathan" => "The Armored Leviathan",
            "divided_fen" => "The Divided Fen",
            _ => null,
        };
        var wasVisible = CampaignProgressOverlay.IsVisible;
        CampaignProgressOverlay.IsVisible = title is not null;
        if (wasVisible != CampaignProgressOverlay.IsVisible) UpdateRunTimerInterval();
        if (title is null || progress is null) return;
        var refit = progress.CanRefitStage;
        CampaignContinueButton.IsVisible = progress.IsBetweenTrials || refit;
        CampaignContinueButton.Content = (progress.NextAction ?? progress.Culture?.Phase) switch
        {
            "ready_for_blackout" => "Begin blackout",
            "ready_for_recovery" => "Restore the light",
            "enter_contested_lane" => "Enter contested lane",
            "enter_armored_channel" => "Enter armored channel",
            "begin_extraction" => "Set extraction bearing",
            "retry_contested_lane" => "Retry this lane",
            "retry_armored_channel" => "Retry the channel",
            _ => "Start feeding trial",
        };
        CampaignReviseButton.IsVisible = _activeCampaign is not null;
        CampaignReviseButton.Content = refit ? "Refit for this stage" : "Revise draft";
        PresentFenControls(progress);
        CampaignProgressOverlay.IsHitTestVisible = CampaignContinueButton.IsVisible || CampaignReviseButton.IsVisible || FenActions.IsVisible;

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
                "nursery" => progress.Culture is { } culture ? CultureObjective(progress, culture) : NurseryObjective(progress),
                "cannibal" => CannibalObjective(progress),
                "leviathan" => LeviathanObjective(progress),
                "divided_fen" => FenObjective(progress),
                _ => "",
            };
        var changed = !wasVisible || CampaignProgressTitle.Text != headline || CampaignProgressObjective.Text != objective;
        CampaignProgressTitle.Text = headline;
        CampaignProgressObjective.Text = objective;
        if (progress.IsFinished || progress.IsBetweenTrials)
        {
            _runTimer.Stop();
            if (changed)
                _viewModel.Status = progress.IsBetweenTrials ? "CAMPAIGN STAGE READY" : headline;
        }
    }

    private static string CultureObjective(CampaignProgress progress, NurseryCultureProgress culture) => progress.Status switch
    {
        "won" => $"Culture recovered · {culture.Living:N0} relatives alive with {culture.ReserveRecovered:N0} energy restored.",
        "lost" => progress.Reason switch
        {
            "colony_too_small_for_blackout" => $"Only {culture.Living:N0} relatives. Check the light path, division threshold and offspring share.",
            "colony_lost_during_blackout" => "Fewer than three cells survived the blackout. Try saving more energy before dividing.",
            "colony_did_not_recover" => "The colony did not rebuild its energy reserve after the lamp came back.",
            "natural_birth_before_enough_measured_solar" => "The founder divided before storing enough light energy. Raise the division threshold.",
            "shots_or_tie_feeding_not_allowed" => "This culture prohibits shots and feeding ties.",
            _ => "The culture died out.",
        },
        _ => culture.Phase switch
        {
            "ready_for_blackout" => $"{culture.Living:N0} relatives grew in light. The cold blackout costs {culture.ExtraUpkeep:N0} extra energy per cell each cycle.",
            "blackout" => $"Blackout · keep three alive. {culture.Living:N0} alive · {culture.PhaseTicks:N0}/{culture.PhaseLimit:N0} cycles.",
            "ready_for_recovery" => $"{culture.Living:N0} cells survived. Restore the lamp to test whether they can grow again.",
            "recovery" => $"Recovery · {culture.Living:N0}/{culture.TargetPopulation:N0} alive · {culture.ReserveRecovered:N0}/{culture.ReserveRequired:N0} energy restored.",
            _ when progress.Objectives?.LightEntryTick is null => "Swim east into the moving light before dividing.",
            _ => $"Grow the culture · {culture.Living:N0}/{culture.TargetPopulation:N0} relatives · {culture.PhaseTicks:N0}/{culture.PhaseLimit:N0} cycles.",
        },
    };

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
        "intermission" when progress.NextAction == "enter_contested_lane" =>
            "Kin spared and feeding confirmed. In the next lane the rival is closer to the stranger and shoots twice as often.",
        "intermission" => progress.ProtectedOffspring == true
            ? "Offspring protected. Play starts the feeding trial."
            : "Offspring trial incomplete. Play starts the feeding trial.",
        _ when progress.Cannibal?.Arm == "stranger" =>
            $"Feeding · {progress.Cannibal.PaidReturns:N0}/{progress.RequiredReturns:N0} returns · {progress.Cannibal.RivalHits:N0} rival hits",
        _ => $"Protect the offspring · {progress.CompletedTicks:N0}/{progress.Cannibal?.Horizon:N0} cycles",
    };

    private static string LeviathanObjective(CampaignProgress progress) => progress.Status switch
    {
        "won" => progress.Extraction is { } extracted
            ? $"The starter reached the bank with {extracted.Energy:N0} energy." : "The armored cell is down.",
        "intermission" when progress.NextAction == "enter_armored_channel" =>
            "Your feeding route paid. The next target is farther away, has more energy, and shoots back.",
        "intermission" when progress.NextAction == "begin_extraction" =>
            "Target defeated. Set the survivor’s bearing toward the extraction bank. Its own genes must get it there.",
        "lost" => progress.Reason switch
        {
            "player_defeated" => "Your starter did not survive.",
            "opponent_defeated_without_qualified_attack" => "The final attack did not qualify.",
            "insufficient_extraction_reserve" => "Your starter reached the bank with too little energy.",
            "extraction_deadline" => "The starter did not reach the bank. Equip movement before entering the channel.",
            _ => "The armored cell survived the time limit.",
        },
        _ when progress.Extraction is { } extraction =>
            $"Extract · {Math.Abs(extraction.DestinationX - extraction.PlayerX):N0} to the bank · {extraction.Energy:N0} energy · {progress.CompletedTicks:N0}/{progress.ExtractionLimit:N0} cycles",
        _ when progress.Leviathan is { FirstPaymentTick: null, CounterpoisonHit: true } =>
            $"Counterpoison hit. Watch the shell or attach a tie · {progress.CompletedTicks:N0}/{progress.Leviathan.TickLimit:N0} cycles",
        _ when progress.Leviathan is { FirstPaymentTick: null, TiePresent: true } =>
            $"Tie attached. Wait for the first transfer · {progress.CompletedTicks:N0}/{progress.Leviathan.TickLimit:N0} cycles",
        _ when progress.Leviathan?.FirstPaymentTick is null =>
            $"Close the distance and get a paid return · {progress.CompletedTicks:N0}/{progress.Leviathan?.TickLimit:N0} cycles",
        _ => $"Drain the armored cell · {progress.Leviathan?.Opponent?.Energy:N0} energy left",
    };
}
