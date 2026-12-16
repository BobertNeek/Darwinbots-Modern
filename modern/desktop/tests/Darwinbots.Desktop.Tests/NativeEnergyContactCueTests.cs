using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Darwinbots.Desktop.Controls;
using Darwinbots.Desktop.Core;
using Xunit;

namespace Darwinbots.Desktop.Tests;

public sealed class NativeEnergyContactCueTests
{
    [Fact]
    public async Task NativeEnergySparkLeavesAngularGapsUnlikeTheSelectedRim()
    {
        const int width = 480, height = 270, energyX = 140, fixedX = 230, pickedX = 330, y = 135;
        const int unitsPerPixel = 10;
        // Genuine fit cameras paint a tiny native core. A 1:1 world/pixel
        // fixture fills the entire test annulus with the original 8px flash.
        static float World(int pixel) => pixel * unitsPerPixel;
        var actors = new[] { energyX, fixedX, pickedX }
            .Select((x, i) => new OrganismSnapshot((uint)i, 0, [World(x), World(y)], [0, 0], 700, 9, 2))
            .ToArray();
        var moving = new ShotSnapshot(new(9, 0), [World(energyX), World(y)], [World(energyX + 4), World(y)], [World(4), 0], -2, 20, 0, 10, 20, true, 0xff00ffff)
            { Alive = false };
        var stationary = moving with { Start = [World(fixedX), World(y)], End = [World(fixedX), World(y)], Velocity = [0, 0] };
        var inFlight = moving with { Start = [World(100), World(180)], End = [World(104), World(180)], ImpactFlash = false, Alive = true };
        var native = new EngineSnapshot(5, actors.Length, "CPU", actors)
        {
            WorldSize = [World(width), World(height)], NativeCycle = 5, NativeScenePalette = new(0xffbadddc, 0xff0c251c),
            RenderInstances = actors.Select(b => new RenderInstanceSnapshot(b.Slot, b.Position, World(8), 0xfff3f6d9)
                { Generation = 0, Skin = [] }).ToArray(),
            Shots = [moving, stationary, inFlight],
        };

        await DesktopTestApplication.Session.Dispatch(() =>
        {
            var view = new WorldViewport
            {
                FixedRatio = true, ShowSelectedVision = false, ShowMovementVectors = false,
                ShowResourceGauges = false, ShowDeathPoffs = false, AmbientWaterMotion = false,
                // Compare the impact with the next tick without animating the underlying membrane.
                DisableCellPulse = true,
            };
            var window = new Window { Content = view, Width = width, Height = height };
            using var frame = new RenderTargetBitmap(new PixelSize(width, height), new Vector(96, 96));
            window.Show();
            try
            {
                window.UpdateLayout();
                view.SetSnapshot(native);
                Assert.Equal(1d, view.Zoom);
                view.SelectSlot(2);
                var active = Read();
                view.ShowShotImpacts = false;
                var quietPicked = Read();
                view.SelectKey(null);
                var quiet = Read();
                Assert.InRange(Sectors(active, quietPicked, energyX, 3, 8), 5, 17);
                Assert.InRange(Sectors(active, quietPicked, fixedX, 3, 8), 5, 17);
                Assert.InRange(Sectors(quietPicked, quiet, pickedX, 6, 13), 22, 24);
                foreach (var x in new[] { energyX, fixedX })
                {
                    var at = (y * width + x) * 4;
                    Assert.Equal(new byte[] { 255, 255, 255 }, active.AsSpan(at, 3).ToArray());
                }
                var flying = (180 * width + 104) * 4;
                Assert.Equal(new byte[] { 0, 255, 255 }, active.AsSpan(flying, 3).ToArray());
                Assert.True(active.AsSpan(flying, 3).SequenceEqual(quiet.AsSpan(flying, 3)));

                view.ShowShotImpacts = true;
                view.SetSnapshot(native with { Tick = 6, Shots = [inFlight] });
                Assert.Equal(quiet, Read());
            }
            finally { window.Close(); }

            byte[] Read()
            {
                for (var repeat = 0; repeat < 4; repeat++) frame.Render(view);
                using var rgba = new WriteableBitmap(frame.PixelSize, frame.Dpi, PixelFormat.Rgba8888, AlphaFormat.Unpremul);
                using var pixels = rgba.Lock();
                frame.CopyPixels(pixels);
                Assert.Equal(width * 4, pixels.RowBytes);
                var values = new byte[pixels.RowBytes * height];
                Marshal.Copy(pixels.Address, values, 0, values.Length);
                return values;
            }

            static int Sectors(byte[] a, byte[] b, int cx, int inner, int outer)
            {
                var hit = new bool[24];
                for (var dy = -outer; dy <= outer; dy++)
                for (var dx = -outer; dx <= outer; dx++)
                {
                    var rr = dx * dx + dy * dy;
                    if (rr < inner * inner || rr > outer * outer) continue;
                    var at = ((y + dy) * width + cx + dx) * 4;
                    var change = Math.Abs(.2126 * (a[at] - b[at]) + .7152 * (a[at + 1] - b[at + 1])
                        + .0722 * (a[at + 2] - b[at + 2]));
                    if (change < 22) continue;
                    var angle = (Math.Atan2(dy, dx) + Math.PI) / (2 * Math.PI);
                    hit[(int)Math.Floor(angle * 24) % 24] = true;
                }
                return hit.Count(x => x);
            }
        }, CancellationToken.None);
    }
}
