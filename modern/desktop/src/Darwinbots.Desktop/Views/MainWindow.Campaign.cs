using Avalonia.Controls;
using Avalonia.Interactivity;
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
            var opened = await LoadSimulationCoreAsync(async session =>
            {
                await session.LoadAsync(bytes, cancellationToken);
                return null;
            }, beforeLoad: session =>
            {
                if (_windowClosed || _savingLastExit || _navigationInFlight || generation != _worldLoadGeneration
                    || RecoveryPanel.IsVisible || !ReferenceEquals(owner, session))
                    throw new OperationCanceledException();
            }, cancellationToken: cancellationToken);
            if (opened.HasValue) _viewModel.Status = $"CAMPAIGN · {mission.Title}";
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
}
