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
}
