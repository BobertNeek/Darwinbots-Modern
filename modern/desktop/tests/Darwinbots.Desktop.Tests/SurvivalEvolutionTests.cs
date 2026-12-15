using System.Numerics;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.Survival;
using Xunit;

namespace Darwinbots.Desktop.Tests;

public sealed class SurvivalEvolutionTests
{
    [Fact]
    public void CostsRefundExactlyAndSharingCannotBeLeftWithoutTies()
    {
        using var pond = new EvolutionPond(Strategy.Connections, Method.Build);
        Assert.False(pond.Change(Trait.Sharing, 1));
        Assert.False(pond.Change(Trait.Division, 2));
        Assert.True(pond.Change(Trait.Ties, 1));
        Assert.True(pond.Change(Trait.Sharing, 1));
        Assert.False(pond.Change(Trait.Ties, -1));
        Assert.False(pond.Change(Trait.Ties, 1));
        Assert.True(pond.Change(Trait.Sharing, -1));
        Assert.True(pond.Change(Trait.Ties, 1));
        Assert.Equal(1, pond.Points);
        Assert.True(pond.Change(Trait.Ties, -1));
        Assert.True(pond.Change(Trait.Ties, -1));
        Assert.Equal(EvolutionPond.StartingPoints, pond.Points);
        Assert.Equal(0, pond.Stage);
    }

    [Fact]
    public void EatingEarnsOneSpendablePointAndFastingNeverPays()
    {
        using var pond = new EvolutionPond(Strategy.Connections, Method.Build);
        pond.ToggleFood();
        pond.Start();
        for (var i = 0; i < 19; i++) pond.Tick();
        pond.Pause();
        for (var i = 0; i < 20; i++) pond.Tick();
        Assert.Equal(95, pond.Cycle);
        Assert.Equal(EvolutionPond.StartingPoints, pond.Points);
        pond.Start();
        pond.Tick();
        Assert.Equal(100, pond.Cycle);
        Assert.Equal(EvolutionPond.StartingPoints, pond.Points);
        Assert.Equal(0, pond.Meals);
        pond.ToggleFood();
        for (var i = 0; i < 12 && pond.Meals == 0; i++) pond.Tick();
        Assert.Equal(1, pond.Meals);
        Assert.Equal(EvolutionPond.StartingPoints + 1, pond.Points);
        Assert.True(pond.Change(Trait.Growth, 1));
        Assert.True(pond.Change(Trait.Growth, 1));
        Assert.Equal(0, pond.Points);
        pond.ToggleFood();
        for (var i = 0; i < 300 && !pond.Finished; i++) pond.Tick();
        Assert.Equal(PlayState.Lost, pond.State);
        Assert.Equal(0, pond.Points);
        var atDeath = pond.Points;
        pond.Tick();
        Assert.Equal(atDeath, pond.Points);
        Assert.False(pond.Change(Trait.Repair, 1));
    }

    [Fact]
    public void OnlyConnectedLivingCellsCountAndNewbornCordsAreTemporary()
    {
        OrganismKey a = new(0, 1), b = new(1, 1), c = new(2, 1), d = new(3, 1);
        TieSnapshot[] ties = [new(a, b, 50), new(b, c, 50, false, -10), new(c, d, 50)];
        Assert.Equal(2, EvolutionPond.MeasureBonds([a, b, c, d], ties, [], []));
        ties[1] = ties[1] with { Hardened = true, Last = 0 };
        Assert.Equal(4, EvolutionPond.MeasureBonds([a, b, c, d], ties, [], []));
        Assert.Equal(2, EvolutionPond.MeasureBonds([a, new(1, 2), c, d], ties, [], []));
    }

    [Fact]
    public void PlainCellsCanMultiplyWithoutMeetingAnyOfTheStrategyTests()
    {
        using var pond = new EvolutionPond(Strategy.Connections, Method.Build);
        pond.Start();
        for (var i = 0; i < 65; i++)
        {
            pond.Tick();
            Assert.Equal(0, pond.Cluster);
            Assert.Equal(0, pond.EarlyBirths);
            Assert.True(pond.LargestBody < 1500);
            Assert.Equal(0, pond.Stage);
        }
        Assert.True(pond.Births > 3);
        Assert.Equal(EvolutionPond.StartingPoints + pond.Meals, pond.Points);
    }

    [Fact]
    public void BoughtPartsReachTheNativeCellsAndSurviveDivision()
    {
        using var pond = new EvolutionPond(Strategy.Connections, Method.Build);
        foreach (var trait in new[] { Trait.Ties, Trait.Sharing, Trait.Flagella }) Assert.True(pond.Change(trait, 1));
        pond.Start();
        var flow = false;
        var shell = false;
        var tails = false;
        for (var i = 0; i < 70 && !(flow && shell && tails); i++)
        {
            pond.Tick();
            if (pond.Design.Repair == 0 && pond.Births > 0) pond.Change(Trait.Repair, 1);
            Assert.All(pond.Family, relative => Assert.Equal(pond.Design, relative.Genes));
            flow |= pond.Ties.Any(edge => edge.Hardened && Math.Abs(edge.EnergyFlow) > .1f);
            shell |= pond.Family.Any(c => c.Bot.Shell > 0);
            tails |= pond.Family.Any(c => c.Generation > 1 && c.Bot.Flagella.Count > 0);
        }
        Assert.True(flow && shell && tails, $"Flow {flow}, shell {shell}, tails {tails}");
        Assert.False(pond.Change(Trait.Sharing, -1));
    }

    [Fact]
    public void SelectionRetainsAnActualDaughterAndDoesNotBuyOrRejuvenateHer()
    {
        using var pond = new EvolutionPond(Strategy.BigBody, Method.Evolve);
        Assert.False(pond.Change(Trait.Growth, 1));
        var oldFood = pond.Algae[1].Position;
        pond.InspectOrPlant(new Vector2(600, 560));
        Assert.NotEqual(oldFood, pond.Algae[1].Position);
        pond.Start();
        for (var i = 0; i < 200 && pond.Variants == 0; i++) pond.Tick();
        var variant = pond.Family.First(c => c.Genes != default);
        pond.Pause();
        pond.InspectOrPlant(variant.Position);
        Assert.True(pond.Isolate());
        var survivor = Assert.Single(pond.Family);
        Assert.Equal(variant.Bot.UniqueId, survivor.Bot.UniqueId);
        Assert.Equal(variant.Bot.Body, survivor.Bot.Body);
        Assert.Equal(variant.Bot.Age, survivor.Bot.Age);
        Assert.Equal(variant.Bot.Energy, survivor.Bot.Energy);
        Assert.Equal(variant.Genes, survivor.Genes);
        Assert.Equal(0, pond.Points);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(0, true)]
    [InlineData(1, true)]
    [InlineData(2, true)]
    public void AllFourGoalsAreReachableThroughActualLifeInBothModes(int index, bool evolve)
    {
        var strategy = (Strategy)index;
        var seed = evolve && strategy == Strategy.RapidBreeding ? 22 : 105;
        using var pond = new EvolutionPond(strategy, evolve ? Method.Evolve : Method.Build, seed);
        if (!evolve)
        {
            Assert.True(pond.Change(pond.Signature, 1));
            Assert.True(pond.Change(Trait.Flagella, 1));
        }
        pond.Start();
        var stages = new HashSet<int>();
        for (var i = 0; i < 440 && !pond.Finished; i++)
        {
            stages.Add(pond.Stage);
            if (!evolve && pond.Design[pond.Signature] < 2) pond.Change(pond.Signature, 1);
            if (pond.Stage >= 2 || evolve && pond.Cycle >= 300) pond.SetHabitat(pond.Challenge);
            if (pond.Stage == 3 && strategy != Strategy.RapidBreeding && !pond.Withhold) pond.ToggleFood();
            pond.Tick();
        }
        Assert.Equal(PlayState.Won, pond.State);
        Assert.Equal(EvolutionPond.Stages, stages.Count);
        Assert.True(pond.Generations > 1 && pond.Meals > 0);
        Assert.Equal(evolve, pond.Variants > 0);
        if (evolve) Assert.Equal(default, pond.Design);
    }

    [Fact]
    public void RecordsAreScopedToTheApproachAndCorruptDataIsPreserved()
    {
        var folder = Directory.CreateTempSubdirectory("db-survival-");
        var path = Path.Combine(folder.FullName, "records.json");
        try
        {
            var journal = new SurvivalJournal(path);
            var a = SurvivalJournal.Key(Strategy.Connections, Method.Build);
            var b = SurvivalJournal.Key(Strategy.BigBody, Method.Build);
            var c = SurvivalJournal.Key(Strategy.Connections, Method.Evolve);
            journal.Finish("build/Connections/Fasting", 140);
            journal.Finish(a, 280);
            journal.Finish(a, 400);
            journal.Finish(b, 510);
            journal.Finish(c, 670);
            var loaded = new SurvivalJournal(path);
            Assert.Equal(280, loaded.Best(a));
            Assert.Equal(280, loaded.Best("build/Connections/Meals"));
            Assert.Equal(140, loaded.Best("build/Connections/Fasting"));
            Assert.Equal(510, loaded.Best(b));
            Assert.Equal(670, loaded.Best(c));
            File.WriteAllText(path, "broken");
            var broken = new SurvivalJournal(path);
            Assert.NotNull(broken.Error);
            broken.Finish(a, 320);
            Assert.Equal("broken", File.ReadAllText(path));
        }
        finally
        {
            File.Delete(path);
            folder.Delete();
        }
    }
}
