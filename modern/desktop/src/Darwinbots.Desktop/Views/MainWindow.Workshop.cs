using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.Services;

namespace Darwinbots.Desktop.Views;

public sealed partial class MainWindow
{
    private readonly Dictionary<WorkshopFounderIdentity, WorkshopRelease> _workshopRecipes = [];
    private WorkshopWorldCut? _workshopRecipeWorld;

    // These are the original settings of founders deliberately released from the
    // live Workshop in this world. They are not recovered from DNA, siblings,
    // offspring, matching species names, or a reopened file.
    private WorkshopFounderRecipe? FindSelectedWorkshopRecipe(EngineSnapshot snapshot, int generation)
    {
        var cut = WorkshopWorldCut.From(generation, snapshot);
        if (_workshopRecipeWorld != cut)
        {
            _workshopRecipes.Clear();
            _workshopRecipeWorld = cut;
        }

        if (_viewModel.SelectedKey is not { } key) return null;
        var selected = snapshot.Organisms.FirstOrDefault(cell => cell.Slot == key.Slot && cell.Generation == key.Generation);
        return WorkshopFounderIdentity.From(selected) is { } identity
            && _workshopRecipes.TryGetValue(identity, out var release) ? release.Recipe : null;
    }

    private void RememberWorkshopRecipe(int generation, EngineSnapshot snapshot, OrganismSnapshot founder,
        WorkshopFounderRecipe recipe)
    {
        if (_workshopRecipeWorld != WorkshopWorldCut.From(generation, snapshot) || _worldLoadGeneration != generation
            || WorkshopFounderIdentity.From(founder) is not { } identity
            || founder.Species >= (uint)snapshot.Species.Count
            || !string.Equals(snapshot.Species[(int)founder.Species].Name, recipe.Name, StringComparison.Ordinal))
            return;

        _workshopRecipes.TryAdd(identity, new(recipe, _workshopRecipes.Count));
    }

    private WorkshopFounderIdentity? FindNewestLivingWorkshopFounder(EngineSnapshot snapshot)
    {
        if (!snapshot.NativeCycle.HasValue || _workshopRecipes.Count == 0
            || _workshopRecipeWorld != WorkshopWorldCut.From(_worldLoadGeneration, snapshot))
            return null;

        // The player's latest living release, never a descendant or a matching
        // name. Release order also distinguishes two drafts released on one tick.
        WorkshopFounderIdentity? newest = null;
        var last = -1;
        foreach (var cell in snapshot.Organisms)
        {
            if (WorkshopFounderIdentity.From(cell) is not { } identity
                || !_workshopRecipes.TryGetValue(identity, out var release) || release.Ordinal <= last)
                continue;
            newest = identity;
            last = release.Ordinal;
            if (last == _workshopRecipes.Count - 1) break;
        }
        return newest;
    }

    private readonly record struct WorkshopRelease(WorkshopFounderRecipe Recipe, int Ordinal);

    private readonly record struct WorkshopWorldCut(int LoadGeneration, ulong OrdinaryRestarts, uint LocalRestarts, uint Round)
    {
        public static WorkshopWorldCut From(int generation, EngineSnapshot snapshot) =>
            new(generation, snapshot.OrdinaryRestartCount, snapshot.LocalMode.RestartCount, snapshot.LocalMode.CurrentRound);
    }

    private readonly record struct WorkshopFounderIdentity(OrganismKey Key, ulong AbsoluteId, ulong SimulationId)
    {
        public static WorkshopFounderIdentity? From(OrganismSnapshot? cell) =>
            cell is { Exists: true, IsCorpse: false, IsHidden: false, UniqueId: > 0 }
                ? new(new OrganismKey(cell.Slot, cell.Generation), cell.UniqueId, cell.SimulationId)
                : null;
    }
}
