using Avalonia.Controls;
using Avalonia.Interactivity;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.Services;

namespace Darwinbots.Desktop.Views;

public sealed partial class MainWindow
{
    private readonly MissionPace _missionPace = new();
    private static readonly TimeSpan CampaignCycleInterval = TimeSpan.FromMilliseconds(200);
    private (CampaignMission Mission, WorkshopFounderRecipe Recipe)? _activeCampaign;
    private MissionJournal? _journal;
    private MissionJournal Journal => _journal ??= new(_storage);
    private bool _resultPresented;
    private SpeciesImport? _campaignFounder;

    private static IReadOnlyList<CampaignMission> ReadMissions() =>
        CampaignCatalog.Read(Path.Combine(AppContext.BaseDirectory, "Campaign", "m1"));

    private async void Campaign_Click(object? sender, RoutedEventArgs e) =>
        await OpenCampaignAsync(Path.Combine(AppContext.BaseDirectory, "Campaign", "m1"), sender as Button);

    private async Task OpenCampaignAsync(string catalogDirectory, Button? entry)
    {
        if (_session is not { } owner || _windowClosed || _savingLastExit || _loadingSimulation
            || _navigationInFlight || RecoveryPanel.IsVisible) return;

        var generation = _worldLoadGeneration;
        var cancellationToken = _recoveryLifetime.Token;
        var missions = CampaignCatalog.Read(catalogDirectory);
        var resumeOnCancel = _bioLabHudActive && _runTimer.IsEnabled;
        if (resumeOnCancel) Pause_Click(this, new RoutedEventArgs());
        var lobby = new CampaignLobbyWindow(missions, ClientSize);
        lobby.ShowProgress(Journal, attempt: owner.LatestSnapshot.CampaignProgress);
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
            if (!_windowClosed && resumeOnCancel && _worldLoadGeneration == generation && !IsPauseMenuOpen)
                Run_Click(this, new RoutedEventArgs());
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
                // Stage the return trip before touching the pond. Failed or cancelled
                // attempts must leave the current world and its previous return point intact.
                var parked = _bioLabHudActive && !InMission ? await ParkPondAsync(session, cancellationToken) : null;
                if (bytes is null)
                    await session.RefitCampaignAttemptAsync(draft.Dna, cancellationToken);
                else
                    await session.LoadCampaignAttemptAsync(mission.NativeScenario, bytes, mission.ExpectedSha256!,
                        draft.Dna, cancellationToken);
                if (parked is not null) _parkedPond = parked;
                _activeCampaign = (mission, recipe);
                _campaignFounder = draft;
                _resultPresented = false;
                return mission.Checkpoint;
            }, beforeLoad: session =>
            {
                if (_windowClosed || _savingLastExit || _navigationInFlight || generation != _worldLoadGeneration
                    || RecoveryPanel.IsVisible || !ReferenceEquals(owner, session))
                    throw new OperationCanceledException();
            }, cancellationToken: cancellationToken);
            if (!opened.HasValue) throw new InvalidOperationException("The pond changed. Reopen the mission.");
            if (_turbo) SetTurboMode(false);
            if (retry is null) RuntimeSpeed.SelectedIndex = 0;
            Viewport.FitWorld();
            PresentCampaignProgress(owner.LatestSnapshot.CampaignProgress);
            return $"CAMPAIGN · {mission.Title}";
        }, null);
        workshop.UseMissionStarter(mission, retry, refit);
        workshop.UseDraftLibrary(_storage);
        if (await workshop.ShowDialog<bool>(this))
        {
            _viewModel.Status = workshop.ResultMessage;
            if (_bioLabHudActive && !_windowClosed)
            {
                Viewport.Focus();
                Run_Click(this, new RoutedEventArgs());
            }
        }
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
            "pandemic" => "Pandemic",
            "symbiosis" => "Symbiosis",
            _ => null,
        };
        Hud.ReturnPond.IsVisible = progress is not null && _parkedPond is not null;
        Hud.NewPond.IsVisible = Hud.SavePond.IsVisible = Hud.LoadPond.IsVisible = progress is null;
        Hud.PauseTitle.Text = progress switch
        {
            null => "Pond paused",
            { Status: "won" } => "Mission complete",
            { IsFinished: true } => "Attempt ended",
            _ => "Mission paused",
        };
        Hud.Resume.Content = progress is { IsFinished: true } ? "View results" : "Resume";
        MissionReturnButton.IsVisible = progress is { IsFinished: true } && Hud.ReturnPond.IsVisible;
        MissionReturnButton.Content = progress is { Status: "won" } && _campaignFounder is not null
            ? "Visit winner in Bestiary" : "Return to pond";
        var wasVisible = CampaignProgressOverlay.IsVisible;
        CampaignProgressOverlay.IsVisible = title is not null;
        if (wasVisible != CampaignProgressOverlay.IsVisible)
        {
            _missionPace.Reset();
            UpdateRunTimerInterval();
        }
        if (title is null || progress is null)
        {
            _activeCampaign = null;
            _campaignFounder = null;
            _resultPresented = false;
            return;
        }
        CampaignListButton.IsVisible = progress.IsFinished;
        CampaignProgressOverlay.MaxHeight = Math.Max(220, ClientSize.Height - 102);
        CampaignPhase.Text = progress.Status switch
        {
            "won" => "MISSION COMPLETE",
            "lost" or "invalid" => "ATTEMPT ENDED",
            "intermission" => "YOUR MOVE",
            _ when progress.Deadline > 0 => $"CYCLE  {progress.CompletedTicks:N0} / {progress.Deadline:N0}",
            _ => $"MISSION    /    CYCLE {progress.CompletedTicks:N0}",
        };
        var (value, goal) = progress switch
        {
            { Culture: { } c } => ((double)c.PhaseTicks, (double)c.PhaseLimit),
            { Fen: { } f } when f.Phase == "cultivate" => (f.WestCrates + f.EastCrates, f.CratesPerBank * 2.0),
            { Cannibal: { } c } => (progress.CompletedTicks, (double)c.Horizon),
            { Extraction: not null } => (progress.CompletedTicks, (double)progress.ExtractionLimit),
            { Leviathan: { } l } => (progress.CompletedTicks, (double)l.TickLimit),
            _ => (progress.FamilyCycles, (double)progress.FamilyCyclesRequired),
        };
        CampaignMeter.IsVisible = goal > 0 && !progress.IsFinished && !progress.IsBetweenTrials;
        if (CampaignMeter.IsVisible)
        {
            CampaignMeter.Maximum = goal;
            CampaignMeter.Value = Math.Min(value, goal);
        }
        var refit = progress.CanRefitStage;
        if (progress.Fen is null)
        {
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
        }
        CampaignReviseButton.Content = refit ? "Refit for this stage" : "Revise draft";
        PresentFenControls(progress);
        CampaignProgressOverlay.Width = progress.Fen is { Phase: "cultivate" } ? 320 : 282;
        CampaignProgressOverlay.HorizontalAlignment = progress.Fen is { Phase: "cultivate" }
            ? Avalonia.Layout.HorizontalAlignment.Center : Avalonia.Layout.HorizontalAlignment.Right;
        CampaignProgressOverlay.VerticalAlignment = progress.Fen is { Phase: "crossing" or "station" or "final_reach" or "arrival", Route: "south" }
            ? Avalonia.Layout.VerticalAlignment.Top : Avalonia.Layout.VerticalAlignment.Bottom;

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
                "pandemic" => PandemicObjective(progress),
                "symbiosis" => SymbiosisObjective(progress),
                _ => "",
            };
        var changed = !wasVisible || CampaignProgressTitle.Text != headline || CampaignProgressObjective.Text != objective;
        CampaignProgressTitle.Text = headline;
        CampaignProgressObjective.Text = objective;
        if (progress.IsFinished || progress.IsBetweenTrials)
        {
            _missionPace.Reset();
            _runTimer.Stop();
            if (Hud.RestoreHud.IsVisible) Hud.ToggleControls();
            if (progress.IsFinished && !_resultPresented)
            {
                _resultPresented = true;
                if (progress.Status == "won" && _activeCampaign is { } attempt && attempt.Mission.Id == progress.Scenario)
                {
                    Journal.MarkCleared(attempt.Mission, _campaignFounder);
                    Hud.Notify(Journal.Error ?? $"{attempt.Recipe.Name} joined your Bestiary.");
                    BioLabAudioEngine.Shared.PlaySfx(BioLabSfxKind.Birth);
                }
            }
            if (changed)
                _viewModel.Status = progress.IsBetweenTrials ? "CAMPAIGN STAGE READY" : headline;
        }
        RefreshTransport();
    }

    private static string PandemicObjective(CampaignProgress progress) => progress.Status switch
    {
        "won" when progress.Vectors == 0 => "Your colony cleared the outbreak and kept two survivors.",
        "won" => $"{progress.ProtectedCells} cells protected. You held the line for {progress.FamilyCycles:N0} cycles.",
        "lost" when progress.Reason == "player_extinct" => "The outbreak wiped out your colony. Try growing slime sooner.",
        "lost" when progress.MaxSlime < progress.RequiredSlime => $"The outbreak persisted. Build at least {progress.RequiredSlime} slime on two cells.",
        "lost" => "Your protection lapsed. Try building a thicker coat before dividing.",
        _ => $"Keep {progress.MinimumSurvivors} cells at {progress.RequiredSlime} slime or clear the outbreak.\n" +
            $"Protected {progress.ProtectedCells}  ·  Held {progress.FamilyCycles}/{progress.FamilyCyclesRequired}" +
            (progress.CompletedTicks == 0 ? "" : $"\nInfected cells left  {progress.Vectors}"),
    };

    private static string SymbiosisObjective(CampaignProgress progress) => progress.Status switch
    {
        "won" => $"Your colony rode the current together for {progress.FamilyCycles} cycles.",
        "lost" when progress.Reason == "player_extinct" => "The colony died out. Try sharing energy across the tie.",
        "lost" => "The bond did not hold. Use an energy tie that shares with kin so the pair will connect.",
        _ when progress.PeakHardenedTies == 0 => "Form a tie between two cells. Keep it connected until it hardens.",
        _ => $"Keep the bond intact in the current.\nHeld {progress.FamilyCycles}/{progress.FamilyCyclesRequired} cycles",
    };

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
            "offspring_hit" or "offspring_lost" => "Your hunter attacked its own family. Spare signal 73 and save the feeding shot for a stranger.",
            "target_not_observed" => "Your hunter lost sight of its target. Reduce its approach speed to keep the target in front.",
            "no_rival_hit" => "The rival did not compete for the stranger.",
            _ => "Your hunter missed the stranger. Check kin recognition and try firing from farther away.",
        },
        "intermission" when progress.NextAction == "enter_contested_lane" =>
            "Kin spared and feeding confirmed. In the next lane the rival is closer to the stranger and shoots twice as often.",
        "intermission" => progress.ProtectedOffspring == true
            ? "Offspring protected. Next, test the same hunter against a stranger."
            : "Offspring trial incomplete. Test the same DNA against a stranger next.",
        _ when progress.Cannibal?.Arm == "stranger" =>
            $"Feeding · {progress.Cannibal.PaidReturns:N0}/{progress.RequiredReturns:N0} returns · {progress.Cannibal.RivalHits:N0} rival hits",
        _ => $"Protect the offspring · {progress.CompletedTicks:N0}/{progress.Cannibal?.Horizon:N0} cycles",
    };

    private static string LeviathanObjective(CampaignProgress progress) => progress.Status switch
    {
        "won" => progress.Extraction is { } extracted
            ? $"Your cell reached the bank with {extracted.Energy:N0} energy." : "The armored cell is down.",
        "intermission" when progress.NextAction == "enter_armored_channel" =>
            "Your feeding route paid. The next target is farther away, has more energy, and shoots back.",
        "intermission" when progress.NextAction == "begin_extraction" =>
            "Target defeated. Set the survivor’s bearing toward the extraction bank. Its own genes must get it there.",
        "lost" => progress.Reason switch
        {
            "player_defeated" => "Your cell ran out of energy. Try a stronger draining tie.",
            "opponent_defeated_without_qualified_attack" => "The final attack did not qualify.",
            "insufficient_extraction_reserve" => "Your starter reached the bank with too little energy.",
            "extraction_deadline" => "Your cell did not reach the bank. Equip movement before entering the channel.",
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
