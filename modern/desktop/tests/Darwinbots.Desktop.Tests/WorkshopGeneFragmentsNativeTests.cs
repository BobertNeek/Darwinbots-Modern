using Darwinbots.Desktop.Core;
using Xunit;

namespace Darwinbots.Desktop.Tests;

public sealed class WorkshopGeneFragmentsNativeTests
{
    [Theory]
    [InlineData(WorkshopShot.Energy, WorkshopTieMode.Drain, null)]
    [InlineData(WorkshopShot.Body, WorkshopTieMode.Share, 1_897)]
    public void GeneratedRackImportsIntoNativeDnaAndExecutesResourceAndSignalGenes(
        WorkshopShot shot, WorkshopTieMode tieMode, int? signal)
    {
        var family = new FamilyRecognitionGene(signal);
        var fragments = new[]
        {
            family.CompileClassicRpn(),
            new HuntWhatYouSeeGene(50, 25, shot).CompileClassicRpn(family),
            new CruisingGene(12, 35).CompileClassicRpn(),
            new ArmorAndSlimeGene(25, 25, 100).CompileClassicRpn(),
            new TieLeechGene(100, tieMode).CompileClassicRpn(family),
        };
        Assert.All(fragments, fragment => Assert.DoesNotContain("\nend", fragment, StringComparison.Ordinal));
        var dna = string.Join("\n\n", fragments.Append("end"));
        var founder = new SpeciesImport("Gene rack", dna, false, 0xffa6d398, 1, 6_000, 0, false, 0);
        using var engine = new NativeEngineClient(new WorldSetupOptions { Backend = "Cpu", Seed = 394 });
        var report = engine.ImportSpecies(founder);

        Assert.Empty(report.CompatibilityWarnings);
        var founderSnapshot = Assert.Single(engine.Snapshot().Organisms);
        var key = new OrganismKey(founderSnapshot.Slot, founderSnapshot.Generation);
        engine.ConfigureNativePostDnaMemoryWatch(1, key, captureMemory: true);
        engine.Tick(2);
        var snapshot = engine.Snapshot();
        var bot = Assert.Single(snapshot.Organisms);
        var memory = Assert.IsType<NativePostDnaMemorySnapshot>(snapshot.NativePostDnaMemory).Memory;
        Assert.NotNull(memory);
        var output = engine.ResolveMemoryAddress("out1");
        var emitted = memory.SingleOrDefault(cell => cell.Address == output)?.Value ?? 0;
        Assert.Equal(signal ?? 0, emitted);
        Assert.True(bot.Shell > 0);
        Assert.True(bot.Slime > 0);
    }

    [Theory]
    [InlineData(WorkshopShot.Energy, -1, false)]
    [InlineData(WorkshopShot.Body, -6, false)]
    [InlineData(WorkshopShot.Energy, -1, true)]
    [InlineData(WorkshopShot.Body, -6, true)]
    public void HuntFiresTheSelectedShotAndRespectsTheVisibleFamilySignal(WorkshopShot shot, int shotKind, bool family)
    {
        const int signal = 1_897;
        const string holdPosition = "start 0 .setaim store 1 .fixpos store stop";
        var targetProgram = family ? $"start {signal} .out1 store 1 .fixpos store stop end"
            : "start 1 .fixpos store stop end";
        using var engine = new NativeEngineClient(new WorldSetupOptions
        {
            Backend = "Cpu", Seed = 761, WorldWidth = 1400, WorldHeight = 900,
            MutationSettings = MutationSettingsUpdate.Default with { Enabled = false },
        });
        var target = new SpeciesImport("Target", targetProgram, false, 0xff57b6df, 1, 12_000, 0, false, 0);
        var hunter = new SpeciesImport("Hunter", holdPosition + " end", false, 0xffa6d398, 1, 12_000, 0, false, 0);
        var templates = engine.ImportSpeciesBatch([target with { InitialCount = 0 }, hunter with { InitialCount = 0 }]);
        Assert.All(templates, template => Assert.Empty(template.CompatibilityWarnings));
        Assert.Empty(engine.InsertSpeciesAt(target, [740, 450]).CompatibilityWarnings);
        Assert.Empty(engine.InsertSpeciesAt(hunter, [500, 450]).CompatibilityWarnings);
        engine.Tick(3);

        var ready = engine.Snapshot();
        var actor = Assert.Single(ready.Organisms, bot => ready.Species[(int)bot.Species].Name == "Hunter");
        Assert.True(actor.Vision.Eyes[4].Value > 0, "The target must be visible before starting the hunt.");
        var key = new OrganismKey(actor.Slot, actor.Generation);

        var hunt = new HuntWhatYouSeeGene(1, 0, shot).CompileClassicRpn(new FamilyRecognitionGene(signal));
        engine.ReplaceDna(actor.Slot, actor.Generation, holdPosition + "\n" + hunt + "\nend");
        engine.Tick(2);
        var firing = engine.Snapshot();
        if (family)
        {
            Assert.Equal(ready.Stats.ShotsFired, firing.Stats.ShotsFired);
            Assert.DoesNotContain(firing.Shots, packet => packet.Owner == key);
        }
        else
        {
            Assert.True(firing.Stats.ShotsFired > ready.Stats.ShotsFired);
            Assert.Contains(firing.Shots, packet => packet.Owner == key && packet.Kind == shotKind);
        }
    }

    [Theory]
    [InlineData(-180)]
    [InlineData(180)]
    public void CruiseSteersTowardEachPeripheralTarget(int verticalOffset)
    {
        using var engine = new NativeEngineClient(new WorldSetupOptions
        {
            Backend = "Cpu", Seed = 761, WorldWidth = 1400, WorldHeight = 900,
            MutationSettings = MutationSettingsUpdate.Default with { Enabled = false },
        });
        const string fixedDna = "start 1 .fixpos store stop";
        var target = new SpeciesImport("Target", fixedDna + " end", false, 0xff57b6df, 1, 12_000, 0, false, 0);
        var swimmer = new SpeciesImport("Swimmer", "start 0 .setaim store 1 .fixpos store stop end",
            false, 0xffa6d398, 1, 12_000, 0, false, 0);
        engine.ImportSpeciesBatch([target with { InitialCount = 0 }, swimmer with { InitialCount = 0 }]);
        engine.InsertSpeciesAt(target, [860, 450 + verticalOffset]);
        engine.InsertSpeciesAt(swimmer, [500, 450]);
        engine.Tick(3);

        var ready = engine.Snapshot();
        var actor = Find(ready, "Swimmer");
        var neighbor = Find(ready, "Target");
        Assert.Equal(0, actor.Vision.Eyes[4].Value);
        Assert.Contains(actor.Vision.Eyes, eye => eye.Value > 0);
        var before = HeadingError(actor, neighbor);
        var cruise = new CruisingGene(12, 50).CompileClassicRpn();
        engine.ReplaceDna(actor.Slot, actor.Generation, fixedDna + "\n" + cruise + "\nend");
        engine.Tick(1);

        var turned = engine.Snapshot();
        var after = HeadingError(Find(turned, "Swimmer"), Find(turned, "Target"));
        Assert.True(after < before - 0.15, $"Heading error changed from {before:F2} to {after:F2} radians.");
    }

    [Theory]
    [InlineData(WorkshopTieMode.Drain, false, true)]
    [InlineData(WorkshopTieMode.Drain, true, false)]
    [InlineData(WorkshopTieMode.Share, true, true)]
    [InlineData(WorkshopTieMode.Share, false, false)]
    public void TieCardTransfersEnergyOnlyToItsIntendedNeighbor(
        WorkshopTieMode mode, bool kin, bool expectsTie)
    {
        const int signal = 1_897;
        const string holdPosition = "start 0 .setaim store 1 .fixpos store stop";
        var targetDna = kin ? $"{holdPosition}\nstart {signal} .out1 store stop end" : holdPosition + " end";
        using var engine = new NativeEngineClient(new WorldSetupOptions
        {
            Backend = "Cpu", Seed = 761, WorldWidth = 1400, WorldHeight = 900,
            MutationSettings = MutationSettingsUpdate.Default with { Enabled = false },
        });
        var actorSpecies = new SpeciesImport("Builder", holdPosition + " end", false, 0xffa6d398, 1, 12_000, 0, false, 0);
        var targetSpecies = new SpeciesImport("Neighbor", targetDna, false, 0xff57b6df, 1, 12_000, 0, false, 0);
        engine.ImportSpeciesBatch([targetSpecies with { InitialCount = 0 }, actorSpecies with { InitialCount = 0 }]);
        engine.InsertSpeciesAt(targetSpecies, [740, 450]);
        engine.InsertSpeciesAt(actorSpecies, [500, 450]);
        engine.Tick(3);

        var ready = engine.Snapshot();
        var actor = Find(ready, "Builder");
        Assert.True(actor.Vision.Eyes[4].Value > 0);
        var tie = new TieLeechGene(100, mode).CompileClassicRpn(new FamilyRecognitionGene(signal));
        engine.ReplaceDna(actor.Slot, actor.Generation, holdPosition + "\n" + tie + "\nend");
        engine.Tick(3);
        var early = engine.Snapshot();
        Assert.Equal(expectsTie ? 1 : 0, early.Ties.Count);
        Assert.True(Find(early, "Neighbor").Energy <= Find(ready, "Neighbor").Energy);

        engine.Tick(24);
        var hardened = engine.Snapshot();
        engine.Tick(3);
        var after = engine.Snapshot();
        Assert.Equal(expectsTie ? 1 : 0, after.Ties.Count);
        var neighborGain = Find(after, "Neighbor").Energy - Find(hardened, "Neighbor").Energy;
        if (!expectsTie)
            Assert.InRange(neighborGain, -200, 0);
        else if (mode == WorkshopTieMode.Share)
            Assert.True(neighborGain > 100, $"Neighbor energy gain was {neighborGain}.");
        else
            Assert.True(neighborGain < -200, $"Neighbor energy gain was {neighborGain}.");
    }

    private static OrganismSnapshot Find(EngineSnapshot snapshot, string name) =>
        Assert.Single(snapshot.Organisms, bot => snapshot.Species[(int)bot.Species].Name == name);

    private static double HeadingError(OrganismSnapshot observer, OrganismSnapshot target)
    {
        var bearing = Math.Atan2(observer.Position[1] - target.Position[1], target.Position[0] - observer.Position[0]);
        return Math.Abs(Math.IEEERemainder(bearing - observer.Aim / 200.0, Math.Tau));
    }
}
