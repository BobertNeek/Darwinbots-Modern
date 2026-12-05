using Avalonia.Interactivity;
using Darwinbots.Desktop.Core;

namespace Darwinbots.Desktop.Views;

public sealed partial class MainWindow
{
    private WorkshopFamilyRead? _workshopFamilyRead;
    private DnaParentComparison? _workshopFamilyEvidence;
    private bool _workshopFamilyOpen;

    private WorkshopFamilyRead? FindWorkshopFamilyRead()
    {
        if (_windowClosed || !_controlsReady || !_startupComplete || !_setup.PreferPondView
            || LabDetailsToggle.IsChecked == true || _loadingSimulation || _safeModeRecoveryWorld
            || RecoveryPanel.IsVisible || _runTimer.IsEnabled || _tickInFlight
            || _viewModel.Status == PausingStatus || _workshopRecipes.Count == 0
            || _session is not { } session || session.LatestSnapshot is not { NativeCycle: { } cycle } snapshot
            || _workshopRecipeWorld != WorkshopWorldCut.From(_worldLoadGeneration, snapshot)
            || DnaCellIdentity.From(_viewModel.SelectedOrganism) is not { } child)
            return null;

        var currentChild = snapshot.Organisms.FirstOrDefault(cell =>
            cell.Slot == child.Key.Slot && cell.Generation == child.Key.Generation);
        if (DnaCellIdentity.From(currentChild) != child
            || currentChild is not { ParentAbsoluteId: { } recordedParent, Parents: { Length: > 0 } parents }
            || parents[0] is not { } primary || primary == child.Key
            || recordedParent == 0 || recordedParent == child.AbsoluteId)
            return null;

        var parent = new DnaCellIdentity(primary, recordedParent, child.SimulationId);
        var releaseId = new WorkshopFounderIdentity(primary, parent.AbsoluteId, parent.SimulationId);
        if (!_workshopRecipes.TryGetValue(releaseId, out var release)) return null;

        // Confirm the actual live primary parent of this child, not a shared
        // species name, draft, older saved slot, or arbitrary newborn.
        OrganismSnapshot? liveParent = null;
        foreach (var cell in snapshot.Organisms)
        {
            if (!cell.Exists || cell.UniqueId != parent.AbsoluteId || cell.SimulationId != parent.SimulationId)
                continue;
            if (liveParent is not null) return null; // ambiguous native absolute identity
            liveParent = cell;
        }
        if (DnaCellIdentity.From(liveParent) != parent) return null;
        return new(session, snapshot, cycle, child, parent, release.Recipe.Name);
    }

    private void RefreshWorkshopFamilyAction()
    {
        var read = FindWorkshopFamilyRead();
        if (!WorkshopFamilyRead.SameCut(_workshopFamilyRead, read))
        {
            _workshopFamilyRead = read;
            _workshopFamilyEvidence = null;
            if (read is not null) _ = CheckWorkshopFamilyDnaAsync(read);
        }
        CompareWorkshopFamilyDna.IsVisible = _workshopFamilyEvidence is not null;
        CompareWorkshopFamilyDna.IsEnabled = !_workshopFamilyOpen;
    }

    private async Task CheckWorkshopFamilyDnaAsync(WorkshopFamilyRead read)
    {
        DnaParentComparison comparison;
        try { comparison = await read.Session.CompareLiveParentDnaAsync(read.Child); }
        catch (Exception) { return; } // the ordinary DNA pane still handles unavailable comparisons
        if (!ReferenceEquals(_workshopFamilyRead, read)
            || !WorkshopFamilyRead.SameCut(read, FindWorkshopFamilyRead())
            || comparison is not { Status: DnaParentComparisonStatus.Compared, Pair: { } pair }
            || pair.Child != read.Child || pair.Parent != read.Parent || pair.Cycle != read.Cycle)
            return;
        _workshopFamilyEvidence = comparison;
        CompareWorkshopFamilyDna.IsVisible = true;
    }

    private async void CompareWorkshopFamilyDna_Click(object? sender, RoutedEventArgs e)
    {
        if (_workshopFamilyOpen) return;
        var read = _workshopFamilyRead;
        var evidence = _workshopFamilyEvidence;
        if (read is null || evidence is null || !WorkshopFamilyRead.SameCut(read, FindWorkshopFamilyRead()))
        {
            RefreshWorkshopFamilyAction();
            return;
        }

        _workshopFamilyOpen = true;
        try
        {
            var dialog = new ParentDnaComparisonWindow(evidence, workshopStartingRecipe: read.StartingRecipe);
            await dialog.ShowDialog(this);
        }
        finally
        {
            _workshopFamilyOpen = false;
            if (!_windowClosed) RefreshWorkshopFamilyAction();
        }
    }

    private sealed record WorkshopFamilyRead(SimulationSession Session, EngineSnapshot Snapshot, int Cycle,
        DnaCellIdentity Child, DnaCellIdentity Parent, string StartingRecipe)
    {
        public static bool SameCut(WorkshopFamilyRead? left, WorkshopFamilyRead? right) =>
            left is null ? right is null : right is not null
                && ReferenceEquals(left.Session, right.Session) && ReferenceEquals(left.Snapshot, right.Snapshot)
                && left.Child == right.Child && left.Parent == right.Parent;
    }
}
