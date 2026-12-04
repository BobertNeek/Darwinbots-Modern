using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Darwinbots.Desktop.Controls;
using Darwinbots.Desktop.Core;
using Xunit;

namespace Darwinbots.Desktop.Tests;

public sealed class AquariumBackdropTests
{
    [Fact]
    public async Task WaterBackdropKeepsNativeWasteInkAndFreezesWithoutAWorldAdvance()
    {
        using var native = new NativeEngineClient(new WorldSetupOptions
        {
            Backend = "Cpu", Seed = 1, WorldWidth = 4800, WorldHeight = 3000,
            PopulationCapacity = 12, FixedBotRadii = true, BrownianMotion = 0,
        });
        native.ImportDna("start -4 .shoot store 100 .shootval store stop", [2310, 1040]);
        native.ImportDna("start stop", [890, 1830]);
        var fixtures = native.Snapshot().Organisms;
        var actor = fixtures[0];
        var save = native.Save();
        var payload = Assert.IsType<JsonObject>(JsonNode.Parse(save.AsSpan(10)));
        payload["slots"]![checked((int)actor.Slot)]!["organism"]!["materials"]!["waste"] = 4200;
        var amended = System.Text.Encoding.UTF8.GetBytes(payload.ToJsonString());
        var input = new byte[10 + amended.Length];
        save.AsSpan(0, 6).CopyTo(input);
        BinaryPrimitives.WriteInt32LittleEndian(input.AsSpan(6), amended.Length);
        amended.CopyTo(input.AsSpan(10));
        native.Load(input);
        native.SetOrganismAim(actor.Slot, actor.Generation, 0);
        native.Tick(8);
        var snapshot = native.Snapshot();
        var waste = Assert.IsType<ShotSnapshot>(snapshot.Shots.FirstOrDefault(s => s.Kind == -4 && s.Alive && s.Color.HasValue));
        var color = waste.Color!.Value & 0x00ffffff;

        await DesktopTestApplication.Session.Dispatch(() =>
        {
            const int width = 720, height = 450;
            var view = new WorldViewport
            {
                FixedRatio = true, RenderSkins = true, ShowResourceGauges = false,
                ShowMovementVectors = false, ShowSelectedVision = false, ShowShotImpacts = false,
            };
            var window = new Window { Content = view, Width = width, Height = height };
            using var bitmap = new RenderTargetBitmap(new PixelSize(width, height), new Vector(96, 96));
            window.Show();
            try
            {
                window.UpdateLayout();
                view.SetSnapshot(snapshot);
                // Existing microscope surfaces admit after initial paints. Test
                // the paused optical motion only after that cache has settled.
                for (var i = 0; i < 8; i++) bitmap.Render(view);
                var water = Read();
                Assert.Equal(water, Read()); // repeated renders of one tick do not animate
                var colorSample = Pixel(water, 328, 45);
                Assert.True((colorSample & 255) > ((colorSample >> 8) & 255));
                Assert.True(((colorSample >> 8) & 255) > ((colorSample >> 16) & 255));
                var x = (int)Math.Floor(waste.End[0] * width / snapshot.WorldSize[0]);
                var y = (int)Math.Floor(waste.End[1] * height / snapshot.WorldSize[1]);
                Assert.Equal(color, Pixel(water, x, y));

                view.AmbientWaterMotion = false;
                var staticSlate = Read();
                Assert.Equal(staticSlate, Read());
                Assert.Equal(color, Pixel(staticSlate, x, y));
                Assert.Equal(colorSample, Pixel(staticSlate, 328, 45));
                var reflectionPixels = 0;
                for (var i = 0; i < water.Length; i += 4)
                {
                    var change = Math.Max(Math.Abs(water[i] - staticSlate[i]),
                        Math.Max(Math.Abs(water[i + 1] - staticSlate[i + 1]), Math.Abs(water[i + 2] - staticSlate[i + 2])));
                    if (change == 0) continue;
                    Assert.InRange(change, 1, 22);
                    reflectionPixels++;
                }
                Assert.InRange(reflectionPixels, 600, width * height / 20);

                view.AmbientWaterMotion = true;
                Assert.Equal(water, Read());
                view.RenderWaste = false;
                Assert.NotEqual(color, Pixel(Read(), x, y));

                view.RenderWaste = true;
                view.OldColors = true;
                Assert.Equal(0x000040u, Pixel(Read(), 328, 45));
                view.OldColors = false;
                view.RenderSkins = false;
                var original = Assert.IsType<NativeScenePaletteSnapshot>(snapshot.NativeScenePalette);
                Assert.Equal(original.ArenaArgb & 0x00ffffff, Pixel(Read(), 328, 45));
            }
            finally { window.Close(); }

            byte[] Read()
            {
                bitmap.Render(view);
                using var rgba = new WriteableBitmap(bitmap.PixelSize, bitmap.Dpi, PixelFormat.Rgba8888, AlphaFormat.Unpremul);
                using var pixels = rgba.Lock();
                bitmap.CopyPixels(pixels);
                Assert.Equal(width * 4, pixels.RowBytes);
                var buffer = new byte[pixels.RowBytes * height];
                Marshal.Copy(pixels.Address, buffer, 0, buffer.Length);
                return buffer;
            }
            static uint Pixel(byte[] paint, int x, int y)
            {
                var at = (y * width + x) * 4;
                return (uint)paint[at] << 16 | (uint)paint[at + 1] << 8 | paint[at + 2];
            }
        }, CancellationToken.None);
    }
}
