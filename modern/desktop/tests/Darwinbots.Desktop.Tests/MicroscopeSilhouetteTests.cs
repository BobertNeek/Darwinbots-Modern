using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Darwinbots.Desktop.Controls;
using Darwinbots.Desktop.Core;
using Xunit;

namespace Darwinbots.Desktop.Tests;

public sealed class MicroscopeSilhouetteTests
{
    [Fact]
    public async Task EveryBodyArchetypeHasADistinctSilhouetteInTheSameColourAtPlayScale()
    {
        await DesktopTestApplication.Session.Dispatch(() =>
        {
            const int width = 552, height = 168, margin = 48, stride = 90;
            uint[] families = [3, 4, 5, 6, 8, 9];
            var organisms = families.Select((family, index) => new OrganismSnapshot((uint)index, 1,
                [margin + stride * index, 53], [0, 0], 900, 42, family, Vegetable: index == 3)).ToArray();
            var instances = organisms.Select(bot => new RenderInstanceSnapshot(bot.Slot, bot.Position, 14, 0xff53d8cd)
                { Generation = 1, Vegetable = bot.Vegetable, LineageId = bot.Species, Skin = [] }).ToArray();
            var viewport = new WorldViewport
            {
                ShowSelectedVision = false, ShowMovementVectors = false, ShowResourceGauges = false, ToroidalWorld = false,
            };
            viewport.SetSnapshot(new EngineSnapshot(210, organisms.Length, "CPU", organisms)
            {
                WorldSize = [width, height], NativeCycle = 210, NativeScenePalette = new(0xffc8dddd,0xff162933),
                RenderInstances = [..instances, ..instances.Select(bot => bot with
                    { Position = [bot.Position[0], 124], Radius = 31 })],
            });
            var window = new Window { Width = width, Height = height, Content = viewport };
            window.Show();
            try
            {
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                using var frame = Assert.IsAssignableFrom<Bitmap>(window.CaptureRenderedFrame());
                if (Environment.GetEnvironmentVariable("DARWINBOTS_GUI_AUDIT_DIR") is { } dir)
                {
                    Directory.CreateDirectory(dir);
                    using var file = File.Create(Path.Combine(dir, "six-silhouettes.png"));
                    frame.Save(file, new PngBitmapEncoderOptions());
                }
                using var rgba = new WriteableBitmap(frame.PixelSize, frame.Dpi, PixelFormat.Rgba8888, AlphaFormat.Unpremul);
                using var pixels = rgba.Lock();
                frame.CopyPixels(pixels);

                bool[] Mask(int index)
                {
                    var result = new bool[35 * 35];
                    for (var v = -17; v <= 17; v++)
                    for (var u = -17; u <= 17; u++)
                    {
                        var offset = (53 + v) * pixels.RowBytes + (margin + index * stride + u) * 4;
                        var r = Marshal.ReadByte(pixels.Address, offset);
                        var g = Marshal.ReadByte(pixels.Address, offset + 1);
                        var b = Marshal.ReadByte(pixels.Address, offset + 2);
                        result[(v + 17) * 35 + u + 17] = g + b > 164 && g + b - 2*r > 75;
                    }
                    return result;
                }

                var masks = Enumerable.Range(0, families.Length).Select(Mask).ToArray();
                Assert.All(masks, mask => Assert.InRange(mask.Count(value => value), 115, 430));
                for (var i = 0; i < masks.Length; i++)
                for (var j = i + 1; j < masks.Length; j++)
                    Assert.True(masks[i].Zip(masks[j], (a, b) => a != b).Count(different => different) > 28,
                        $"Specimen families {families[i]} and {families[j]} were not visually distinct at play scale.");
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }
}
