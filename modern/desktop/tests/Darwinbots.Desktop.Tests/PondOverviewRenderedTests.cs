using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Darwinbots.Desktop.Controls;
using Darwinbots.Desktop.Core;
using Xunit;

namespace Darwinbots.Desktop.Tests;

public sealed class PondOverviewRenderedTests
{
    [Fact]
    public Task ReusesRepeatedInteriorsWithinTheBudgetAndDropsThemWhenDpiChanges() =>
        DesktopTestApplication.Session.Dispatch(() =>
        {
            var cache = new OrganicCellRenderer.OverviewCache();
            try
            {
                cache.BeginFrame(1);
                Bitmap? Cell(uint tint, double radius = 10, double energy = .9) =>
                    cache.Get(radius, Color.FromUInt32(tint), true, 5, energy, 0, 1.055);
                const uint green = 0xff65dc9a;
                Assert.Null(Cell(green));
                var leaf = Assert.IsAssignableFrom<Bitmap>(Cell(green));
                Assert.Same(leaf, Cell(green));
                Assert.Null(Cell(green, energy: .1));
                Assert.NotSame(leaf, Assert.IsAssignableFrom<Bitmap>(Cell(green, energy: .1)));
                Assert.Null(Cell(green, 25));
                Assert.Null(Cell(green, 25));
                for (var frame = 0; frame < 12; ++frame)
                {
                    cache.BeginFrame(1);
                    Assert.Same(leaf, Cell(green));
                    for (uint i = 0; i < 24; ++i)
                    {
                        var tint = 0xff450000u + (uint)frame * 24 + i;
                        Cell(tint);
                        Cell(tint);
                    }
                    Assert.InRange(cache.Count, 2, OrganicCellRenderer.OverviewCache.Capacity);
                }
                Assert.Equal(OrganicCellRenderer.OverviewCache.Capacity, cache.Count);
                cache.BeginFrame(2);
                Assert.Equal(0, cache.Count);
                Assert.Null(Cell(green, 13));
                Assert.Null(Cell(green, 13));
                Assert.Equal(0, cache.Count);
            }
            finally { cache.Clear(); }
        }, CancellationToken.None);

    [Fact]
    public Task CrowdedPondKeepsTheSelectedCellExactAndRotatesItsNeighbours() =>
        DesktopTestApplication.Session.Dispatch(() =>
        {
            const int width = 720, height = 480;
            var cells = Enumerable.Range(0, 150).Select(i =>
                new OrganismSnapshot((uint)i, 0, [240 + i % 15 * 480, 240 + i / 15 * 480], [0, 0], 4000, 9, 2)).ToArray();
            var bodies = cells.Select(c => new RenderInstanceSnapshot(c.Slot, c.Position, 94, 0xff5bdcca)
                { Generation = 0, Aim = 0, Skin = [] }).ToArray();
            EngineSnapshot Scene(int count, int aim) => new(8, count, "CPU", cells.Take(count).ToArray())
            {
                WorldSize = [width * 10, height * 10], NativeCycle = 8,
                RenderInstances = bodies.Take(count).Select(b => b.Slot == 0 ? b : b with { Aim = aim }).ToArray(),
            };
            var view = new WorldViewport
            {
                FixedRatio = true, ShowSelectedVision = false, ShowSelectionDiagnostics = false,
                DarkFieldBackdrop = true, AmbientWaterMotion = false, DisableCellPulse = true,
            };
            var window = new Window { Width = width, Height = height, Content = view };
            using var frame = new RenderTargetBitmap(new PixelSize(width, height), new Vector(96, 96));
            window.Show();
            try
            {
                window.UpdateLayout();
                var alone = Read(Scene(1, 0));
                var group = Read(Scene(150, 0));
                var turned = Read(Scene(150, 314));
                Assert.Equal(Patch(alone, 24), Patch(group, 24));
                Assert.Equal(Patch(group, 24), Patch(turned, 24));
                Assert.NotEqual(Patch(group, 360), Patch(turned, 360));
                Assert.NotEqual(Patch(alone, 360), Patch(group, 360));
                PondPlayRenderedTests.Capture(window, "30-crowded");
            }
            finally { window.Close(); }

            byte[] Read(EngineSnapshot snapshot)
            {
                view.SetSnapshot(snapshot);
                view.SelectSlot(0);
                frame.Render(view);
                frame.Render(view);
                using var rgba = new WriteableBitmap(frame.PixelSize, frame.Dpi, PixelFormat.Rgba8888, AlphaFormat.Unpremul);
                using var pixels = rgba.Lock();
                frame.CopyPixels(pixels);
                var data = new byte[pixels.RowBytes * height];
                System.Runtime.InteropServices.Marshal.Copy(pixels.Address, data, 0, data.Length);
                return data;
            }
            static byte[] Patch(byte[] data, int x) => Enumerable.Range(12, 24)
                .SelectMany(y => data.AsSpan(((y * width + x) - 12) * 4, 24 * 4).ToArray()).ToArray();
        }, CancellationToken.None);
}
