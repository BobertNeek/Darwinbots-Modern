using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Darwinbots.Desktop.Controls;
using Darwinbots.Desktop.Core;
using Xunit;

namespace Darwinbots.Desktop.Tests;

public sealed class NativeArenaPlateTests
{
    [Fact]
    public async Task FiniteChamberEdgeFollowsTheWorldWithoutChangingClassicOrPointerSelection()
    {
        using var native = new NativeEngineClient(new WorldSetupOptions
        {
            Backend = "Cpu", Seed = 723, WorldWidth = 16000, WorldHeight = 12000,
            PopulationCapacity = 8, ToroidalWorld = false, WrapX = false, WrapY = false,
            FixedBotRadii = true, BrownianMotion = 0,
        });
        native.ImportDna("start stop", [15910, 6300]);
        native.Tick();
        var snapshot = native.Snapshot();
        var actor = Assert.Single(snapshot.Organisms);
        Assert.IsType<NativeScenePaletteSnapshot>(snapshot.NativeScenePalette);
        var key = new OrganismKey(actor.Slot, actor.Generation);

        await DesktopTestApplication.Session.Dispatch(() =>
        {
            var view = new WorldViewport
            {
                FixedRatio = true, ToroidalWorld = false, ShowSelectedVision = false,
                ShowMovementVectors = false, ShowResourceGauges = false,
            };
            var window = new Window { Content = view, Width = 960, Height = 600 };
            using var image = new RenderTargetBitmap(new PixelSize(960, 600), new Vector(96, 96));
            window.Show();
            try
            {
                window.UpdateLayout();
                view.SetSnapshot(snapshot);
                var fit = Capture();
                Assert.Equal(1d, view.Zoom);
                AssertWater(Pixel(fit, 778, 132));
                Assert.Equal(0xff142027u, Pixel(fit, 832, 132));

                view.FollowKey(key);
                var followed = Capture();
                Assert.Equal(1d, view.Zoom);
                AssertWater(Pixel(followed, 452, 132));
                Assert.Equal(Pixel(fit, 832, 132), Pixel(followed, 832, 132));
                OrganismKey? clicked = null;
                view.OrganismKeySelected += value => clicked = value;
                var pointer = view.TranslatePoint(new Point(480, 300), window)!.Value;
                window.MouseDown(pointer, MouseButton.Right, RawInputModifiers.None);
                window.MouseUp(pointer, MouseButton.Right, RawInputModifiers.None);
                Assert.Equal(key, clicked);

                view.SelectKey(null);
                view.OldColors = true;
                var classic = Capture();
                Assert.Equal(Pixel(classic, 452, 132), Pixel(classic, 832, 132));

                view.OldColors = false;
                view.WrapX = true;
                var wrapsHorizontally = Capture();
                AssertWater(Pixel(wrapsHorizontally, 832, 132));
                Assert.Equal(0xff142027u, Pixel(wrapsHorizontally, 832, 594));
            }
            finally { window.Close(); }

            (byte[] Bytes, int Row) Capture()
            {
                image.Render(view);
                using var rgba = new WriteableBitmap(image.PixelSize, image.Dpi, PixelFormat.Rgba8888, AlphaFormat.Unpremul);
                using var pixels = rgba.Lock();
                image.CopyPixels(pixels);
                var bytes = new byte[pixels.RowBytes * image.PixelSize.Height];
                Marshal.Copy(pixels.Address, bytes, 0, bytes.Length);
                return (bytes, pixels.RowBytes);
            }

            static void AssertWater(uint pixel)
            {
                var red = (pixel >> 16) & 255;
                var green = (pixel >> 8) & 255;
                var blue = pixel & 255;
                Assert.True(blue >= green + 12 && green >= red + 8, $"The native chamber background was not slate blue: {pixel:X8}.");
            }

            static uint Pixel((byte[] Bytes, int Row) paint, int x, int y)
            {
                var k = y * paint.Row + x * 4;
                return (uint)paint.Bytes[k + 3] << 24 | (uint)paint.Bytes[k] << 16 | (uint)paint.Bytes[k + 1] << 8 | paint.Bytes[k + 2];
            }
        }, CancellationToken.None);
    }
}
