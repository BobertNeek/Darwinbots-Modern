using Avalonia.Interactivity;
using Darwinbots.Desktop.Core;

namespace Darwinbots.Desktop.Views;

public sealed partial class MainWindow
{
    private bool _fenActionInFlight;
    private sealed record FenDonor(OrganismKey Key, ulong Identity, int Energy)
    {
        public override string ToString() => $"Daughter {Identity} · {Energy:N0} E";
    }

    private void PresentFenControls(CampaignProgress progress)
    {
        FenActions.IsVisible = false;
        FenDonorSelector.IsVisible = false;
        if (progress.Fen is not { } fen) return;
        CampaignContinueButton.IsVisible = false;
        CampaignReviseButton.IsVisible = (fen.Phase is "source" or "launch") && _activeCampaign is not null;
        if (progress.IsFinished)
        {
            CampaignContinueButton.IsVisible = progress.Status == "lost" && fen.RetryAvailable;
            CampaignContinueButton.Content = "Retry checkpoint";
            return;
        }

        FenPrimaryButton.IsVisible = true;
        FenSecondaryButton.IsVisible = false;
        FenTreatButton.IsVisible = false;
        FenExportButton.IsVisible = false;
        FenActions.IsVisible = true;
        switch (fen.Phase)
        {
            case "launch":
                PresentFenDonors();
                FenPrimaryButton.Content = "Launch north";
                FenSecondaryButton.Content = "Launch south";
                FenSecondaryButton.IsVisible = true;
                break;
            case "crossing" or "final_reach":
                FenPrimaryButton.Content = $"Trim bearing · {fen.Trims} left";
                FenActions.IsVisible = fen.Trims > 0;
                break;
            case "station":
                CampaignContinueButton.Content = "Leave field station";
                CampaignContinueButton.IsVisible = true;
                FenPrimaryButton.Content = "Draw source reserve";
                FenActions.IsVisible = fen.RefuelAvailable;
                break;
            case "arrival":
                CampaignContinueButton.Content = "Open receiving marsh";
                CampaignContinueButton.IsVisible = true;
                FenActions.IsVisible = false;
                break;
            case "cultivate":
                FenPrimaryButton.Content = fen.LampEast ? "Send lamp west" : "Lamp on west";
                FenSecondaryButton.Content = fen.LampEast ? "Lamp on east" : "Send lamp east";
                FenSecondaryButton.IsVisible = true;
                var treatments = fen.LampEast ? fen.EastTreatments : fen.WestTreatments;
                FenTreatButton.IsVisible = treatments < fen.TreatmentLimit;
                FenTreatButton.Content = $"Treat · {fen.TreatmentCost:N0} E";
                var draw = fen.LampEast ? fen.EastDrawSize : fen.WestDrawSize;
                var charge = fen.LampEast ? fen.EastCharge : fen.WestCharge;
                FenExportButton.Content = $"Draw {draw:N0} E";
                FenExportButton.IsVisible = draw > 0 && charge >= draw;
                break;
            default:
                FenActions.IsVisible = false;
                break;
        }
    }

    private void PresentFenDonors()
    {
        FenDonorSelector.IsVisible = true;
        var donors = _session?.LatestSnapshot.Organisms.Where(cell => cell.Exists && !cell.IsCorpse
                && cell.Energy > 0 && cell.ParentAbsoluteId is > 0)
            .OrderByDescending(cell => cell.Energy)
            .Select(cell => new FenDonor(new(cell.Slot, cell.Generation), cell.UniqueId, cell.Energy))
            .ToArray();
        if (donors is null || FenDonorSelector.ItemsSource is FenDonor[] previous && previous.SequenceEqual(donors)) return;
        var selected = (FenDonorSelector.SelectedItem as FenDonor)?.Key;
        FenDonorSelector.ItemsSource = donors;
        FenDonorSelector.SelectedItem = donors.FirstOrDefault(donor => donor.Key == selected) ?? donors.FirstOrDefault();
    }

    private static string FenObjective(CampaignProgress progress)
    {
        if (progress.Fen is not { } fen) return string.Empty;
        return progress.Status switch
        {
            "won" => "Both banks are established and four energy samples shipped.",
            "lost" => progress.Reason switch
            {
                "colony_too_small_for_blackout" => "Raise four relatives before the founder’s light expires. Revisit cruising thrust and offspring share.",
                "natural_birth_before_enough_measured_solar" => "The founder divided before storing 35 solar energy. Raise its division threshold.",
                _ => progress.Reason ?? "The expedition was lost.",
            },
            _ => fen.Phase switch
            {
                "launch" => "Select a living daughter. North crosses a shorter dark reach. South can draw extra reserve at the station.",
                "crossing" or "final_reach" => $"Daughter {fen.MigrantEnergy:N0} E · {fen.Distance:N0} to next bank. Keep her heading east.",
                "station" => $"At the field station with {fen.MigrantEnergy:N0} E. The next reach ends at the eastern marsh.",
                "arrival" => "Open the marsh to treat both banks for 600 E each. Then manage the lamp and renew pigment as it fades.",
                "cultivate" => $"West {fen.WestLiving} cells · {fen.WestReserve:N0} E · {fen.WestCrates}/{fen.CratesPerBank} shipped\n"
                    + $"East {fen.EastLiving} cells · {fen.EastReserve:N0} E · {fen.EastCrates}/{fen.CratesPerBank} shipped\n"
                    + $"{(fen.LampEast ? "East" : "West")} collector {(fen.LampEast ? fen.EastCharge : fen.WestCharge):N0}/{(fen.LampEast ? fen.EastDrawSize : fen.WestDrawSize):N0} E\n"
                    + $"Packed {(fen.LampEast ? fen.EastPacked : fen.WestPacked):N0}/{fen.CrateEnergy:N0} E · {(fen.LampEast ? fen.EastPigment : fen.WestPigment):N0} pigment"
                    + (fen.LocalBirth ? "" : "\nEast needs a locally born daughter."),
                _ when progress.Objectives?.LightEntryTick is null => "Swim east into the moving light before the first division.",
                _ => $"Grow the source colony · {fen.WestLiving}/4 relatives.",
            },
        };
    }

    private async void FenPrimary_Click(object? sender, RoutedEventArgs e)
    {
        switch (_session?.LatestSnapshot.CampaignProgress?.Fen?.Phase)
        {
            case "launch": await LaunchFenAsync("north"); break;
            case "station": await UseFenActionAsync(new("refuel")); break;
            case "crossing" or "final_reach": await UseFenActionAsync(new("trim_bearing")); break;
            case "cultivate": await UseFenActionAsync(new("route_lamp", Bank: "west")); break;
        }
    }

    private async void FenSecondary_Click(object? sender, RoutedEventArgs e)
    {
        switch (_session?.LatestSnapshot.CampaignProgress?.Fen?.Phase)
        {
            case "launch": await LaunchFenAsync("south"); break;
            case "cultivate": await UseFenActionAsync(new("route_lamp", Bank: "east")); break;
        }
    }

    private async void FenExport_Click(object? sender, RoutedEventArgs e)
    {
        if (_session?.LatestSnapshot.CampaignProgress?.Fen is { Phase: "cultivate" } fen)
            await UseFenActionAsync(new("export", Bank: fen.LampEast ? "east" : "west"));
    }

    private async void FenTreat_Click(object? sender, RoutedEventArgs e)
    {
        if (_session?.LatestSnapshot.CampaignProgress?.Fen is { Phase: "cultivate" } fen)
            await UseFenActionAsync(new("treat", Bank: fen.LampEast ? "east" : "west"));
    }

    private async Task LaunchFenAsync(string route)
    {
        if (FenDonorSelector.SelectedItem is not FenDonor donor)
        {
            _viewModel.Status = "SELECT A LIVING DAUGHTER IN THE POND FIRST";
            return;
        }
        await UseFenActionAsync(new("launch", donor.Key, route), resume: true);
    }

    private async Task UseFenActionAsync(DividedFenAction action, bool resume = false)
    {
        if (_fenActionInFlight || _session is not { } session || _windowClosed || _loadingSimulation
            || _navigationInFlight || _savingLastExit || RecoveryPanel.IsVisible) return;
        _fenActionInFlight = true;
        try
        {
            await session.ManageDividedFenAsync(action, _recoveryLifetime.Token);
            if (_windowClosed || !ReferenceEquals(_session, session)) return;
            if (action.Kind == "launch") Viewport.FitWorld();
            if (resume && session.LatestSnapshot.CampaignProgress is { Status: "running" })
            {
                _viewModel.Status = "RUNNING";
                _runTimer.Start();
            }
        }
        catch (OperationCanceledException) { }
        catch (InvalidOperationException error)
        {
            if (!_windowClosed) _viewModel.Status = error.Message;
        }
        finally { _fenActionInFlight = false; }
    }
}
