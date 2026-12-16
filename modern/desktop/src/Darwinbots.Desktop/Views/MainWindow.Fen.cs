using Avalonia.Controls;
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
        if (progress.Fen is not { } fen)
        {
            FenActions.IsVisible = false;
            return;
        }

        // Do not hide and re-show a pressed control as the simulation ticks.
        // The buttons keep the same positions throughout the collection phase.
        var active = !progress.IsFinished;
        var collecting = active && fen.Phase == "cultivate";
        var launch = active && fen.Phase == "launch";
        var station = active && fen.Phase == "station";
        var trim = active && (fen.Phase is "crossing" or "final_reach") && fen.Trims > 0;
        CampaignContinueButton.IsVisible = station || (active && fen.Phase == "arrival")
            || (progress.Status == "lost" && fen.RetryAvailable);
        CampaignContinueButton.Content = progress.IsFinished ? "Retry checkpoint"
            : station ? "Leave field station" : "Open receiving marsh";
        CampaignReviseButton.IsVisible = (fen.Phase is "source" or "launch") && _activeCampaign is not null;
        FenActions.IsVisible = launch || trim || (station && fen.RefuelAvailable) || collecting;
        FenDonorSelector.IsVisible = launch;
        FenSecondaryButton.IsVisible = launch || collecting;
        Grid.SetColumnSpan(FenPrimaryButton, FenSecondaryButton.IsVisible ? 1 : 2);
        FenPrimaryButton.IsEnabled = !collecting || fen.LampEast;
        FenSecondaryButton.IsEnabled = !collecting || !fen.LampEast;
        FenPrimaryButton.Classes.Set("lampOn", collecting && !fen.LampEast);
        FenSecondaryButton.Classes.Set("lampOn", collecting && fen.LampEast);
        FenTreatButton.IsVisible = FenExportButton.IsVisible = collecting;
        if (launch)
        {
            PresentFenDonors();
            FenPrimaryButton.Content = "Launch north";
            FenSecondaryButton.Content = "Launch south";
        }
        else if (trim) FenPrimaryButton.Content = $"Trim bearing · {fen.Trims} left";
        else if (station) FenPrimaryButton.Content = "Draw source reserve";
        else if (collecting)
        {
            var east = fen.LampEast;
            FenPrimaryButton.Content = east ? "Send lamp west" : "Lamp on west";
            FenSecondaryButton.Content = east ? "Lamp on east" : "Send lamp east";
            var remaining = fen.TreatmentLimit - (east ? fen.EastTreatments : fen.WestTreatments);
            var available = east ? fen.EastAvailable : fen.WestAvailable;
            FenTreatButton.IsEnabled = remaining > 0 && available >= fen.TreatmentCost;
            FenTreatButton.Content = remaining <= 0 ? "No treatments left here"
                : available < fen.TreatmentCost ? $"Need {fen.TreatmentCost - available:N0} more E for pigment"
                : $"Restore pigment · {fen.TreatmentCost:N0} E · {remaining} left";

            var draw = east ? fen.EastDrawSize : fen.WestDrawSize;
            var charge = east ? fen.EastCharge : fen.WestCharge;
            var needsPair = east && (!fen.LocalBirth || fen.EastLiving < 2);
            FenExportButton.IsEnabled = draw > 0 && charge >= draw && available >= draw && !needsPair;
            FenExportButton.Content = draw == 0 ? "Both samples shipped"
                : needsPair ? "Raise a pair on the east bank"
                : charge < draw ? $"Collecting · {charge:N0} / {draw:N0} E"
                : available < draw ? $"Need {draw - available:N0} more E to draw"
                : $"Draw {draw:N0} E for sample";
        }
    }

    private void PresentFenDonors()
    {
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
                "did_not_swim_into_moving_light" => "The daughter never reached the light. Increase cruising thrust.",
                "shots_or_tie_feeding_not_allowed" => "Remove shots and feeding ties from this founder.",
                _ => progress.Reason?.Replace('_', ' ') ?? "The expedition was lost.",
            },
            _ => fen.Phase switch
            {
                "launch" => "Select a living daughter. North crosses a shorter dark reach. South can draw extra reserve at the station.",
                "crossing" => $"Daughter {fen.MigrantEnergy:N0} E · {fen.Distance:N0} to the station. Keep her heading east.",
                "final_reach" => $"Daughter {fen.MigrantEnergy:N0} E · {fen.Distance:N0} to the east bank. Keep her heading east.",
                "station" => $"At the field station with {fen.MigrantEnergy:N0} E. The next reach ends at the eastern marsh.",
                "arrival" => "Open the marsh to treat both banks for 600 E each. Then manage the lamp and renew pigment as it fades.",
                "cultivate" => $"West {fen.WestLiving} cells · {fen.WestReserve:N0} E · {fen.WestCrates}/{fen.CratesPerBank} shipped\n"
                    + $"East {fen.EastLiving} cells · {fen.EastReserve:N0} E · {fen.EastCrates}/{fen.CratesPerBank} shipped\n"
                    + $"{(fen.LampEast ? "East" : "West")} bank · {(fen.LampEast ? fen.EastPigment : fen.WestPigment):N0} pigment\n"
                    + (fen.WestCrates == fen.CratesPerBank && fen.EastCrates == fen.CratesPerBank
                        ? "Light the east bank until a pair survives."
                        : $"Sample · {(fen.LampEast ? fen.EastPacked : fen.WestPacked):N0} / {fen.CrateEnergy:N0} E packed")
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
                _runTimer.Start();
                _viewModel.Status = "RUNNING";
                RefreshTransport();
            }
        }
        catch (OperationCanceledException) { }
        catch (InvalidOperationException error)
        {
            if (!_windowClosed)
            {
                _viewModel.Status = error.Message;
                Hud.Notify(error.Message);
            }
        }
        finally { _fenActionInFlight = false; }
    }
}
