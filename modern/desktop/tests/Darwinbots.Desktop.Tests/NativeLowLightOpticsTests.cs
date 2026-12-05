using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Darwinbots.Desktop.Controls;
using Darwinbots.Desktop.Core;
using Xunit;

namespace Darwinbots.Desktop.Tests;

public sealed class NativeLowLightOpticsTests
{
    private const int Width = 960, Height = 600;
    private const uint NearBlackPlate = 0xff101415, BrightPlate = 0xffc6c3b6;
    private static readonly uint[] Pigments =
        [0xff080b0a, 0xff101c19, 0xff161416, 0xff222834, 0xff404143, 0xff66706b, 0xff54cbbe, 0xffebba98];

    [Fact]
    public async Task DarkNativeContoursStayVisibleAndWarmCacheFollowsTheArena()
    {
        using var engine = new NativeEngineClient(new WorldSetupOptions
        {
            Backend = "Cpu", Seed = 723, WorldWidth = 4800, WorldHeight = 3000,
            FixedBotRadii = true, BrownianMotion = 0, PopulationCapacity = 32,
            ToroidalWorld = false, WrapX = false, WrapY = false,
        });
        for (var i = 0; i < Pigments.Length; i++)
        {
            var x = .19f + i % 4 * .20f;
            var y = .29f + i / 4 * .41f;
            var motion = i == 3 ? "start stop" : $"start {34 + i * 2} .up store {28 + i * 4} .aimdx store stop";
            engine.ImportSpecies(new SpeciesImport($"Moving culture {i}", motion, i == 3, Pigments[i], 1, 2500, 0, false, 0)
            {
                Placement = new SpeciesPlacement { Left = x, Right = x, Top = y, Bottom = y },
            });
        }
        engine.Tick(6);
        var native = engine.Snapshot();
        Assert.Equal(8, native.Population);
        Assert.NotNull(native.NativeCycle);
        var palette = Assert.IsType<NativeScenePaletteSnapshot>(native.NativeScenePalette);
        EngineSnapshot Plate(EngineSnapshot source, uint arena) => source with { NativeScenePalette = palette with { ArenaArgb = arena } };
        var stress = Plate(native, NearBlackPlate);

        // Multiple visible bodies share the same tint/material so cache admission
        // is exercised, not just the per-pigment reference path of the first scene.
        foreach (var body in native.RenderInstances)
            engine.SetOrganismColor(body.Slot, body.Generation, Pigments[0]);
        var samePigment = engine.Snapshot();
        var dark = Plate(samePigment, NearBlackPlate);
        var bright = Plate(samePigment, BrightPlate);

        await DesktopTestApplication.Session.Dispatch(() =>
        {
            WorldViewport View() => new()
            {
                FixedRatio = true, ToroidalWorld = false, ShowResourceGauges = false,
                ShowMovementVectors = false, ShowSelectedVision = false,
            };
            var warm = View();
            var host = new Window { Content = warm, Width = Width, Height = Height };
            using var bitmap = new RenderTargetBitmap(new PixelSize(Width, Height), new Vector(96, 96));
            host.Show();
            try
            {
                host.UpdateLayout();
                var (paint, stride) = Capture(warm, stress);
                // Compare against the actual local optical background. An ocean
                // gradient should never count as contrast from a dark specimen.
                var (empty, _) = Capture(warm, stress with { RenderInstances = [], Organisms = [] });
                int[] minimum = [167, 160, 140];
                for (var slot = 0; slot < minimum.Length; slot++)
                {
                    var body = Assert.Single(native.RenderInstances, b => b.Color == Pigments[slot]);
                    var cx = (int)Math.Round(body.Position[0] * Width / native.WorldSize[0]);
                    var cy = (int)Math.Round(body.Position[1] * Height / native.WorldSize[1]);
                    var visible = 0;
                    for (var y = -16; y <= 16; y++)
                    for (var x = -16; x <= 16; x++)
                    {
                        if (x * x + y * y > 16 * 16) continue;
                        var k = (cy + y) * stride + (cx + x) * 4;
                        var contrast = Math.Max(Math.Abs(paint[k] - empty[k]),
                            Math.Max(Math.Abs(paint[k + 1] - empty[k + 1]), Math.Abs(paint[k + 2] - empty[k + 2])));
                        if (contrast >= 24) visible++;
                    }
                    Assert.True(visible >= minimum[slot], $"Near-black native pigment {body.Color:x8} only has {visible} moderately distinct pixels.");
                }

                var warmDark = Capture(warm, dark).Pixels;
                var brightAfterDark = Capture(warm, bright).Pixels;
                var darkAgain = Capture(warm, dark).Pixels;
                Assert.Equal(warmDark, darkAgain);

                // Compare against a viewport with no cached low-light sprites.
                var fresh = View();
                host.Content = fresh;
                host.UpdateLayout();
                Assert.Equal(brightAfterDark, Capture(fresh, bright).Pixels);
                Assert.Equal(warmDark, Capture(fresh, dark).Pixels);
            }
            finally { host.Close(); }

            (byte[] Pixels, int Stride) Capture(WorldViewport view, EngineSnapshot snapshot)
            {
                view.SetSnapshot(snapshot);
                for (var frame = 0; frame < 5; frame++) bitmap.Render(view);
                using var rgba = new WriteableBitmap(bitmap.PixelSize, bitmap.Dpi, PixelFormat.Rgba8888, AlphaFormat.Unpremul);
                using var pixels = rgba.Lock();
                bitmap.CopyPixels(pixels);
                var bytes = new byte[pixels.RowBytes * Height];
                Marshal.Copy(pixels.Address, bytes, 0, bytes.Length);
                return (bytes, pixels.RowBytes);
            }
        }, CancellationToken.None);
    }
}
