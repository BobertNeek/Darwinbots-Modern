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
}
