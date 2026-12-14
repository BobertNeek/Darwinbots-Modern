using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.Views;
using Darwinbots.Desktop.Services;
using Xunit;

namespace Darwinbots.Desktop.Tests;

public sealed class PondEcologyTests
{
    [Fact]
    public void NativeGeneBlocksRemainSeparateWhenSplicedIntoCompactDna()
    {
        const string donor = "'#generation: 2\n'#mutations: 0\ncond *.nrg 40 > start 5 .up store stop start 50 .repro store stop end\n'#hash: 123";
        var genes = DnaStaticAnalyzer.ParseGenes(donor);
        Assert.Equal(2, genes.Count);
        Assert.Equal(3, genes[0].StartLine);
        Assert.Equal(3, genes[1].StartLine);
        Assert.Equal("cond *.nrg 40 > start 5 .up store stop", genes[0].RawText);
        Assert.Equal("start 50 .repro store stop", genes[1].RawText);
        var hybrid = DnaStaticAnalyzer.SpliceGene("start 4 .dn store stop end", genes[1]);
        Assert.Equal(2, DnaStaticAnalyzer.ParseGenes(hybrid).Count);
        Assert.True(DnaStaticAnalyzer.Analyze(hybrid).UsesReproduction);
        Assert.DoesNotContain("generation:", hybrid);
        Assert.DoesNotContain(".up", hybrid);
        var middle = DnaStaticAnalyzer.SpliceGene(hybrid, genes[0], 2);
        var blocks = DnaStaticAnalyzer.ParseGenes(middle);
        Assert.Equal(3, blocks.Count);
        Assert.Contains(".up", blocks[1].RawText);
        Assert.Contains(".repro", blocks[2].RawText);
        var readable = DnaStaticAnalyzer.FormatForSplicing(donor);
        Assert.DoesNotContain("#hash", readable);
        Assert.Equal(2, DnaStaticAnalyzer.ParseGenes(readable).Count);
        Assert.Equal(DnaStaticAnalyzer.Analyze(donor).BasePairs, DnaStaticAnalyzer.Analyze(readable).BasePairs);
        Assert.Equal(3, DnaStaticAnalyzer.ParseGenes("cond 1 2 > else 1 start 2 else 3 stop end").Count);
    }

    [Fact]
    public void HistoryTracksEditsAndDropsOnlyExpiredOrRewoundSamples()
    {
        var timeline = new PondTimeline();
        var swimmer = new OrganismSnapshot(1, 1, [0, 0], [0, 0], 1200, 0);
        var plant = swimmer with { Slot = 2, Vegetable = true, Energy = 3000 };
        var pond = new EngineSnapshot(0, 2, "Cpu", [swimmer, plant, swimmer with { IsHidden = true }, plant with { IsCorpse = true }]);
        for (ulong tick = 0; tick <= 362; tick++) timeline.Record(pond with { Tick = tick });
        Assert.Equal(360, timeline.Count);
        Assert.Equal(3UL, timeline[0].Cycle);
        Assert.Equal(4200, timeline[359].Energy);
        timeline.Record(pond with { Tick = 362, Organisms = [plant] });
        Assert.Equal(360, timeline.Count);
        Assert.Equal(0, timeline[359].Animals);
        timeline.Record(pond with { Tick = 300 });
        Assert.Equal(298, timeline.Count);
        Assert.Equal(1, timeline[297].Plants);
        Assert.EndsWith("300,1,1,0,0,4200,0", timeline.Export().TrimEnd());
    }

    private sealed class ManualTime : TimeProvider
    {
        public long Milliseconds;
        public override long TimestampFrequency => 1000;
        public override long GetTimestamp() => Milliseconds;
    }

    [Fact]
    public void FasterMissionsBatchOnlyTheCyclesDueAndDiscardPausedTime()
    {
        var time = new ManualTime();
        var pace = new MissionPace(time);
        Assert.Equal(1u, pace.Batch(0));
        Assert.Equal(1u, pace.Batch(1));
        time.Milliseconds += 90;
        Assert.Equal(2u, pace.Batch(1));
        time.Milliseconds += 70;
        Assert.Equal(2u, pace.Batch(1));
        Assert.Equal(4u, pace.Batch(2));
        time.Milliseconds += 100;
        Assert.Equal(10u, pace.Batch(2));
        time.Milliseconds += 50_000;
        Assert.Equal(20u, pace.Batch(2));
        pace.Reset();
        time.Milliseconds += 50_000;
        Assert.Equal(4u, pace.Batch(2));
        Assert.Equal(16u, pace.Batch(3));
        Assert.Equal(1u, pace.Batch(0));
    }

    [Fact]
    public void SpeedReportsRealCyclesPerSecondAndDiscardsPausesAndResets()
    {
        var time = new ManualTime();
        var clock = new PondClock(time);
        clock.Reset(10);
        time.Milliseconds = 100;
        clock.Sample(11);
        Assert.Null(clock.Rate);
        time.Milliseconds = 1000;
        clock.Sample(15);
        Assert.Equal(5.0, clock.Rate);
        time.Milliseconds += 30000;
        clock.Reset(15);
        Assert.Null(clock.Rate);
        time.Milliseconds += 2000;
        clock.Sample(10015);
        Assert.Equal(5000.0, clock.Rate);
        clock.Sample(1);
        Assert.Null(clock.Rate);
    }

    [Fact]
    public void ClearsStayInTheirProfileAndReferToThePlayedMission()
    {
        var profile = Directory.CreateTempSubdirectory("pond-marks-");
        try
        {
            var storage = new AvaloniaDesktopStorageService(profile.FullName);
            var missions = CampaignCatalog.Read(Path.Combine(AppContext.BaseDirectory, "Campaign", "m1"));
            var journal = new MissionJournal(storage);
            Assert.DoesNotContain(missions, journal.HasCleared);
            Assert.False(journal.HasBloomed);
            journal.MarkBloomed();
            var winner = OpeningPond.BloomStarter("Test winner").Build();
            journal.MarkCleared(missions[2], winner);
            var reopened = new MissionJournal(storage);
            Assert.Same(missions[2], Assert.Single(missions, reopened.HasCleared));
            Assert.True(reopened.HasBloomed);
            var specimen = Assert.Single(reopened.Winners(missions));
            Assert.Equal(winner.Dna, HallOfFameCatalog.ResolveDna(specimen));
            Assert.Equal(winner.InitialEnergy, specimen.ReleaseEnergy);
            Assert.Empty(reopened.Winners([missions[2] with { ExpectedSha256 = "different" }]));
            Assert.False(reopened.HasCleared(missions[2] with { ExpectedSha256 = "different" }));
        }
        finally { profile.Delete(recursive: true); }
    }

    [Theory]
    [InlineData(17)]
    [InlineData(394)]
    [InlineData(3337)]
    public void ANewFamilyCanGrowAlongsideTheResidents(int seed)
    {
        var setup = OpeningPond.Create(new GlobalSettings()) with { Seed = (ulong)seed };
        using var engine = new NativeEngineClient(setup);
        engine.ImportSpeciesBatch(setup.Species);
        engine.Tick(24);
        var residents = engine.Snapshot();
        Assert.True(residents.Population >= 20);
        var draft = OpeningPond.BloomStarter().Build();
        engine.ImportSpecies(draft with { Placement = FounderPlacement.Find(residents) });
        var id = engine.Snapshot().Species.Count - 1;
        engine.Tick(12);
        var grown = engine.Snapshot();
        var living = grown.Organisms.Count(c => c.Species == id && c.Exists && !c.IsCorpse);
        Assert.True(living >= 4, $"Seed {seed} produced only {living} family members.");
        Assert.True(grown.Population < setup.PopulationCapacity / 2);
    }
}
