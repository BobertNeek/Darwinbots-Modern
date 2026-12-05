using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Darwinbots.Desktop.Controls;
using Darwinbots.Desktop.Core;
using Xunit;

namespace Darwinbots.Desktop.Tests;

public sealed class NativePlantOverviewTests
{
    [Fact]
    public async Task SubthresholdNativePlantsHaveTheirOwnSilhouetteEvenAtTheSamePigment()
    {
        const int width = 720, height = 450, worldWidth = 12000, worldHeight = 7500;
        const uint matchingPigment = 0xff8dbaa4;
        using var engine = new NativeEngineClient(new WorldSetupOptions
        {
            Backend = "Cpu", Seed = 733, WorldWidth = worldWidth, WorldHeight = worldHeight,
            PopulationCapacity = 20, FixedBotRadii = true, BrownianMotion = 0,
        });
        Spawn("Native plant", true, .42f);
        Spawn("Native animal", false, .63f);
        var input = engine.Snapshot();
        var plant = Assert.Single(input.Organisms, cell => cell.Vegetable);
        var animal = Assert.Single(input.Organisms, cell => !cell.Vegetable);
        foreach (var (actor, aim) in new[] { (plant, 0), (animal, 314) })
        {
            engine.SetOrganismColor(actor.Slot, actor.Generation, matchingPigment);
            engine.SetOrganismAim(actor.Slot, actor.Generation, aim);
        }
        var scene = engine.Snapshot();
        Assert.NotNull(scene.NativeCycle);
        var body = Assert.Single(scene.RenderInstances, bot => bot.Slot == plant.Slot);
        Assert.Equal(matchingPigment, body.Color);
        Assert.InRange(body.Radius * width / worldWidth, 3.25f, 5.99f);
        // Remove only the plant-role agreement for a rendering control; this
        // snapshot never enters the engine or substitutes for actual state.
        var unconfirmed = scene with
        {
            Organisms = scene.Organisms.Select(bot => bot.Slot == plant.Slot ? bot with { Vegetable = false } : bot).ToArray(),
        };
        var spent = scene with
        {
            Organisms = scene.Organisms.Select(bot => bot.Slot == plant.Slot ? bot with { IsCorpse = true } : bot).ToArray(),
        };
        var spentUnconfirmed = spent with
        {
            Organisms = spent.Organisms.Select(bot => bot.Slot == plant.Slot ? bot with { Vegetable = false } : bot).ToArray(),
        };

        await DesktopTestApplication.Session.Dispatch(() =>
        {
            var view = new WorldViewport
            {
                FixedRatio = true, ShowResourceGauges = false, ShowSelectedVision = false,
                ShowMovementVectors = false, ShowDeathPoffs = false, AmbientWaterMotion = false,
            };
            var window = new Window { Width = width, Height = height, Content = view };
            using var target = new RenderTargetBitmap(new PixelSize(width, height), new Vector(96, 96));
            window.Show();
            try
            {
                window.UpdateLayout();
                var actual = Capture(scene);
                var control = Capture(unconfirmed);
                var x = body.Position[0] * width / worldWidth;
                var y = body.Position[1] * height / worldHeight;
                var changed = 0;
                for (var row = 0; row < height; row++)
                for (var column = 0; column < width; column++)
                {
                    var at = (row * width + column) * 4;
                    if (actual.AsSpan(at, 3).SequenceEqual(control.AsSpan(at, 3))) continue;
                    Assert.True(Math.Abs(row - y) < 7 && Math.Abs(column - x) < 7);
                    changed++;
                }
                Assert.InRange(changed, 14, 100);
                Assert.Equal(Capture(spent), Capture(spentUnconfirmed));
                view.OldColors = true;
                Assert.Equal(Capture(scene), Capture(unconfirmed));
                view.OldColors = false;

                OrganismKey? hit = null;
                view.OrganismKeySelected += selected => hit = selected;
                foreach (var snapshot in new[] { scene, unconfirmed })
                {
                    view.SetSnapshot(snapshot);
                    var pointer = view.TranslatePoint(new Point(x, y), window)!.Value;
                    window.MouseDown(pointer, MouseButton.Right, RawInputModifiers.None);
                    window.MouseUp(pointer, MouseButton.Right, RawInputModifiers.None);
                    Assert.Equal(new OrganismKey(plant.Slot, plant.Generation), hit);
                }
            }
            finally { window.Close(); }

            byte[] Capture(EngineSnapshot snapshot)
            {
                view.SetSnapshot(snapshot);
                for (var warm = 0; warm < 4; warm++) target.Render(view);
                using var bitmap = new WriteableBitmap(target.PixelSize, target.Dpi, PixelFormat.Rgba8888, AlphaFormat.Unpremul);
                using var pixels = bitmap.Lock();
                target.CopyPixels(pixels);
                Assert.Equal(width * 4, pixels.RowBytes);
                var value = new byte[pixels.RowBytes * height];
                Marshal.Copy(pixels.Address, value, 0, value.Length);
                return value;
            }
        }, CancellationToken.None);

        void Spawn(string name, bool vegetable, float left)
        {
            engine.ImportSpecies(new SpeciesImport(name, "start stop", vegetable, matchingPigment, 1, 7000, 0, false, 0)
            {
                Placement = new SpeciesPlacement { Left = left, Right = left + .03f, Top = .43f, Bottom = .48f },
            });
        }
    }
}
