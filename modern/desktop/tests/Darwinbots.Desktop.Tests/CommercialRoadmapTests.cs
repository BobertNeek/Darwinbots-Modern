using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Darwinbots.Desktop.Controls;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.Services;
using Darwinbots.Desktop.ViewModels;
using Darwinbots.Desktop.Views;
using Xunit;

namespace Darwinbots.Desktop.Tests;

public sealed class CommercialRoadmapTests
{
    [Fact]
    public void AllTwelveSnapInGenesCompileCleanlyAndFlagellaValidateInNativeEngine()
    {
        var fullRack = new WorkshopGeneRackRecipe(
            Hunt: new HuntWhatYouSeeGene(50, 30, WorkshopShot.Energy),
            Family: new FamilyRecognitionGene(1897),
            Cruise: new CruisingGene(20, 35),
            Armor: new ArmorAndSlimeGene(250, 100, 3_000),
            Tie: new TieLeechGene(100, WorkshopTieMode.Drain),
            Flagella: new FlagellaPropulsionGene(3, 0, 110, 15, WorkshopFlagellaPreset.RearTuft),
            Flee: new FleeFromDangerGene(40, 314, WorkshopFleeTrigger.Both),
            BodyStore: new BodyFatStorageGene(6_000, 2_000, 80),
            VenomPoison: new VenomAndPoisonGene(250, 150, 3_500, true),
            WasteFlush: new WasteFlushGene(150),
            Solar: new SolarChloroplastGene(600, 120),
            Virus: new ViralInjectorGene(1, 45),
            SwimHairs: new SwimHairsGene(2, true),
            SmellTrails: new SmellTrailsGene(WorkshopScentKind.Food, true, true),
            SolarThief: new SolarThiefGene(true),
            Hibernation: new HibernationShellGene(1_400, 2_800),
            Harpoon: new StickyHarpoonGene(65, 0, 28),
            StretchyArm: new StretchyArmGene(0),
            PackNest: new PackNestGene(2),
            AirBubbles: new AirBubblesGene(60, false),
            GeneBuddy: new GeneBuddyGene(1),
            GlowDisguise: new GlowAndDisguiseGene(75, true, true));

        var built = BotWorkshop.Build("All-In Creature", FounderStyle.Grazer, 30, 5_000, 12_000, 35, fullRack);
        Assert.Contains(".flagella store", built.Dna);
        Assert.Contains(".hairs store", built.Dna);
        Assert.Contains(".dropscent store", built.Dna);
        Assert.Contains(".stealsun store", built.Dna);
        Assert.Contains(".sleep store", built.Dna);
        Assert.Contains(".harpoon store", built.Dna);
        Assert.Contains(".arm store", built.Dna);
        Assert.Contains(".nestglue store", built.Dna);
        Assert.Contains(".bubbles store", built.Dna);
        Assert.Contains(".sharegene store", built.Dna);
        Assert.Contains(".glow store", built.Dna);
        Assert.Contains(".disguise store", built.Dna);
        BotWorkshop.ValidateGeneratedDna(built);

        // Equipping additive cell powers alone keeps Grazer swimming & biting intact
        var grazerWithTail = BotWorkshop.Build("Flagellated Grazer", FounderStyle.Grazer, 30, 5_000, 12_000, 35,
            new WorkshopGeneRackRecipe(
                Flagella: new FlagellaPropulsionGene(2, 0, 380, 0, WorkshopFlagellaPreset.TwinSideFins),
                SwimHairs: new SwimHairsGene(2, true),
                AirBubbles: new AirBubblesGene(50, false)));
        Assert.Contains(".flagella store", grazerWithTail.Dna);
        Assert.Contains(".hairs store", grazerWithTail.Dna);
        Assert.Contains(".bubbles store", grazerWithTail.Dna);
        Assert.Contains(".shoot store", grazerWithTail.Dna);
        BotWorkshop.ValidateGeneratedDna(grazerWithTail);
    }

    [Fact]
    public void DnaStaticAnalyzerDetectsSysvarsStackUnderflowsAndBlockMismatches()
    {
        // Phase 2.2: Sysvar tooltip catalog
        Assert.NotNull(DnaStaticAnalyzer.TryGetDocumentation(".eye5"));
        Assert.NotNull(DnaStaticAnalyzer.TryGetDocumentation("*.nrg"));
        Assert.NotNull(DnaStaticAnalyzer.TryGetDocumentation(".up"));
        Assert.NotNull(DnaStaticAnalyzer.TryGetDocumentation(".shoot"));
        Assert.NotNull(DnaStaticAnalyzer.TryGetDocumentation(".repro"));
        Assert.NotNull(DnaStaticAnalyzer.TryGetDocumentation(".tieloc"));

        // Clean classic DNA produces 0 warnings
        var clean = """
            cond
             *.nrg 5000 >
            start
             35 .repro store
            stop
            end
            """;
        var cleanReport = DnaStaticAnalyzer.Analyze(clean);
        Assert.False(cleanReport.HasWarningsOrErrors);
        Assert.Single(cleanReport.Genes);
        Assert.True(cleanReport.UsesReproduction);

        // Broken DNA produces stack underflow + unclosed cond error
        var broken = """
            cond
             *.eye5 >
            start
             .shoot store
            stop
            cond
             *.nrg 4000 >
            end
            """;
        var brokenReport = DnaStaticAnalyzer.Analyze(broken);
        Assert.Contains(brokenReport.Diagnostics, d => d.Code == "INT_UNDERFLOW");
        Assert.Contains(brokenReport.Diagnostics, d => d.Code == "UNCLOSED_COND");
    }

    [Fact]
    public void GeneSplicerExtractsAndSplicesGenesBetweenTwoGenomes()
    {
        // Phase 3.2: In-Pond Gene Splicer core
        var donorDna = """
            ' Armor Gene
            cond
             *.shell 200 <
            start
             50 .mkshell store
            stop
            end
            """;
        var recipientDna = """
            ' Basic Roamer
            start
             20 .up store
            stop
            end
            """;
        var donorGenes = DnaStaticAnalyzer.ParseGenes(donorDna);
        Assert.Single(donorGenes);
        var hybrid = DnaStaticAnalyzer.SpliceGene(recipientDna, donorGenes[0]);
        Assert.Contains(".mkshell store", hybrid);
        Assert.Contains("20 .up store", hybrid);
        var report = DnaStaticAnalyzer.Analyze(hybrid);
        Assert.Equal(2, report.Genes.Count);
        Assert.False(report.HasWarningsOrErrors);
    }

    [Fact]
    public void AutoDirectorPrioritizesViralOutbreaksAndCombatClusters()
    {
        // Phase 4.3: Auto-Director Camera
        var botA = new OrganismSnapshot(0, 0, [500f, 500f], [0f, 0f], 4000, 10);
        var botB = new OrganismSnapshot(1, 0, [3500f, 2500f], [0f, 0f], 4000, 10) { VirusTimer = 12 };
        var virusShot = new ShotSnapshot(
            new OrganismKey(1, 0), [3480f, 2490f], [3510f, 2510f], [5f, 2f], -7, 1, 2, 20, 10f, false);
        var snapshot = new EngineSnapshot(40, 2, "Cpu", [botA, botB])
        {
            WorldSize = [4000f, 3000f],
            Shots = [virusShot],
        };

        var director = new AutoDirectorCamera();
        var target = director.Update(snapshot);
        Assert.NotNull(target);
        Assert.Contains("Viral Outbreak", target!.Headline);
        Assert.InRange(target.WorldX, 3300f, 3700f);
    }

    [Fact]
    public void HallOfFameBestiaryResolvesAllClassicSpecimensWithAnnotations()
    {
        // Phase 6.3: Hall of Fame Bestiary
        Assert.True(HallOfFameCatalog.Specimens.Count >= 8);
        foreach (var specimen in HallOfFameCatalog.Specimens)
        {
            Assert.False(string.IsNullOrWhiteSpace(specimen.RpnTrickExplanation));
            var dna = HallOfFameCatalog.ResolveDna(specimen);
            Assert.False(string.IsNullOrWhiteSpace(dna));
            Assert.True(DnaStaticAnalyzer.Analyze(dna).BasePairs > 0);
        }
    }

    [Fact]
    public async Task PngGeneCardRendersAndRoundTripsEmbeddedDnaMetadata()
    {
        // Phase 8.1: Shareable PNG Gene Cards
        await DesktopTestApplication.Session.Dispatch(() =>
        {
            var payload = new GeneCardPayload(
                "Emerald Hunter",
                "Predator",
                "Founder-Alpha",
                false,
                0xff34d399,
                6_200,
                1_150,
                320,
                480,
                48,
                3,
                4,
                12,
                "cond *.eye5 40 > start -1 .shoot store stop\nend",
                "Built in Bio-Lab");

            var png = GeneCardRenderer.RenderGeneCardPng(payload);
            Assert.True(png.Length > 1000);
            Assert.Equal((byte)137, png[0]);
            Assert.Equal((byte)'P', png[1]);

            if (Environment.GetEnvironmentVariable("DARWINBOTS_SHOWCASE_DIR") is { Length: > 0 } showcaseDir)
            {
                Directory.CreateDirectory(showcaseDir);
                File.WriteAllBytes(Path.Combine(showcaseDir, "05-gene-card.png"), png);
            }

            var extracted = PngGeneCardCodec.TryExtractMetadata(png);
            Assert.NotNull(extracted);
            Assert.Equal(payload.SpeciesName, extracted!.SpeciesName);
            Assert.Equal(payload.Dna, extracted.Dna);
            Assert.Equal(payload.GeneCount, extracted.GeneCount);
            Assert.Equal(payload.Mutations, extracted.Mutations);
            return Task.CompletedTask;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task AsyncLeagueRunnerExecutesDeterministicBestOfThreeAndComputesElo()
    {
        // Phase 8.2: Automated F1/F2/Shortbot/Multibot League Runner
        var animal = HallOfFameCatalog.Specimens.First(s => s.Id == "animal_minimalis");
        var canni = HallOfFameCatalog.Specimens.First(s => s.Id == "canni");
        var left = new LeagueEntrant(animal.Id, animal.Name, HallOfFameCatalog.ResolveDna(animal), animal.AccentArgb, 1200.0);
        var right = new LeagueEntrant(canni.Id, canni.Name, HallOfFameCatalog.ResolveDna(canni), canni.AccentArgb, 1200.0);

        Assert.Null(AsyncLeagueRunner.ValidateEntrant(LeagueDivision.F2, left));
        var summary = await AsyncLeagueRunner.RunBestOfFiveAsync(
            LeagueDivision.F2, left, right, bestOf: 3, maxCyclesPerGame: 120, stepBatch: 40);

        Assert.InRange(summary.Games.Count, 2, 3);
        var updated = AsyncLeagueRunner.RunKingOfTheHillUpdate([left, right], summary);
        Assert.Equal(2, updated.Count);
        Assert.Equal(2400.0, Math.Round(updated[0].Elo + updated[1].Elo, 1));
    }

    [Fact]
    public async Task EndToEndBioLabHudDishToolsBiomesObservatoryAndRpnIde()
    {
        // Headless Avalonia playthrough covering Phases 2, 3.2, 4, 5, 6.3, 7, 8
        await DesktopTestApplication.Session.Dispatch(async () =>
        {
            var options = new WorldSetupOptions
            {
                Backend = "Cpu",
                Seed = 909,
                PreferPondView = true,
                WorldWidth = 4_000f,
                WorldHeight = 3_000f,
                Species =
                [
                    new("Hunter", "cond *.nrg 3000 > start 35 .repro store stop\ncond *.eye5 30 > start -1 .shoot store stop\nend",
                        false, 0xff38bdf8, 4, 5_000, 0, false, 0.05f),
                ],
            };
            var window = new MainWindow([], options, NativeEngineClientFactory.Instance, new AuditStorageService())
            {
                WindowState = WindowState.Normal,
                Width = 1024,
                Height = 680,
            };
            try
            {
                window.Show();
                var model = Assert.IsType<MainWindowViewModel>(window.DataContext);
                for (var i = 0; i < 250 && !model.Status.StartsWith("WORLD READY", StringComparison.Ordinal); i++)
                    await Task.Delay(15);
                Assert.StartsWith("WORLD READY", model.Status);

                var session = Assert.IsType<SimulationSession>(typeof(MainWindow)
                    .GetField("_session", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window));

                // Spawn showcase cells demonstrating Flagella, Swim Hairs + Food Puller, Stretchy Arm, Air Bubbles, Scent Trails, and Hibernation Shell
                var tuftBot = BotWorkshop.Build("Tuft Sprinter", FounderStyle.Grazer, 30, 5_000, 12_000, 35,
                    new WorkshopGeneRackRecipe(
                        Flagella: new FlagellaPropulsionGene(3, 0, 110, 10, WorkshopFlagellaPreset.RearTuft),
                        SmellTrails: new SmellTrailsGene(WorkshopScentKind.Food, true, true),
                        AirBubbles: new AirBubblesGene(65, false)));
                var hairyBot = BotWorkshop.Build("Hairy Grabber", FounderStyle.Roamer, 25, 5_000, 12_000, 35,
                    new WorkshopGeneRackRecipe(
                        Flagella: new FlagellaPropulsionGene(6, 0, 209, 0, WorkshopFlagellaPreset.PeritrichousRing),
                        SwimHairs: new SwimHairsGene(3, true),
                        StretchyArm: new StretchyArmGene(0),
                        Armor: new ArmorAndSlimeGene(300, 200, 2000)));
                var sleeperBot = BotWorkshop.Build("Sleep Pod", FounderStyle.Roamer, 10, 3_500, 12_000, 35,
                    new WorkshopGeneRackRecipe(Hibernation: new HibernationShellGene(5_000, 8_000)));
                BotWorkshop.ValidateGeneratedDna(tuftBot);
                BotWorkshop.ValidateGeneratedDna(hairyBot);
                BotWorkshop.ValidateGeneratedDna(sleeperBot);
                await session.ImportSpeciesAsync(tuftBot with { InitialCount = 2 });
                await session.ImportSpeciesAsync(hairyBot with { InitialCount = 1 });
                await session.ImportSpeciesAsync(sleeperBot with { InitialCount = 1 });
                await session.StepAsync(12);
                Assert.Contains(session.LatestSnapshot.Organisms, o => o.Flagella.Count == 3);
                Assert.Contains(session.LatestSnapshot.Organisms, o => o.Flagella.Count == 6);
                Assert.Contains(session.LatestSnapshot.Organisms, o => o.Powers?.Hairs == 3 && o.Powers.HairPull && o.Powers.ArmAngleRad.HasValue);
                Assert.Contains(session.LatestSnapshot.Organisms, o => o.Powers?.Sleeping == true);
                Assert.NotEmpty(session.LatestSnapshot.Scents);

                // Phase 2.1: Toggle full-bleed Bio-Lab HUD
                window.SetBioLabHudMode(true);
                Assert.True(window.IsBioLabHudActive);
                Assert.True(window.ExtendClientAreaToDecorationsHint);

                // Phase 3.2: God-mode Dish Tools (Nutrients & Mutagen Brush)
                var beforePop = session.LatestSnapshot.Population;
                var dropped = await session.DropNutrientPelletAsync([1_200f, 1_200f], 3_500, 3);
                Assert.Equal(3, dropped);
                Assert.True(session.LatestSnapshot.Population >= beforePop + 3);

                var targetBot = session.LatestSnapshot.Organisms.First(o => o.Exists && !o.Vegetable);
                var mutated = await session.ApplyMutagenBrushAsync(targetBot.Position, 500f, 2);
                Assert.True(mutated >= 1);

                // Phase 5: Add Environmental Biomes (Light, Thermal, Current, Viscosity, Toxin)
                var lightId = await session.AddBiomeZoneAsync(new BiomeZoneSnapshot(0, "Sun Patch", "light_zone", [1500f, 1500f], 600f));
                var currentId = await session.AddBiomeZoneAsync(new BiomeZoneSnapshot(0, "Jet Stream", "fluid_current", [2000f, 1500f], 800f, Force: [2.0f, 0.0f]));
                Assert.True(lightId > 0 && currentId > 0);
                Assert.Equal(2, session.LatestSnapshot.Biomes.Count);

                // Phase 7: Step + Read Phylogenetic Lineage Observatory + Restore DB3S milestone checkpoint
                await session.StepAsync(25);
                var observatory = await session.ReadLineageObservatoryAsync();
                Assert.NotEmpty(observatory.Tree);
                Assert.NotEmpty(observatory.Milestones);
                var checkpointed = observatory.Milestones.FirstOrDefault(m => m.HasCheckpoint);
                Assert.NotNull(checkpointed);
                await session.RestoreLineageMilestoneAsync(checkpointed!.Id);

                // Render a live frame with microscopy, biomes, and Bio-Lab HUD active
                var viewport = window.FindControl<WorldViewport>("Viewport");
                var selectedKey = new OrganismKey(targetBot.Slot, targetBot.Generation);
                viewport?.SelectKey(selectedKey);
                model.Select(selectedKey);
                window.SetBioLabHudMode(true);
                window.Width = 1280;
                window.Height = 820;
                window.UpdateLayout();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();

                if (Environment.GetEnvironmentVariable("DARWINBOTS_SHOWCASE_DIR") is { Length: > 0 } showcaseDir)
                {
                    Directory.CreateDirectory(showcaseDir);
                    using (var hudFrame = window.CaptureRenderedFrame())
                        hudFrame?.Save(Path.Combine(showcaseDir, "02-biolab-hud-live.png"), new PngBitmapEncoderOptions());

                    var setup = new SetupWindow(new AuditStorageService())
                    {
                        WindowState = WindowState.Normal,
                        Width = 1280,
                        Height = 820,
                    };
                    try
                    {
                        setup.Show();
                        if (setup.FindControl<Border>("OnboardingPanel") is { IsVisible: true } tip)
                            tip.IsVisible = false;
                        setup.UpdateLayout();
                        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                        using var setupFrame = setup.CaptureRenderedFrame();
                        setupFrame?.Save(Path.Combine(showcaseDir, "01-setup-workbench.png"), new PngBitmapEncoderOptions());
                    }
                    finally { setup.Close(); }

                    var hof = new HallOfFameWindow(session, (_, _) => { })
                    {
                        WindowState = WindowState.Normal,
                        Width = 1040,
                        Height = 680,
                    };
                    try
                    {
                        hof.Show();
                        hof.UpdateLayout();
                        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                        using var hofFrame = hof.CaptureRenderedFrame();
                        hofFrame?.Save(Path.Combine(showcaseDir, "03-hall-of-fame.png"), new PngBitmapEncoderOptions());
                    }
                    finally { hof.Close(); }

                    var workshop = new BotWorkshopWindow()
                    {
                        WindowState = WindowState.Normal,
                        Width = 740,
                        Height = 760,
                    };
                    try
                    {
                        workshop.Show();
                        var flagDetails = workshop.FindControl<WorkshopGeneRack>("SnapInGenes")!
                            .GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ToggleButton>()
                            .FirstOrDefault(b => b.Name == "FlagellaDetails");
                        var flagInclude = workshop.FindControl<WorkshopGeneRack>("SnapInGenes")!
                            .GetVisualDescendants().OfType<CheckBox>()
                            .FirstOrDefault(b => b.Name == "FlagellaInclude");
                        if (flagInclude is not null) flagInclude.IsChecked = true;
                        if (flagDetails is not null) flagDetails.IsChecked = true;
                        workshop.UpdateLayout();
                        if (workshop.FindControl<ScrollViewer>("WorkshopContentsScroll") is { } wsScroll)
                            wsScroll.Offset = new Vector(0, 360);
                        workshop.UpdateLayout();
                        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                        using var wsFrame = workshop.CaptureRenderedFrame();
                        wsFrame?.Save(Path.Combine(showcaseDir, "04-bot-workshop.png"), new PngBitmapEncoderOptions());
                    }
                    finally { workshop.Close(); }
                }

                // Exit Bio-Lab HUD cleanly
                window.SetBioLabHudMode(false);
                Assert.False(window.IsBioLabHudActive);
                Assert.False(window.ExtendClientAreaToDecorationsHint);
            }
            finally
            {
                foreach (var dialog in window.OwnedWindows.ToArray()) dialog.Close();
                typeof(MainWindow).GetField("_skipLastExitCheckpoint", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .SetValue(window, true);
                window.Close();
            }
        }, CancellationToken.None);
    }
}
