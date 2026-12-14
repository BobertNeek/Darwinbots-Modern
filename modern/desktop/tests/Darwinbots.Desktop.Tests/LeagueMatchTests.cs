using Darwinbots.Desktop.Core;
using Xunit;

namespace Darwinbots.Desktop.Tests;

public sealed class LeagueMatchTests
{
    private sealed class Frames : IProgress<LeagueFrame>
    {
        public List<LeagueFrame> Items { get; } = [];
        public void Report(LeagueFrame frame) => Items.Add(frame);
    }

    [Theory]
    [InlineData(LeagueDivision.F1)]
    [InlineData(LeagueDivision.F2)]
    [InlineData(LeagueDivision.Shortbot)]
    [InlineData(LeagueDivision.Multibot)]
    public async Task EveryDivisionStartsAtFullStrengthAndScoresTheActualEntrants(LeagueDivision division)
    {
        var roster = HallOfFameCatalog.Specimens.Where(specimen => !specimen.IsVegetable)
            .Select(specimen => new LeagueEntrant(specimen.Id, specimen.Name, HallOfFameCatalog.ResolveDna(specimen)))
            .Where(entry => AsyncLeagueRunner.ValidateEntrant(division, entry) is null).ToList();
        Assert.True(roster.Count >= 2);
        var frames = new Frames();
        var match = await AsyncLeagueRunner.RunBestOfFiveAsync(division, roster[0], roster[1],
            bestOf: 3, maxCyclesPerGame: 80, stepBatch: 20, frames: frames);
        Assert.InRange(match.Games.Count, 2, 3);
        foreach (var game in match.Games)
        {
            var heat = frames.Items.Where(frame => frame.GameNumber == game.GameNumber).ToList();
            Assert.Equal(0UL, heat[0].Snapshot.Tick);
            Assert.Equal(AsyncLeagueRunner.StartingCells, heat[0].LeftPopulation);
            Assert.Equal(AsyncLeagueRunner.StartingCells, heat[0].RightPopulation);
            var snapshot = heat[^1].Snapshot;
            Assert.Equal(game.Cycles, snapshot.Tick);
            Assert.Equal(game.LeftReserves, heat[^1].LeftReserves);
            Assert.Equal(game.RightReserves, heat[^1].RightReserves);
            Assert.InRange(game.Cycles, 1UL, 80UL);
            var living = snapshot.Organisms.Where(o => o.Exists && !o.IsCorpse && !o.IsHidden && !o.Vegetable);
            int ByName(string name) => living.Count(o => snapshot.Species[(int)o.Species].Name == name);
            Assert.Equal(ByName(roster[0].Name), game.LeftPopulation);
            Assert.Equal(ByName(roster[1].Name), game.RightPopulation);
            var diff = game.LeftPopulation.CompareTo(game.RightPopulation);
            if (diff == 0) diff = game.LeftReserves.CompareTo(game.RightReserves);
            Assert.Equal(diff > 0 ? roster[0].Id : diff < 0 ? roster[1].Id : null, game.WinnerId);
        }
    }

    [Fact]
    public async Task APlantStaysPhotosyntheticAndNeutralAlgaeDoNotScore()
    {
        var plant = new LeagueEntrant("sun", "Sunburst", "start 20 .mkchlr store stop end") { IsVegetable = true };
        var hunter = new LeagueEntrant("scout", "Scout", "start 1 .up store stop end");
        var frames = new Frames();
        var match = await AsyncLeagueRunner.RunBestOfFiveAsync(LeagueDivision.F1, plant, hunter,
            bestOf: 3, maxCyclesPerGame: 40, stepBatch: 10, frames: frames);
        Assert.True(match.Games.Count >= 2);
        foreach (var frame in frames.Items)
        {
            var snapshot = frame.Snapshot;
            var live = snapshot.Organisms.Where(o => o.Exists && !o.IsCorpse && !o.IsHidden).ToArray();
            var leaves = live.Where(o => snapshot.Species[(int)o.Species].Name == plant.Name).ToArray();
            Assert.All(leaves, leaf => Assert.True(leaf.Vegetable));
            Assert.Equal(leaves.Length, frame.LeftPopulation);
            Assert.Equal(leaves.Sum(leaf => leaf.Energy + 10L * leaf.Body), frame.LeftReserves);
            if (snapshot.Tick == 0)
            {
                Assert.Equal(AsyncLeagueRunner.StartingCells, leaves.Length);
                Assert.Contains(live, o => o.Vegetable && snapshot.Species[(int)o.Species].Name != plant.Name);
            }
        }
    }

    [Fact]
    public async Task SameSeedReproducesMatchAndInvalidPairingsDoNotStart()
    {
        var left = new LeagueEntrant("a", "Twin", "start 3 .up store stop end");
        var right = new LeagueEntrant("b", "Twin", "start 2 .up store stop end");
        Task<LeagueMatchSummary> Match() => AsyncLeagueRunner.RunBestOfFiveAsync(
            LeagueDivision.F1, left, right, bestOf: 1, maxCyclesPerGame: 30);
        Assert.Equal((await Match()).Games.Single(), (await Match()).Games.Single());
        await Assert.ThrowsAsync<ArgumentException>(() => AsyncLeagueRunner.RunBestOfFiveAsync(LeagueDivision.F1, left, left));
        await Assert.ThrowsAsync<ArgumentException>(() => AsyncLeagueRunner.RunBestOfFiveAsync(LeagueDivision.Multibot, left, right));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => AsyncLeagueRunner.RunBestOfFiveAsync(LeagueDivision.F1, left, right, stepBatch: 0));
    }
}
