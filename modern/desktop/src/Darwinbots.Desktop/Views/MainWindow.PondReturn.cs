using Avalonia.Interactivity;
using Darwinbots.Desktop.Controls;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.Services;

namespace Darwinbots.Desktop.Views;

public sealed partial class MainWindow
{
    // One in-memory return point spans all retries, stage changes and subsequent
    // missions. No temporary saves or second running game are needed.
    private sealed record ParkedPond(
        byte[] World, int Speed, bool Gpu, PondTimeline Timeline, PondLeague League,
        (DishToolMode Kind, uint Id)[] Placements, Lesson Stage, bool Guide,
        uint Strain, string Name, int Population, int Peak, ulong Released, ulong Established, ulong Survived);

    private ParkedPond? _parkedPond;
    private bool _returningToPond;

    private async Task<ParkedPond> ParkPondAsync(SimulationSession session, CancellationToken cancellationToken)
    {
        var snapshot = session.LatestSnapshot;
        var world = await session.SaveAsync(cancellationToken);
        return new(world, RuntimeSpeed.SelectedIndex, snapshot.GpuTurboActive, _pondTimeline, _pondLeague,
            _placements.ToArray(), _lesson, _showGuide, _strain, _strainName, _population, _peak,
            _releaseTick, _established, _survived);
    }

    private async void CampaignPond_Click(object? sender, RoutedEventArgs e)
    {
        var winner = _session?.LatestSnapshot.CampaignProgress is { Status: "won" } ? _activeCampaign?.Mission.Id : null;
        await RestorePondAsync(winner);
    }

    private async Task RestorePondAsync(string? visitWinner)
    {
        if (_returningToPond || _loadingSimulation || _parkedPond is not { } pond || !InMission) return;
        _returningToPond = true;
        CampaignProgressOverlay.IsEnabled = false;
        try
        {
            var opened = await LoadSimulationCoreAsync(async session =>
            {
                await session.LoadAsync(pond.World, _recoveryLifetime.Token);
                return null;
            }, cancellationToken: _recoveryLifetime.Token);
            if (opened is null || _windowClosed || _session is not { } owner) return;
            _parkedPond = null;
            _pondTimeline = pond.Timeline;
            _pondLeague = pond.League;
            foreach (var placement in pond.Placements.Reverse()) _placements.Push(placement);
            _lesson = pond.Stage;
            _strain = pond.Strain;
            _strainName = pond.Name;
            _population = pond.Population;
            _peak = pond.Peak;
            _releaseTick = pond.Released;
            _established = pond.Established;
            _survived = pond.Survived;
            if (pond.Guide)
            {
                _showGuide = true;
                Hud.ShowGuidePanel(true);
                DrawLesson();
            }
            RuntimeSpeed.SelectedIndex = pond.Speed;
            Viewport.FitWorld();
            var message = "Pond restored and paused.";
            if (pond.Gpu)
            {
                try { await owner.SetGpuTurboModeAsync(true, _recoveryLifetime.Token); }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    message = $"Pond restored on CPU. GPU Turbo couldn’t resume. {error.Message}";
                }
            }
            RefreshTransport();
            Hud.Notify(message);
            if (visitWinner is not null) OpenHallOfFame(visitWinner);
        }
        catch (OperationCanceledException) { }
        catch (Exception error) { Hud.Notify($"Couldn’t restore the pond. {error.Message}"); }
        finally
        {
            _returningToPond = false;
            CampaignProgressOverlay.IsEnabled = !IsPauseMenuOpen;
        }
    }
}
