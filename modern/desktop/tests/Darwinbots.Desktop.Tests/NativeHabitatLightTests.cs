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

public sealed class NativeHabitatLightTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task NativeMixedDayRevealsOnlyRealLightWithoutChangingSaveOrClassic(bool wrapX, bool wrapY)
    {
        using var native = FindRealSplitBand(wrapX, wrapY);
        native.ImportSpecies(new SpeciesImport("Native light probes", "start stop", true, 0xff080b0a, 48, 7000, 0, false, 0)
        {
            Placement = new SpeciesPlacement { Left = .02f, Right = .98f, Top = .16f, Bottom = .85f },
        });
        native.Tick(4);
        var snapshot = native.Snapshot();
        Assert.True(snapshot.NativeSunOn);
        var light = Assert.IsType<NativeLightFieldSnapshot>(snapshot.NativeLightField);
        var overflow = Assert.IsType<NativeLightSpan>(light.Overflow);
        Assert.Equal(native.ReadNativeProcessCaches().LightAvailability, light.OccupiedFraction);

        var samples = snapshot.Organisms.Where(a => a.Chloroplasts > 0).ToArray();
        Assert.Equal(48, samples.Length);
        Assert.Contains(samples, a => IsLit(a.Position[0], light.Primary));
        Assert.Contains(samples, a => IsLit(a.Position[0], overflow));
        Assert.Contains(samples, a => !IsLit(a.Position[0], light.Primary) && !IsLit(a.Position[0], overflow));
        Assert.All(samples, plant => Assert.Equal(
            IsLit(plant.Position[0], light.Primary) || IsLit(plant.Position[0], overflow),
            plant.Memory.Any(cell => cell.Address == 218 && cell.Value == 1)));

        var save = native.Save();
        await DesktopTestApplication.Session.Dispatch(() =>
        {
            var view = new WorldViewport
            {
                FixedRatio = true, WrapX = wrapX, WrapY = wrapY, ShowResourceGauges = false,
                ShowSelectedVision = false, ShowMovementVectors = false, ShowDeathPoffs = false,
            };
            var host = new Window { Width = 960, Height = 600, Content = view };
            using var image = new RenderTargetBitmap(new PixelSize(960, 600), new Vector(96, 96));
            host.Show();
            try
            {
                host.UpdateLayout();
                view.SetSnapshot(snapshot);
                var raw = Paint();
                Assert.Equal(1, view.Zoom);
                view.SetSnapshot(snapshot with { NativeLightField = null });
                var unknown = Paint();
                view.SetSnapshot(snapshot with { NativeSunOn = false });
                Assert.Equal(unknown, Paint());

                const int y = 39; // native specimen placement starts well below the probe row
                var sunA = ProjectCenter(light.Primary);
                var sunB = ProjectCenter(overflow);
                var sh = (sunA + sunB) / 2;
                Assert.NotEqual(Rgb(unknown, sunA, y), Rgb(raw, sunA, y));
                Assert.NotEqual(Rgb(unknown, sunB, y), Rgb(raw, sunB, y));
                Assert.Equal(Rgb(unknown, sh, y), Rgb(raw, sh, y));
                // Even when a camera shows space outside the simulated field,
                // the published light must not fill the unplotted empty flank.
                Assert.Equal(Rgb(unknown, 842, y), Rgb(raw, 842, y));

                view.OldColors = true;
                view.SetSnapshot(snapshot);
                var classic = Paint();
                view.SetSnapshot(snapshot with { NativeLightField = null });
                Assert.Equal(classic, Paint());
            }
            finally { host.Close(); }

            static int ProjectCenter(NativeLightSpan span) => (int)((span.Left + span.Right) * .025);

            byte[] Paint()
            {
                image.Render(view);
                using var rgba = new WriteableBitmap(image.PixelSize, image.Dpi, PixelFormat.Rgba8888, AlphaFormat.Unpremul);
                using var pixels = rgba.Lock();
                image.CopyPixels(pixels);
                Assert.Equal(960 * 4, pixels.RowBytes);
                var data = new byte[pixels.RowBytes * pixels.Size.Height];
                Marshal.Copy(pixels.Address, data, 0, data.Length);
                return data;
            }
        }, CancellationToken.None);
        Assert.Equal(save, native.Save());

        Assert.False(native.ToggleNativeSun());
        var night = native.Snapshot();
        Assert.False(night.NativeSunOn);
        Assert.Equal(light, night.NativeLightField);
    }

    private static NativeEngineClient FindRealSplitBand(bool wrapX, bool wrapY)
    {
        for (ulong seed = 1; seed <= 32; seed++)
        {
            var native = new NativeEngineClient(new WorldSetupOptions
            {
                Backend = "Cpu", Seed = seed, WorldWidth = 16000, WorldHeight = 12000,
                PopulationCapacity = 90, BrownianMotion = 0, FixedBotRadii = true,
                WrapX = wrapX, WrapY = wrapY, ToroidalWorld = wrapX && wrapY,
                Vegetation = Db2VegetationOptions.Default with { StartChloroplasts = 8_000, SunOnRandom = true },
            });
            if (native.Snapshot().NativeLightField is { Overflow: { } extra } field
                && field.Primary.Right - field.Primary.Left >= 1024 && extra.Right - extra.Left >= 1024)
                return native;
            native.Dispose();
        }

        throw new InvalidOperationException("No real split daylight fixture was found.");
    }

    private static bool IsLit(float x, NativeLightSpan span) => x >= span.Left && x <= span.Right;

    private static uint Rgb(byte[] rgba, int x, int y)
    {
        var k = (y * 960 + x) * 4;
        return (uint)rgba[k] << 16 | (uint)rgba[k + 1] << 8 | rgba[k + 2];
    }
}
