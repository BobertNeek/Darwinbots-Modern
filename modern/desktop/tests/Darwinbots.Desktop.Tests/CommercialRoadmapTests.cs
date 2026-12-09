using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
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

    [Fact]
    public async Task WetLabMechanicsVisualsRenderTiesShotsImpactsCorpsesBarriersAndTeleporters()
    {
        await DesktopTestApplication.Session.Dispatch(() =>
        {
            var cells = new OrganismSnapshot[]
            {
                new(1, 1, [420f, 340f], [6f, -2f], 4_600, 40, Species: 1) { Body = 950, Shell = 520, Slime = 380, Aim = 60, Flagella = [new(0f, 1.1f), new(0.32f, 0.9f), new(-0.32f, 0.9f)] },
                new(2, 1, [620f, 320f], [-2f, 3f], 3_800, 35, Species: 1) { Body = 820, Shell = 240, Aim = 640 },
                new(3, 1, [540f, 520f], [1f, 2f], 2_900, 12, Species: 1) { Body = 620, Slime = 620, Aim = 900 },
                new(4, 1, [820f, 380f], [0f, 0f], 5_100, 60, Species: 2, Vegetable: true) { Body = 1_100, Aim = 120 },
                new(5, 1, [880f, 560f], [-4f, -3f], 4_200, 28, Species: 3) { Body = 880, Aim = 480, Powers = new(Hairs: 2, HairPull: true) },
                new(6, 1, [260f, 520f], [2f, -1f], 3_400, 22, Species: 2, Vegetable: true) { Body = 760, Aim = 300 },
            };
            var colors = new uint[] { 0xffd97c62, 0xffd97c62, 0xffd97c62, 0xff62a87c, 0xff70a5c8, 0xff62a87c };
            var instances = cells.Select((c, i) => new RenderInstanceSnapshot(c.Slot, c.Position, 34f + (i % 3) * 6f, colors[i])
            {
                Generation = c.Generation,
                Aim = c.Aim,
                Vegetable = c.Vegetable,
                LineageId = (ulong)(i + 10),
            }).ToArray();

            var snapshot = new EngineSnapshot(144, cells.Length, "CPU", cells)
            {
                WorldSize = [1280f, 820f],
                RenderInstances = instances,
                Ties =
                [
                    new TieSnapshot(new(1, 1), new(2, 1), 185f, Hardened: true, Last: 34, EnergyFlow: 14f),
                    new TieSnapshot(new(2, 1), new(3, 1), 195f, Hardened: false, Last: 12, EnergyFlow: -12f),
                    new TieSnapshot(new(1, 1), new(3, 1), 190f, Hardened: false, Last: 4, EnergyFlow: 0f),
                ],
                Shots =
                [
                    new ShotSnapshot(new(1, 1), [490f, 340f], [535f, 334f], [26f, -3f], -1, 40, 2, 30, 12f, false),
                    new ShotSnapshot(new(4, 1), [760f, 370f], [718f, 366f], [-22f, -2f], -2, 30, 2, 30, 10f, false),
                    new ShotSnapshot(new(5, 1), [820f, 510f], [775f, 488f], [-24f, -11f], -3, 25, 2, 30, 10f, false),
                    new ShotSnapshot(new(3, 1), [595f, 540f], [632f, 558f], [16f, 8f], -4, 15, 2, 30, 5f, false),
                    new ShotSnapshot(new(5, 1), [800f, 580f], [750f, 594f], [-20f, 6f], -5, 20, 2, 30, 8f, false),
                    new ShotSnapshot(new(1, 1), [475f, 395f], [525f, 418f], [28f, 12f], -6, 35, 2, 30, 14f, false),
                    new ShotSnapshot(new(2, 1), [670f, 285f], [716f, 265f], [20f, -9f], -7, 1, 2, 40, 10f, false),
                    new ShotSnapshot(new(5, 1), [865f, 485f], [842f, 445f], [-10f, -18f], 42, 10, 2, 30, 4f, false),
                    new ShotSnapshot(new(1, 1), [785f, 392f], [785f, 392f], [10f, 0f], -1, 40, 1, 10, 10f, true),
                    new ShotSnapshot(new(5, 1), [655f, 338f], [655f, 338f], [-10f, 0f], -6, 30, 1, 10, 10f, true),
                ],
                Corpses =
                [
                    new CorpseSnapshot([355f, 610f], [0f, 0f], 0, 520, 14, Species: 1) { UniqueId = 901 },
                    new CorpseSnapshot([440f, 645f], [0f, 0f], 0, 340, 22, Species: 2) { UniqueId = 902 },
                ],
                Obstacles =
                [
                    new ObstacleSnapshot(1, [110f, 110f], [340f, 155f]) { Color = 0xff7b949e, Opacity = 0.85f },
                    new ObstacleSnapshot(2, [960f, 160f], [1005f, 410f]) { Color = 0xff82a8b8, Opacity = 0.7f, VisionPolicy = "transparent" },
                ],
                Teleporters =
                [
                    new TeleporterSnapshot(1, [1080f, 610f], 46f, [185f, 240f]) { Inbound = true, Outbound = false },
                ],
                FileTeleporters =
                [
                    new FileTeleporterSnapshot(2, [180f, 245f], 40f, "in", "out", 5, 2, 4, new(true, true, true), 0, 0),
                ],
                Biomes =
                [
                    new BiomeZoneSnapshot(1, "Sunlit Oasis", "light_zone", [830f, 360f], 190f),
                    new BiomeZoneSnapshot(2, "Thermal Vent", "thermal_vent", [280f, 540f], 145f),
                    new BiomeZoneSnapshot(3, "Fluid Stream", "fluid_current", [580f, 210f], 175f, Force: [2.2f, 0.35f]),
                    new BiomeZoneSnapshot(4, "Silt Bed", "viscosity_zone", [680f, 645f], 150f),
                    new BiomeZoneSnapshot(5, "Toxin Pocket", "toxin_pocket", [1085f, 275f], 130f),
                ],
            };

            var viewport = new WorldViewport
            {
                DarkFieldBackdrop = true,
                OldColors = true, // Regression check: wet-lab visuals must stay active in Bio-Lab HUD even when OldColors is true
                RenderSkins = true,
                ShowSelectedVision = true,
                ShowMovementVectors = true,
                ShowResourceGauges = true,
                ShowShotImpacts = true,
                ShowDeathPoffs = true,
                HighlightTeleporters = false,
            };
            viewport.SetSnapshot(snapshot);
            viewport.SelectKey(new OrganismKey(1, 1));

            var window = new Window { Width = 1280, Height = 820, Content = viewport };
            try
            {
                window.Show();
                window.UpdateLayout();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                using var frame = Assert.IsAssignableFrom<Bitmap>(window.CaptureRenderedFrame());
                Assert.True(frame.PixelSize.Width >= 1200 && frame.PixelSize.Height >= 800);

                if (Environment.GetEnvironmentVariable("DARWINBOTS_SHOWCASE_DIR") is { Length: > 0 } showcaseDir)
                {
                    Directory.CreateDirectory(showcaseDir);
                    frame.Save(Path.Combine(showcaseDir, "06-mechanics-showcase.png"), new PngBitmapEncoderOptions());
                }
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public void BioLabAudioEngineSynthesizesMoodyClassicalScoreAndAllWetLabSfxCleanly()
    {
        using var audio = new BioLabAudioEngine
        {
            MusicEnabled = true,
            SfxEnabled = true,
            MusicVolume = 0.6f,
            SfxVolume = 0.7f,
        };
        Assert.Contains("Nocturne", audio.CurrentMovementTitle);

        // 1. Render ~1.5 seconds of moody classical chamber score and verify stereo richness & headroom
        var buffer = new float[2048 * 2];
        double energyL = 0, energyR = 0, diffSum = 0;
        for (var block = 0; block < 32; block++)
        {
            audio.RenderMixedBlock(buffer);
            for (var i = 0; i < buffer.Length; i += 2)
            {
                var l = buffer[i];
                var r = buffer[i + 1];
                Assert.True(float.IsFinite(l) && float.IsFinite(r));
                Assert.InRange(l, -1.0f, 1.0f);
                Assert.InRange(r, -1.0f, 1.0f);
                energyL += l * l;
                energyR += r * r;
                diffSum += Math.Abs(l - r);
            }
        }
        Assert.True(energyL > 0.5 && energyR > 0.5, "Moody classical score should produce audible stereo energy.");
        Assert.True(diffSum > 0.1, "Concert-hall stereo reverb & pianist panning should produce genuine stereo width.");

        // 2. Verify every wet-lab SFX kind renders clean audible audio when music is off
        audio.MusicEnabled = false;
        foreach (var kind in Enum.GetValues<BioLabSfxKind>())
        {
            var sfxEngine = new BioLabSoundEffects();
            sfxEngine.Trigger(kind, pan: 0.2f, volume: 1.0f);
            var sfxBuf = new float[4096 * 2];
            sfxEngine.MixIntoStereo(sfxBuf, 0.85f);
            var peak = sfxBuf.Max(s => MathF.Abs(s));
            Assert.True(peak > 0.005f && peak <= 1.0f, $"SFX '{kind}' peak was {peak}.");
        }

        // 3. Verify snapshot observation triggers SFX without throwing, and Muted produces exact silence
        var baseline = new EngineSnapshot(1, 2, "CPU", [])
        {
            WorldSize = [4000f, 3000f],
            Stats = new SimulationStatsSnapshot(1, 0, 2, 0, 0, 0, 5000),
        };
        var active = baseline with
        {
            Tick = 2,
            Stats = new SimulationStatsSnapshot(2, 1, 5, 10, 1, 1, 5200, ProjectileImpacts: 1),
            Shots = [new ShotSnapshot(new(0, 0), [1000f, 1000f], [1050f, 1000f], [10f, 0f], -7, 1, 1, 20, 10f, true)],
        };
        audio.ObserveSnapshot(baseline);
        audio.ObserveSnapshot(active);

        audio.Muted = true;
        audio.MusicEnabled = true;
        Array.Fill(buffer, 1f);
        audio.RenderMixedBlock(buffer);
        Assert.All(buffer, sample => Assert.Equal(0f, sample));
    }

    [Fact]
    public async Task AaaSettingsMenuFollowZoomAndQuitDialogWorkCleanly()
    {
        await DesktopTestApplication.Session.Dispatch(() =>
        {
            // 1. Follow, Zoom Out while following, and Stop Following cleanly
            var cell = new OrganismSnapshot(1, 1, [2000f, 1500f], [5f, 2f], 4000, 20);
            var snapshot = new EngineSnapshot(10, 1, "CPU", [cell])
            {
                WorldSize = [4000f, 3000f],
                RenderInstances = [new RenderInstanceSnapshot(1, cell.Position, 20f, 0xff6dc2b3u) { Generation = 1 }],
            };
            var viewport = new WorldViewport { DarkFieldBackdrop = true };
            var host = new Window { Width = 960, Height = 640, Content = viewport };
            var followingStates = new List<bool>();
            viewport.FollowingChanged += state => followingStates.Add(state);
            try
            {
                host.Show();
                viewport.SetSnapshot(snapshot);
                viewport.FollowKey(new OrganismKey(1, 1));
                Assert.True(viewport.IsFollowing);
                var zoomBefore = viewport.Zoom;
                viewport.ZoomOut();
                viewport.ZoomOut();
                Assert.True(viewport.Zoom < zoomBefore, "Zooming out while following must reduce zoom.");
                // Next tick keeps the user's zoomed-out level while tracking the cell
                var zoomedOut = viewport.Zoom;
                viewport.SetSnapshot(snapshot with { Tick = 11, Organisms = [cell with { Position = [2040f, 1520f] }] });
                Assert.Equal(zoomedOut, viewport.Zoom, 4);
                Assert.True(viewport.IsFollowing);

                viewport.StopFollowing();
                Assert.False(viewport.IsFollowing);
                Assert.Contains(true, followingStates);
                Assert.Contains(false, followingStates);
            }
            finally { host.Close(); }

            // 2. Capture all upgraded AAA menus if DARWINBOTS_MENU_SHOWCASE_DIR is set
            var showcaseDir = Environment.GetEnvironmentVariable("DARWINBOTS_MENU_SHOWCASE_DIR");
            void CaptureWin(Window w, string file)
            {
                if (string.IsNullOrEmpty(showcaseDir)) return;
                Directory.CreateDirectory(showcaseDir);
                w.UpdateLayout();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                using var bmp = w.CaptureRenderedFrame();
                bmp?.Save(Path.Combine(showcaseDir, file), new PngBitmapEncoderOptions());
            }

            var setup = new SetupWindow(new AuditStorageService()) { WindowState = WindowState.Normal, Width = 1280, Height = 820 };
            try
            {
                setup.Show();
                if (setup.FindControl<Border>("OnboardingPanel") is { IsVisible: true } tip) tip.IsVisible = false;
                CaptureWin(setup, "01-setup-species.png");
                var tabs = setup.FindControl<TabControl>("SimulationSettingsTabs")!;
                tabs.SelectedIndex = 1; // General
                Assert.True(setup.FindControl<ScrollViewer>("GeneralSettingsScroll")!.IsVisible);
                Assert.False(setup.FindControl<ScrollViewer>("SpeciesRosterScroll")!.IsVisible);
                CaptureWin(setup, "02-setup-general.png");
            }
            finally { setup.Close(); }

            var settings = new GlobalSettingsWindow(new GlobalSettings());
            try
            {
                settings.Show();
                var tabControl = settings.FindControl<TabControl>("Tabs")!;
                Assert.Equal(8, tabControl.ItemCount);
                tabControl.SelectedIndex = 0;
                CaptureWin(settings, "03-game-settings-display.png");
                tabControl.SelectedIndex = 4;
                CaptureWin(settings, "04-game-settings-audio.png");
                tabControl.SelectedIndex = 5;
                CaptureWin(settings, "05-game-settings-controls.png");
                tabControl.SelectedIndex = 6;
                CaptureWin(settings, "09-game-settings-hud.png");
                tabControl.SelectedIndex = 7;
                CaptureWin(settings, "10-game-settings-accessibility.png");
            }
            finally { settings.Close(); }

            // 3. Verify versioned JSON persistence, corrupt-file safe fallback, conflict swap & mono/unfocused audio DSP
            var customDoc = new GameSettingsDocument
            {
                Display = new DisplayPreferences { DisplayMode = DisplayModeOption.Windowed, Resolution = "1920x1080", GameplayFpsLimit = 120, BrightnessPercent = 110 },
                Audio = new AudioPreferences { MasterVolume = 0.7f, MonoAudio = true, DynamicRange = AudioDynamicRangeOption.NightMode },
                Interface = new InterfacePreferences { PerfOverlay = PerfOverlayModeOption.Detailed, HudOpacityPercent = 85 },
            };
            var json = GamePreferences.SerializeToJson(customDoc);
            Assert.Contains("\"schemaVersion\": 1", json);
            var parsed = GamePreferences.ParseJsonOrDefault(json);
            Assert.Equal("1920x1080", parsed.Display.Resolution);
            Assert.True(parsed.Audio.MonoAudio);
            Assert.Equal(PerfOverlayModeOption.Detailed, parsed.Interface.PerfOverlay);
            var fallback = GamePreferences.ParseJsonOrDefault("{ corrupt json !!!");
            Assert.Equal(1, fallback.SchemaVersion);
            Assert.Equal("Native", fallback.Display.Resolution);

            using (var monoAudio = new BioLabAudioEngine { MusicEnabled = true, MonoAudio = true, DynamicRange = AudioDynamicRangeOption.NightMode })
            {
                var buf = new float[2048 * 2];
                monoAudio.RenderMixedBlock(buf);
                for (var i = 0; i < buf.Length; i += 2)
                    Assert.Equal(buf[i], buf[i + 1]);
                monoAudio.MuteWhenUnfocused = true;
                monoAudio.SetApplicationFocused(false);
                monoAudio.RenderMixedBlock(buf);
                Assert.All(buf, s => Assert.Equal(0f, s));
            }

            var simSettings = new AdvancedSettingsWindow(EnvironmentUpdate.Default, EngineSnapshot.Empty, selectedTab: 2);
            try
            {
                simSettings.Show();
                CaptureWin(simSettings, "06-simulation-settings-physics.png");
            }
            finally { simSettings.Close(); }

            var about = new AboutWindow();
            try
            {
                about.Show();
                CaptureWin(about, "07-about-window.png");
            }
            finally { about.Close(); }

            var quit = new LiveQuitSettingsWindow(hasLastExitSettings: true);
            try
            {
                quit.Show();
                CaptureWin(quit, "08-quit-dialog.png");
            }
            finally { quit.Close(); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task HoverInspectDistinctSoundtrackLiveAccessibilityAndBioLabMenuWork()
    {
        await DesktopTestApplication.Session.Dispatch(() =>
        {
            var prevDoc = GamePreferences.Snapshot;
            try
            {
                // 1. Default pond (Evolution Pond) is selected by default on fresh SetupWindow
                var setup = new SetupWindow(new AuditStorageService(), allowLastExitResume: false, loadLastExitSettings: false);
                try
                {
                    setup.Show();
                    Dispatcher.UIThread.RunJobs();
                    var evoRadio = setup.FindControl<RadioButton>("EvolutionMode");
                    var starterRadio = setup.FindControl<RadioButton>("StarterMode");
                    Assert.NotNull(evoRadio);
                    Assert.True(evoRadio!.IsChecked);
                    Assert.False(starterRadio!.IsChecked == true);
                }
                finally { setup.Close(); }

                // 2. Distinct 5-track soundtrack + CyclePlaylist (default) / RepeatTrack / Shuffle / NextTrack
                Assert.Equal(5, MoodyClassicalComposer.TrackTitles.Count);
                Assert.Equal(MusicPlaybackMode.CyclePlaylist, new AudioPreferences().PlaybackMode);
                var trackRms = new double[MoodyClassicalComposer.TrackTitles.Count];
                for (var t = 0; t < MoodyClassicalComposer.TrackTitles.Count; t++)
                {
                    var composer = new MoodyClassicalComposer { PlaybackMode = MusicPlaybackMode.RepeatTrack };
                    composer.SelectTrack(t);
                    var block = new float[44_100 * 2]; // 1 full second per track
                    composer.RenderStereo(block, 0.8f);
                    double sumSq = 0;
                    for (var i = 0; i < block.Length; i++) sumSq += block[i] * block[i];
                    trackRms[t] = Math.Sqrt(sumSq / block.Length);
                    Assert.True(trackRms[t] > 0.002, $"Track {t} ({MoodyClassicalComposer.TrackTitles[t]}) should produce audible music");
                }
                // Tracks must not be identical waveforms
                Assert.True(Math.Abs(trackRms[1] - trackRms[2]) > 0.0005 || Math.Abs(trackRms[0] - trackRms[1]) > 0.0005);

                var skipper = new MoodyClassicalComposer { PlaybackMode = MusicPlaybackMode.CyclePlaylist };
                Assert.Equal(0, skipper.CurrentTrackIndex);
                Assert.Equal(1, skipper.NextTrack());
                Assert.Equal(2, skipper.NextTrack());

                // 3. Hover/focus inspect works on Evolution, Audio, and Accessibility tabs + live Accessibility preview & revert
                var settings = new GlobalSettingsWindow(new GlobalSettings());
                try
                {
                    settings.Show();
                    Dispatcher.UIThread.RunJobs();
                    var tabs = settings.FindControl<TabControl>("Tabs")!;
                    var descTitle = settings.FindControl<TextBlock>("DescTitle")!;
                    var descBody = settings.FindControl<TextBlock>("DescBody")!;

                    // Switch to Evolution tab -> overview updates, then focus StageLength -> inspects Reduction Unit (LFOR)
                    tabs.SelectedIndex = 3;
                    Dispatcher.UIThread.RunJobs();
                    Assert.Contains("Evolution", descTitle.Text ?? "", StringComparison.OrdinalIgnoreCase);

                    var stageSlider = settings.FindControl<SettingSlider>("StageLength")!;
                    stageSlider.Focus();
                    Dispatcher.UIThread.RunJobs();
                    Assert.Equal("Reduction Unit (LFOR)", descTitle.Text);
                    Assert.Contains("resource", descBody.Text ?? "", StringComparison.OrdinalIgnoreCase);

                    // Audio tab uses clean Soundtrack / Track / Playback terminology
                    tabs.SelectedIndex = 4;
                    Dispatcher.UIThread.RunJobs();
                    var playbackBox = settings.FindControl<ComboBox>("MusicPlaybackModeBox")!;
                    Assert.Equal(0, playbackBox.SelectedIndex); // Cycle Playlist default
                    playbackBox.Focus();
                    Dispatcher.UIThread.RunJobs();
                    Assert.Equal("Playback Mode", descTitle.Text);

                    // Accessibility tab live preview (High Contrast + Colorblind + ExtraLarge font) updates IMMEDIATELY
                    tabs.SelectedIndex = 7;
                    Dispatcher.UIThread.RunJobs();
                    var hcToggle = settings.FindControl<CheckBox>("HighContrastToggle")!;
                    var cbBox = settings.FindControl<ComboBox>("ColorblindModeBox")!;
                    var fontBox = settings.FindControl<ComboBox>("FontSizeBox")!;
                    hcToggle.IsChecked = true;
                    cbBox.SelectedIndex = (int)ColorblindModeOption.Deuteranopia;
                    fontBox.SelectedIndex = (int)UiFontSizeOption.ExtraLarge;
                    Dispatcher.UIThread.RunJobs();
                    Assert.True(GamePreferences.Accessibility.HighContrastMode);
                    Assert.Equal(ColorblindModeOption.Deuteranopia, GamePreferences.Accessibility.ColorblindMode);
                    Assert.Equal(UiFontSizeOption.ExtraLarge, GamePreferences.Accessibility.FontSize);

                    // Clicking Cancel reverts live accessibility preview back to initial state
                    var cancelBtn = settings.FindControl<Button>("CancelButton")!;
                    cancelBtn.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                    Dispatcher.UIThread.RunJobs();
                    Assert.Equal(prevDoc.Accessibility.HighContrastMode, GamePreferences.Accessibility.HighContrastMode);
                    Assert.Equal(prevDoc.Accessibility.FontSize, GamePreferences.Accessibility.FontSize);
                }
                finally
                {
                    if (settings.IsVisible) settings.Close();
                }

                // 4. Bio-Lab HUD has Fast Mode, Speed, Auto-Cam, Esc Game Menu, and caption-safe top-right zoom controls
                var main = new MainWindow(
                    [],
                    new WorldSetupOptions(),
                    NativeEngineClientFactory.Instance,
                    new AuditStorageService(),
                    null);
                try
                {
                    main.Width = 1280;
                    main.Height = 800;
                    main.Show();
                    main.SetBioLabHudMode(true);
                    Dispatcher.UIThread.RunJobs();

                    var fastToggle = main.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ToggleButton>()
                        .FirstOrDefault(b => b.Name == "BioLabFastModeToggle");
                    var speedBtn = main.GetVisualDescendants().OfType<Button>()
                        .FirstOrDefault(b => b.Name == "BioLabSpeedButton");
                    var autoCam = main.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ToggleButton>()
                        .FirstOrDefault(b => b.Name == "BioLabAutoDirectorToggle");
                    var camTools = main.FindControl<StackPanel>("CameraToolsPanel");

                    Assert.NotNull(fastToggle);
                    Assert.NotNull(speedBtn);
                    Assert.NotNull(autoCam);
                    Assert.Equal("Auto-Cam", autoCam!.Content?.ToString());
                    Assert.NotNull(camTools);
                    Assert.True(camTools!.Margin.Top >= 36, "CameraToolsPanel must sit below Windows caption buttons in Bio-Lab HUD");

                    // Toggle Pause Game Menu with Esc / TogglePauseMenu
                    Assert.False(main.IsPauseMenuOpen);
                    main.TogglePauseMenu();
                    Dispatcher.UIThread.RunJobs();
                    Assert.True(main.IsPauseMenuOpen);
                    main.TogglePauseMenu();
                    Dispatcher.UIThread.RunJobs();
                    Assert.False(main.IsPauseMenuOpen);

                    // Accessibility & brightness settings propagate straight to WorldViewport
                    GamePreferences.ApplyDocument(prevDoc with
                    {
                        Display = prevDoc.Display with { BrightnessPercent = 115 },
                        Graphics = prevDoc.Graphics with { ShowVignette = false },
                        Accessibility = prevDoc.Accessibility with { HighContrastMode = true, DisableCellPulse = true, ColorblindMode = ColorblindModeOption.Tritanopia },
                    }, persist: false);
                    Dispatcher.UIThread.RunJobs();
                    var viewport = main.FindControl<WorldViewport>("Viewport")!;
                    Assert.Equal(1.15, viewport.DishBrightness, 2);
                    Assert.False(viewport.ShowVignette);
                    Assert.True(viewport.HighContrastMode);
                    Assert.True(viewport.DisableCellPulse);
                    Assert.Equal(ColorblindModeOption.Tritanopia, viewport.ColorblindMode);
                }
                finally { main.Close(); }
            }
            finally
            {
                GamePreferences.ApplyDocument(prevDoc, persist: false);
            }
        }, CancellationToken.None);
    }
}
