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

public sealed class MicroscopeCellStateTests
{
    [Fact]
    public async Task NativeDeathLeavesAnIdentifiableSpentSpecimenBesideAPaleLiveBot()
    {
        // This is an actual native life-to-retained-corpse transition. The renderer
        // neither guesses from energy nor substitutes a renderer-authored corpse row.
        using var engine = new NativeEngineClient(new WorldSetupOptions
        {
            Backend = "Cpu", Seed = 198, WorldWidth = 3_600, WorldHeight = 2_000,
            PopulationCapacity = 24, BrownianMotion = 0,
            CorpseDecay = new(Enabled: true, DeathEnergyThreshold: 15, Period: 500),
            ToroidalWorld = false, WrapX=false, WrapY=false,
        });
        engine.ImportDna("start stop",[1440,965]);
        engine.ImportDna("start stop",[2110,1035]);
        var initial = engine.Snapshot().Organisms.OrderBy(bot => bot.Position[0]).ToArray();
        Assert.Equal(2, initial.Length);
        foreach (var robot in initial)
        {
            engine.SetOrganismColor(robot.Slot,robot.Generation,0xffffffff);
            engine.SetOrganismAim(robot.Slot,robot.Generation,110);
        }
        var living = engine.Snapshot();
        engine.SetOrganismEnergy(initial[1].Slot,initial[1].Generation,1);
        engine.Tick(3);
        var changed = engine.Snapshot();
        var dead = Assert.Single(changed.Organisms,robot => robot.IsCorpse);
        Assert.Equal(initial[1].Slot,dead.Slot);
        Assert.Equal(initial[1].Generation,dead.Generation);
        Assert.Equal(0xffffffff,Assert.Single(changed.RenderInstances,actor=>actor.Slot==dead.Slot).Color);

        await DesktopTestApplication.Session.Dispatch(() =>
        {
            const int w=600,h=320;
            var viewport=new WorldViewport { ShowResourceGauges=false, ShowMovementVectors=false, ShowSelectedVision=false,
                ShowDeathPoffs=false, ShowShotImpacts=false, ToroidalWorld=false };
            var window=new Window { Width=w, Height=h, Content=viewport };
            window.Show();
            try
            {
                (byte[] Bytes, int Row) Capture(EngineSnapshot snapshot, string? name = null)
                {
                    viewport.SetSnapshot(snapshot);
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                    using var frame=Assert.IsAssignableFrom<Bitmap>(window.CaptureRenderedFrame());
                    if (name is not null && Environment.GetEnvironmentVariable("DARWINBOTS_GUI_AUDIT_DIR") is { } output)
                    {
                        Directory.CreateDirectory(output);
                        using var stream=File.Create(Path.Combine(output,name+".png"));
                        frame.Save(stream,new PngBitmapEncoderOptions());
                    }
                    using var rgba = new WriteableBitmap(frame.PixelSize, frame.Dpi, PixelFormat.Rgba8888, AlphaFormat.Unpremul);
                    using var pixels = rgba.Lock();
                    frame.CopyPixels(pixels);
                    var bytes = new byte[pixels.RowBytes * frame.PixelSize.Height];
                    Marshal.Copy(pixels.Address, bytes, 0, bytes.Length);
                    return (bytes, pixels.RowBytes);
                }

                int ChangesInBody((byte[] Bytes, int Row) first, (byte[] Bytes, int Row) second,
                    OrganismSnapshot bot, int boxRadius)
                {
                    Assert.Equal(first.Row, second.Row);
                    var x = (int)Math.Round(w * bot.Position[0] / changed.WorldSize[0] * viewport.Zoom + viewport.Pan.X);
                    var y = (int)Math.Round(h * bot.Position[1] / changed.WorldSize[1] * viewport.Zoom + viewport.Pan.Y);
                    var delta = 0;
                    for (var yy = y - boxRadius; yy <= y + boxRadius; yy++)
                    for (var xx = x - boxRadius; xx <= x + boxRadius; xx++)
                    {
                        var offset = yy * first.Row + xx * 4;
                        if (!first.Bytes.AsSpan(offset, 3).SequenceEqual(second.Bytes.AsSpan(offset, 3))) delta++;
                    }
                    return delta;
                }

                // The control masks *only* the observed corpse flag for presentation. Position,
                // colour, lineage, direction, revision and DNA skin come from the same native tick.
                var noState = changed with { Organisms = changed.Organisms.Select(bot =>
                    bot.Slot == dead.Slot && bot.Generation == dead.Generation ? bot with { IsCorpse = false } : bot).ToArray() };
                var survivor = Assert.Single(changed.Organisms, bot => !bot.IsCorpse);
                for (var step = 0; step < 7; step++) viewport.ZoomIn();
                Capture(living, "specimen-before-native-death");
                var exposed = Capture(changed, "specimen-after-native-death");
                var masked = Capture(noState, "specimen-same-tick-without-state");
                Assert.True(ChangesInBody(exposed, masked, dead, 12) > 100, "Native corpse still has living inner detail.");
                Assert.Equal(0, ChangesInBody(exposed, masked, survivor, 12));

                viewport.FitWorld();
                for (var step = 0; step < 5; step++) viewport.ZoomOut();
                var overview = Capture(changed, "specimen-native-overview");
                Assert.True(ChangesInBody(overview, Capture(noState), dead, 3) >= 4, "The collapsed dot disappeared in overview.");
                viewport.RenderSkins = false;
                Assert.Equal(Capture(changed).Bytes, Capture(noState).Bytes);
                viewport.RenderSkins = true;
                viewport.OldColors = true;
                Assert.Equal(Capture(changed).Bytes, Capture(noState).Bytes);
                viewport.OldColors = false;
            }
            finally { window.Close(); }
        },CancellationToken.None);
    }
}
