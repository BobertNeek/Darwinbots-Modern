using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Darwinbots.Desktop.Controls;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.Core.LegacyMenus;
using Darwinbots.Desktop.Services;

namespace Darwinbots.Desktop.Views;

public sealed partial class MainWindow
{
    private readonly AutoDirectorCamera _autoDirector = new();
    private bool _bioLabHudActive;
    private bool _hyperWarpSuspendsViewport;
    private bool _syncingAudio;
    private bool _pauseMenuWasRunning;
    private CampaignMission? _openingMission;
    private Action<Window>? _present;
    private bool _runOnOpen;
    private bool _startOnGpu;
    private bool InMission => _session?.LatestSnapshot.CampaignProgress is not null;
    public bool IsBioLabHudActive => _bioLabHudActive;
    public bool IsPauseMenuOpen => Hud.MenuOverlay.IsVisible;

    internal void EnterPond(Action<Window> present, bool guide = false, CampaignMission? mission = null, bool run = false, bool gpu = false)
    {
        if (_bioLabHudActive) return;
        _present = present;
        StartupRestoreFailed ??= reason => ReturnHome($"Couldn’t open the pond. {reason}");
        if (_session is null) _viewModel.ClearSelection();
        _runOnOpen = guide || run;
        _startOnGpu = gpu;
        _openingMission = mission;
        _bioLabHudActive = true;
        Title = "Darwinbots";
        Hud.IsVisible = true;
        Viewport.ContextMenu = null;
        Viewport.DarkFieldBackdrop = true;
        Viewport.ShowSelectionDiagnostics = false;
        // An invisible menu still registers its HotKeys on the window (including F1).
        // Detach it so only the player's bindings can launch commands.
        var root = (Grid)HistoricMenuBar.Parent!;
        root.RowDefinitions[0].Height = new GridLength(0);
        root.Children.Remove(HistoricMenuBar);
        HistoricMenuBar.IsVisible = RuntimeToolbarShell.IsVisible = CameraToolsPanel.IsVisible = false;
        SpeciesPanel.IsVisible = OrganismPanel.IsVisible = LabInstruments.IsVisible = LabStatusStrip.IsVisible = false;
        MainSurfaceGrid.ColumnDefinitions = new("0,*,0");
        MainSurfaceGrid.RowDefinitions = new("0,0,*,0,0,0");
        PlayfieldPanel.Margin = new Thickness(0);
        PlayfieldPanel.BorderThickness = new Thickness(0);
        PlayfieldPanel.CornerRadius = new CornerRadius(0);
        PlayfieldPanel.Classes.Remove("compactPlay");
        Grid.SetColumnSpan(PlayfieldPanel, 1);
        if (_session is { } session) UpdateBioLabHudSnapshot(session.LatestSnapshot);
        SetDishTool(DishToolMode.None);
        ApplyLiveGraphicsPreferences();
        RefreshTransport();
        if (guide && !Journal.HasBloomed && GamePreferences.Interface.HudPreset != HudPresetOption.Minimal
            && GamePreferences.Interface.ShowContextualTips) BeginFieldGuide();
    }

    private async Task StartPlayerSessionAsync()
    {
        if (_openingMission is { } mission && _session is { } owner)
        {
            _openingMission = null;
            try
            {
                await OpenCampaignWorkshopAsync(mission, owner, _worldLoadGeneration, _recoveryLifetime.Token);
                if (_activeCampaign is null && !_windowClosed) ReturnHome();
            }
            catch (OperationCanceledException) { }
            catch (Exception error) { ReturnHome($"Could not start {mission.Title}. {error.Message}"); }
            return;
        }
        if (_runOnOpen && !_windowClosed)
        {
            if (_startOnGpu) await ToggleGpuTurboModeAsync();
            if (_windowClosed) return;
            Viewport.FitWorld();
            Run_Click(this, new RoutedEventArgs());
        }
        RefreshTransport();
        if (!_windowClosed && !IsPauseMenuOpen && !RecoveryPanel.IsVisible) Viewport.Focus();
    }

    private void ReturnHome(string? error = null)
    {
        if (_windowClosed || _savingLastExit || _navigationInFlight || _present is null) return;
        _runTimer.Stop();
        var home = new PondHomeWindow(_storage, _present, error);
        _present(home);
        home.Show();
        _skipLastExitCheckpoint = true;
        Close();
    }

    private void InitializeBioLabHud()
    {
        Viewport.DishToolApplied += ApplyDishTool;
        FenDonorSelector.SelectionChanged += (_, _) =>
        {
            if (FenDonorSelector.SelectedItem is not FenDonor donor
                || _session?.LatestSnapshot.CampaignProgress?.Fen?.Phase != "launch") return;
            _viewModel.Select(donor.Key);
            Viewport.SelectKey(donor.Key);
        };
        Viewport.FollowingChanged += following =>
        {
            _following = following;
            UpdateBioLabFollowButton(following);
        };
        Viewport.WorldClicked += _ =>
        {
            if (!_bioLabHudActive) return;
            Viewport.StopFollowing();
            Hud.CloseCell();
            Hud.ShowLab(false);
        };
        GamePreferences.Changed += ApplyLiveGraphicsPreferences;
        Activated += (_, _) => UpdateRunTimerInterval();
        Deactivated += (_, _) => UpdateRunTimerInterval();
        Closed += (_, _) => GamePreferences.Changed -= ApplyLiveGraphicsPreferences;
        _viewModel.PropertyChanged += (_, e) =>
        {
            if (!_bioLabHudActive || !_controlsReady) return;
            if (e.PropertyName == nameof(_viewModel.Status))
            {
                RefreshTransport();
                var status = _viewModel.Status;
                if (status.Contains("failed", StringComparison.OrdinalIgnoreCase)
                    || status.Contains("error", StringComparison.OrdinalIgnoreCase)
                    || status is "LOADED" || status.StartsWith("SAVED", StringComparison.OrdinalIgnoreCase)
                    || status.StartsWith("Released ", StringComparison.Ordinal))
                    Hud.Notify(status);
            }
        };

        Hud.VisibilityChangedByPlayer += visible =>
        {
            CampaignProgressOverlay.Opacity = visible ? 1 : 0;
            CampaignProgressOverlay.IsHitTestVisible = visible;
        };
        Hud.Lab.Click += (_, _) =>
        {
            var opening = !Hud.LabPanel.IsVisible;
            if (opening && Viewport.ActiveDishTool != DishToolMode.None) SetDishTool(DishToolMode.None);
            Hud.ShowLab(opening);
        };
        Hud.PlayPause.Click += (_, _) => TogglePlayback();
        Hud.Step.Click += (_, e) => Step_Click(this, e);
        Hud.BioLabSpeedButton.Click += (_, _) => RuntimeSpeed.SelectedIndex = (RuntimeSpeed.SelectedIndex + 1) % 4;
        Hud.BioLabGpuTurboPondButton.Click += GpuTurboPond_Click;
        ToolTip.SetTip(Hud.BioLabGpuTurboPondButton,
            "Run parallel simulation on your GPU. Best for large ponds. Some DNA behaves differently. Click again to return to CPU.");
        Hud.BioLabFastModeToggle.IsCheckedChanged += (_, e) =>
        {
            if ((Hud.BioLabFastModeToggle.IsChecked == true) != _fastMode) ToolbarFast_Click(this, e);
        };
        Hud.BioLabAutoDirectorToggle.IsCheckedChanged += (_, _) =>
        {
            if (Hud.BioLabAutoDirectorToggle.IsChecked == true)
            {
                Viewport.StopFollowing();
                if (_session is { } session) ApplyAutoDirector(session.LatestSnapshot);
            }
            else
            {
                _autoDirector.Reset();
                Hud.DirectorHeadline.IsVisible = false;
            }
        };
        Hud.ZoomIn.Click += ZoomIn_Click;
        Hud.ZoomOut.Click += ZoomOut_Click;
        Hud.Fit.Click += (_, _) => FitPond();
        Hud.BioLabFollowButton.Click += Follow_Click;
        Hud.FindChild.Click += (_, _) =>
        {
            if (_session is { } session && _viewModel.SelectedOrganism is { } cell
                && PhylogenyModel.LatestLivingChild(session.LatestSnapshot, cell) is { } child)
            {
                FollowEvolutionCell(child, "Following offspring");
                PresentSelection();
            }
        };
        Hud.VisionChanged += shown => Viewport.SetRetinalInspection(shown, trackSelection: false);
        Hud.EditDna.Click += EditDna_Click;
        Hud.Splice.Click += (_, _) => OpenGeneSplicer();
        Hud.Card.Click += async (_, _) => await ExportSelectedGeneCardAsync();
        Hud.Inspect.Click += (_, _) => SetDishTool(DishToolMode.None);
        Hud.Feed.Click += (_, _) => SetDishTool(DishToolMode.NutrientDropper);
        Hud.Mutate.Click += (_, _) => SetDishTool(DishToolMode.MutagenBrush);
        Hud.VerticalWall.IsCheckedChanged += (_, _) =>
        {
            Viewport.VerticalWall = Hud.VerticalWall.IsChecked == true;
            Viewport.InvalidateVisual();
        };
        Hud.Barrier.Click += (_, _) => SetDishTool(DishToolMode.QuarantineBarrier);
        Hud.Habitat.Click += (_, _) => SetDishTool(DishToolMode.Habitat);
        Hud.Done.Click += (_, _) => SetDishTool(DishToolMode.None);
        Hud.BrushRadius.ValueChanged += (_, _) => RefreshBrush();
        foreach (var button in Hud.Habitats.Children.OfType<Button>())
            button.Click += (_, _) => ChooseHabitat((string)button.Tag!);
        Hud.UndoPlacement.Click += async (_, _) => await UndoPlacementAsync();
        Hud.Build.Click += BuildFounder_Click;
        Hud.Workshop.Click += BuildFounder_Click;
        Hud.Splicer.Click += (_, _) => OpenGeneSplicer();
        Hud.Bestiary.Click += (_, _) => OpenHallOfFame();
        Hud.ImportCard.Click += async (_, _) =>
        {
            try { await ImportGeneCardToPondAsync(); }
            catch (Exception error) { Hud.Notify($"Couldn’t import this cell. {error.Message}"); }
        };
        Hud.ImportDna.Click += async (_, _) => await ImportPondDnaAsync();
        Hud.Observatory.Click += (_, _) => OpenEvolutionObservatory();
        Hud.League.Click += (_, _) => OpenLeagueArena();
        Hud.PondSettings.Click += LiveAdvanced_Click;
        Hud.ShowGuide.Click += (_, _) => BeginFieldGuide();
        Hud.DismissGuide.Click += (_, _) => DismissFieldGuide();
        Hud.GuideAction.Click += (_, _) => GuideAction();
        Hud.BioLabAudioMuteToggle.IsCheckedChanged += (_, _) =>
        {
            if (_syncingAudio) return;
            GamePreferences.UpdateAudio(GamePreferences.Audio with { MasterMuted = Hud.BioLabAudioMuteToggle.IsChecked != true }, persist: false);
        };
        Hud.BioLabMenuButton.Click += (_, _) => TogglePauseMenu();
        Hud.Resume.Click += (_, _) => SetPauseMenuOpen(false);
        Hud.Settings.Click += (_, _) => OpenGameSettingsFromHud();
        Hud.SavePond.Click += (_, e) => { LeaveMenuPaused(); Save_Click(this, e); };
        Hud.LoadPond.Click += (_, e) => { LeaveMenuPaused(); Load_Click(this, e); };
        Hud.ReturnPond.Click += async (_, _) =>
        {
            LeaveMenuPaused();
            await RestorePondAsync(null);
        };
        Hud.NewPond.Click += async (_, _) =>
        {
            LeaveMenuPaused();
            var result = await ReplaceSimulationAsync(false, OpeningPond.Create(_globalSettings));
            if (!result.Succeeded) Hud.Notify(result.Status);
        };
        Hud.Missions.Click += (_, e) => { LeaveMenuPaused(); Campaign_Click(null, e); };
        Hud.Home.Click += (_, _) => ReturnHome();
        Hud.Quit.Click += (_, _) => Close();
        ApplyLiveGraphicsPreferences();
    }

    private void PresentSelection()
    {
        if (_session is null || !_bioLabHudActive) return;
        Hud.PresentCell(_session.LatestSnapshot, _viewModel.SelectedOrganism, selected: true);
        if (_session.LatestSnapshot.CampaignProgress?.Fen?.Phase == "launch" &&
            FenDonorSelector.ItemsSource is FenDonor[] donors &&
            donors.FirstOrDefault(d => d.Key == _viewModel.SelectedKey) is { } selected)
            FenDonorSelector.SelectedItem = selected;
        if (_viewModel.SelectedOrganism is { Exists: true, IsCorpse: false } cell) GuideSelected(cell);
        BioLabAudioEngine.Shared.PlaySfx(BioLabSfxKind.CellSelect, volume: .55f);
    }

    private void FitPond()
    {
        Hud.BioLabAutoDirectorToggle.IsChecked = false;
        Viewport.StopFollowing();
        Viewport.FitWorld();
    }

    private void TogglePlayback()
    {
        if (_runTimer.IsEnabled)
        {
            BioLabAudioEngine.Shared.PlaySfx(BioLabSfxKind.TransportPause);
            Pause_Click(this, new RoutedEventArgs());
        }
        else if (_session is not null)
        {
            BioLabAudioEngine.Shared.PlaySfx(BioLabSfxKind.TransportPlay);
            Run_Click(this, new RoutedEventArgs());
        }
        Viewport.Focus();
    }

    private void RefreshTransport()
    {
        if (!_bioLabHudActive) return;
        if (!_runTimer.IsEnabled) _missionPace.Reset();
        var waiting = _session?.LatestSnapshot.CampaignProgress is { IsFinished: true } or { IsBetweenTrials: true };
        Hud.ShowTransport(_runTimer.IsEnabled, _startupComplete && !waiting,
            _gpuTurboToggleInFlight || _loadingSimulation);
    }

    public void TogglePauseMenu() => SetPauseMenuOpen(!IsPauseMenuOpen);

    private void LeaveMenuPaused()
    {
        _pauseMenuWasRunning = false;
        SetPauseMenuOpen(false);
    }

    public void SetPauseMenuOpen(bool open)
    {
        if (IsPauseMenuOpen == open) return;
        Hud.MenuOverlay.IsVisible = open;
        Hud.ControlsLayer.IsEnabled = !open;
        Viewport.IsEnabled = !open;
        CampaignProgressOverlay.IsEnabled = !open;
        if (open)
        {
            _pauseMenuWasRunning = _runTimer.IsEnabled;
            Pause_Click(this, new RoutedEventArgs());
            Hud.Resume.Focus();
            BioLabAudioEngine.Shared.PlaySfx(BioLabSfxKind.TransportPause, volume: .7f);
        }
        else
        {
            Viewport.Focus();
            if (_pauseMenuWasRunning && _session is not null)
                Run_Click(this, new RoutedEventArgs());
            _pauseMenuWasRunning = false;
        }
    }

    private void UpdateBioLabFollowButton(bool following)
    {
        if (following) Hud.BioLabAutoDirectorToggle.IsChecked = false;
        Hud.BioLabFollowButton.Content = following ? "Unfollow" : "Follow";
    }

    private void ApplyLiveGraphicsPreferences()
    {
        var gfx = GamePreferences.Graphics;
        var acc = GamePreferences.Accessibility;
        Viewport.DishBrightness = GamePreferences.Display.BrightnessPercent / 100.0;
        Viewport.RenderSkins = gfx.OrganicMicroscopy;
        Viewport.AmbientWaterMotion = gfx.AmbientWaterMotion && !acc.DisableFluidShimmer;
        Viewport.ShowShotImpacts = gfx.ShowShotImpacts && !acc.DisableImpactFlashes;
        Viewport.ShowSelectedVision = gfx.ShowVisionCones;
        Viewport.ShowDeathPoffs = gfx.ShowDeathPoffs;
        Viewport.ShowResourceGauges = gfx.ShowResourceGauges;
        Viewport.ShowVignette = gfx.ShowVignette;
        Viewport.DisableCellPulse = acc.DisableCellPulse;
        Viewport.HighContrastMode = acc.HighContrastMode;
        Viewport.ColorblindMode = acc.ColorblindMode;
        Hud.SetLayout(GamePreferences.Interface);
        _syncingAudio = true;
        Hud.BioLabAudioMuteToggle.IsChecked = !GamePreferences.Audio.MasterMuted;
        Hud.BioLabAudioMuteToggle.Content = GamePreferences.Audio.MasterMuted ? "Muted" : "Audio on";
        _syncingAudio = false;
        UpdateRunTimerInterval();
    }

    private void UpdateBioLabHudSnapshot(EngineSnapshot snapshot)
    {
        BioLabAudioEngine.Shared.ObserveSnapshot(snapshot);
        UpdatePondPlayback(snapshot);
        if (!_bioLabHudActive) return;
        if (!InMission && !_hyperWarpSuspendsViewport) _pondTimeline.Record(snapshot);
        RefreshTransport();
        if (Hud.BioLabAutoDirectorToggle.IsChecked == true) ApplyAutoDirector(snapshot);
        Hud.PresentCell(snapshot, _viewModel.SelectedOrganism);
        UpdateFieldGuide(snapshot);
    }

    private void ApplyAutoDirector(EngineSnapshot snapshot)
    {
        if (_autoDirector.Update(snapshot) is not { } target) return;
        Viewport.ApplyDirectorTarget(target);
        Hud.DirectorHeadline.Text = target.Headline.Replace("AUTO-DIRECTOR", "AUTO-CAM", StringComparison.OrdinalIgnoreCase);
        Hud.DirectorHeadline.IsVisible = true;
    }

    private async void OpenGameSettingsFromHud()
    {
        try
        {
            var result = await OpenGlobalSettingsCommandAsync();
            if (!result.Canceled)
                _viewModel.Status = result.Status;
        }
        catch (Exception ex)
        {
            _viewModel.Status = $"Settings error: {ex.Message}";
        }
    }

    private void OpenGeneSplicer() => OpenFieldLab(session => new GeneSplicerWindow(session, _viewModel.SelectedKey));

    private void OpenHallOfFame(string? missionId = null) => OpenFieldLab(session => new HallOfFameWindow(session, async (specimen, dna) =>
    {
        try
        {
            var analysis = DnaStaticAnalyzer.Analyze(dna);
            var payload = new GeneCardPayload(
                specimen.Name, specimen.Archetype, specimen.Author, specimen.IsVegetable,
                specimen.AccentArgb, specimen.ReleaseEnergy, 1_000, 0, 0,
                analysis.BasePairs, analysis.Genes.Count, 1, 0, dna, specimen.Summary);
            await SaveGeneCardPngAsync(payload);
        }
        catch (Exception error) { Hud.Notify($"Couldn’t save the gene card. {error.Message}"); }
    }, Journal.Winners(ReadMissions()).OrderByDescending(s => s.Id == $"winner-{missionId}").ToArray()));

    private PondTimeline _pondTimeline = new();
    private void OpenEvolutionObservatory() => OpenFieldLab(session => new EvolutionObservatoryWindow(
        session, suspended => _hyperWarpSuspendsViewport = suspended, desc =>
        {
            _placements.Clear();
            Hud.UndoPlacement.IsEnabled = false;
            _viewModel.ClearSelection();
            Viewport.StopFollowing();
            Hud.CloseCell();
            if (_lesson is Lesson.Grow or Lesson.Bloom or Lesson.Extinct or Lesson.Complete) AdvanceLesson(Lesson.Design);
            Hud.Notify($"Rewound to {desc}");
        }, _pondTimeline));

    private PondLeague _pondLeague = new();
    private void OpenLeagueArena() => OpenFieldLab(session => new LeagueArenaWindow(session, _viewModel.SelectedKey, _pondLeague));

    private async void OpenFieldLab(Func<SimulationSession, Window> create)
    {
        if (_session is null || InMission || _gpuTurboToggleInFlight) return;
        SetDishTool(DishToolMode.None);
        try
        {
            var command = await WithPausedSimulationFileDialogAsync(async session =>
            {
                RefreshTransport();
                var window = create(session);
                var before = session.LatestSnapshot;
                window.Width = Math.Clamp(ClientSize.Width - 32, window.MinWidth, window.Width);
                window.Height = Math.Clamp(ClientSize.Height - 32, window.MinHeight, window.Height);
                await window.ShowDialog(this);
                await Avalonia.Threading.Dispatcher.Yield(Avalonia.Threading.DispatcherPriority.Background);
                if (!OwnsSimulationFileCommand(session)) return LegacyCommandResult.Cancel();
                if (window is EvolutionObservatoryWindow history)
                {
                    await history.FinishStepAsync();
                    Viewport.SetSnapshot(session.LatestSnapshot);
                    if (history.FollowTarget is { } target)
                    {
                        FollowEvolutionCell(target, "Following a survivor");
                        PresentSelection();
                    }
                }
                if (window is DnaEditorWindow { EditedCell: { } edited })
                {
                    FollowEvolutionCell(edited, "Following edited cell");
                    PresentSelection();
                    Hud.Notify(before.Population < session.LatestSnapshot.Population
                        ? "Clone released with new DNA. The original is unchanged."
                        : "DNA applied to the selected cell.");
                }
                if (window is LeagueArenaWindow { PickedWinner: { } winner })
                {
                    var copy = new SpeciesImport(FounderPlacement.AvailableName(before, winner.Name), winner.Dna,
                        winner.IsVegetable, winner.ColorArgb, 1, 4_500, 0, false, 1f)
                    {
                        Placement = FounderPlacement.Find(before), MutationProfile = MutationProfileUpdate.Default,
                    };
                    await session.ImportSpeciesAsync(copy);
                }
                if (window is GeneSplicerWindow or HallOfFameWindow or LeagueArenaWindow)
                    InspectRelease(before, session.LatestSnapshot);
                return LegacyCommandResult.Success("Returned to pond");
            });
            if (!command.Succeeded && !_windowClosed && !string.IsNullOrEmpty(command.Status))
                Hud.Notify(command.Status);
        }
        catch (Exception error) { Hud.Notify($"The lab couldn’t open. {error.Message}"); }
        finally
        {
            _hyperWarpSuspendsViewport = false;
            RefreshTransport();
            if (!_windowClosed) Viewport.Focus();
        }
    }

    private void InspectRelease(EngineSnapshot before, EngineSnapshot after)
    {
        if (before == after) return;
        var living = before.Organisms.Select(c => new OrganismKey(c.Slot, c.Generation)).ToHashSet();
        var group = after.Organisms.Where(c => c.Exists && !c.IsCorpse && !c.IsHidden
            && !living.Contains(new OrganismKey(c.Slot, c.Generation))).ToList();
        if (group.Count == 0) return;
        var cell = group[0];
        var name = cell.Species < after.Species.Count ? after.Species[(int)cell.Species].Name : "New strain";
        FollowEvolutionCell(new OrganismKey(cell.Slot, cell.Generation), $"Following {name}");
        PresentSelection();
        Hud.Notify($"{name}  ·  {group.Count} released");
    }

    private async Task ExportSelectedGeneCardAsync()
    {
        if (_session is null || _viewModel.SelectedOrganism is not { } bot)
        {
            Hud.Notify("Select a living cell to export a gene card.");
            return;
        }
        try
        {
            var dna = await _session.ExportDnaAsync(bot.Slot, bot.Generation);
            var snap = _session.LatestSnapshot;
            var spName = bot.Species < snap.Species.Count ? snap.Species[(int)bot.Species].Name : $"Strain {bot.Species}";
            var analysis = DnaStaticAnalyzer.Analyze(dna);
            var archetype = bot.Vegetable ? "Autotroph"
                : analysis.UsesViruses ? "Viral Injector"
                : analysis.UsesTies ? "Multibot / Tie Feeder"
                : analysis.UsesShots ? "Predator"
                : "Explorer";
            var payload = new GeneCardPayload(
                spName, archetype, bot.FounderName ?? spName, bot.Vegetable,
                bot.Phenotype.Color, bot.Energy, bot.Body, bot.Shell, bot.Slime,
                analysis.BasePairs, analysis.Genes.Count,
                bot.LineageGeneration ?? bot.Generation, bot.TotalMutations, dna);
            await SaveGeneCardPngAsync(payload);
        }
        catch (Exception ex)
        {
            _viewModel.Status = $"Gene Card export failed: {ex.Message}";
        }
    }

    private async Task SaveGeneCardPngAsync(GeneCardPayload payload)
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export Shareable PNG Gene Card",
            SuggestedFileName = $"{payload.SpeciesName.Replace(' ', '_')}_GeneCard.png",
            DefaultExtension = "png",
            FileTypeChoices = [new FilePickerFileType("PNG Gene Card") { Patterns = ["*.png"] }],
        });
        if (file is null) return;
        var pngBytes = GeneCardRenderer.RenderGeneCardPng(payload);
        await using var stream = await file.OpenWriteAsync();
        if (stream.CanSeek) stream.SetLength(0);
        await stream.WriteAsync(pngBytes);
        Hud.Notify($"Saved the gene card for {payload.SpeciesName}");
        _viewModel.Status = $"Exported PNG Gene Card for '{payload.SpeciesName}' ({pngBytes.Length:N0} bytes).";
    }

    private async Task ImportPondDnaAsync()
    {
        if (_session is null || InMission) return;
        SetDishTool(DishToolMode.None);
        try
        {
            var result = await WithPausedSimulationFileDialogAsync(async session =>
            {
                var files = await _storage.OpenDnaFilesAsync(this);
                if (files.Count == 0 || !OwnsSimulationFileCommand(session)) return LegacyCommandResult.Cancel();
                var entries = files.Select(file => new SpeciesImport(Path.GetFileNameWithoutExtension(file.Name),
                    file.Content, false, 0xffefae5c, 4, 4_500, 0, false, 0.01f)
                    { MutationProfile = file.MutationProfile, DnaPath = file.LocalPath }).ToArray();
                var before = session.LatestSnapshot;
                var reports = await session.ImportSpeciesBatchAsync(entries);
                await Avalonia.Threading.Dispatcher.Yield(Avalonia.Threading.DispatcherPriority.Background);
                if (!OwnsSimulationFileCommand(session)) return LegacyCommandResult.Cancel();
                foreach (var entry in entries) RegisterInsertionSpecies(entry);
                InspectRelease(before, session.LatestSnapshot);
                if (reports.SelectMany(report => report.CompatibilityWarnings).FirstOrDefault() is { } warning)
                    Hud.Notify($"Imported DNA with a warning. {warning}");
                return LegacyCommandResult.Success("DNA released");
            });
            if (!result.Succeeded && !result.Canceled && !string.IsNullOrWhiteSpace(result.Status)) Hud.Notify(result.Status);
        }
        catch (Exception ex) { Hud.Notify($"Could not release this DNA. {ex.Message}"); }
        finally { RefreshTransport(); }
    }

    private async Task ImportGeneCardToPondAsync()
    {
        if (_session is null) return;
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import Shareable PNG Gene Card",
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("PNG Gene Card") { Patterns = ["*.png"] }],
        });
        var file = files.FirstOrDefault();
        if (file is null) return;
        await using var stream = await file.OpenReadAsync();
        using var ms = new MemoryStream();
        await stream.CopyToAsync(ms);
        var payload = PngGeneCardCodec.TryExtractMetadata(ms.ToArray());
        if (payload is null)
        {
            Hud.Notify("This image has no Darwinbots gene card.");
            return;
        }
        var import = new SpeciesImport(
            payload.SpeciesName,
            payload.Dna,
            payload.IsVegetable,
            payload.ColorArgb,
            4,
            Math.Clamp(payload.Energy, 2_000, 10_000),
            0,
            false,
            0.01f);
        var result = await WithPausedSimulationFileDialogAsync(async session =>
        {
            var before = session.LatestSnapshot;
            await session.ImportSpeciesAsync(import);
            await Avalonia.Threading.Dispatcher.Yield(Avalonia.Threading.DispatcherPriority.Background);
            if (OwnsSimulationFileCommand(session)) InspectRelease(before, session.LatestSnapshot);
            return LegacyCommandResult.Success($"Imported {payload.SpeciesName}");
        });
        if (!result.Succeeded) Hud.Notify(result.Status);
    }
}
