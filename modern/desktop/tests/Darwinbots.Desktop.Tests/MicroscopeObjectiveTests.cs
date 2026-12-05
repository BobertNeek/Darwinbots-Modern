using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Platform;
using System.Runtime.InteropServices;
using Avalonia.Media.Imaging;
using Darwinbots.Desktop.Controls;
using Darwinbots.Desktop.Core;
using Xunit;

namespace Darwinbots.Desktop.Tests;

/// <summary>One fixed gameplay snapshot, three actual camera positions; no rescaling rendered frames.</summary>
public sealed class MicroscopeObjectiveTests
{
    [Fact]
    public async Task InspectTheSameMixedColonyAtThreeObjectives()
    {
        await DesktopTestApplication.Session.Dispatch(() =>
        {
            const int w = 624, h = 336;
            List<OrganismSnapshot> bots = [];
            List<RenderInstanceSnapshot> instances = [];
            List<TieSnapshot> ties = [];
            uint[] pigments = [0xff54cbbd, 0xffefad6e, 0xffc991c0, 0xffabd177];
            void Add(double x, double y, int form, double size, double angle)
            {
                var id = (uint)bots.Count;
                float[] position = [(float)(w / 2 + x), (float)(h / 2 + y)];
                var aim = (int)(-angle * 200);
                bots.Add(new(id, 1, position, [0, 0], 900, 30, (uint)(3 + form), form == 3)
                    { Radius = (float)size });
                instances.Add(new(id, position, (float)size, pigments[form])
                    { Generation = 1, Aim = aim, Vegetable = form == 3, Skin = [] });
            }
            Add(-20,-2,0,17,.29); Add(23,-12,1,15,-.67); Add(15,24,2,13,.33);
            Add(-8,-39,3,13,-.77); Add(-58,21,3,12,.91); Add(64,21,1,15,.28);
            ties.Add(new(new(0,1),new(3,1),45));
            // Separated clusters, not a uniform grid. Each is made of actual render instances.
            var random = new Random(825);
            for (int i = 0; i < 17; i++)
            {
                var theta = i * Math.Tau / 17;
                var a = Math.Cos(theta) * random.Next(95,280);
                var b = Math.Sin(theta) * random.Next(72,167);
                var form = random.Next(4);
                for (int j = 0; j < random.Next(2,5); j++)
                    Add(a+14*j+random.Next(-4,5), b+Math.Sin(j*.95+i)*12, form, random.Next(6,14), theta+j*.2);
            }
            var snapshot = new EngineSnapshot(210,bots.Count,"CPU",bots)
            {
                WorldSize = [w,h], NativeCycle = 210, NativeScenePalette = new(0xffc8dddd,0xff162933),
                RenderInstances = instances, Ties = ties,
                Shots = [new(new(0,1),[311,177],[314,176],[0,0],-7,1,1,80,7,false,0xffec9c89)],
            };
            var viewport = new WorldViewport {
                ShowResourceGauges=false, ShowMovementVectors=false, ShowSelectedVision=false,
                ToroidalWorld=false,
            };
            viewport.SetSnapshot(snapshot);
            var window = new Window { Content = viewport, Width=w, Height=h };
            window.Show();
            try
            {
                for (var step=0; step<=10; step++)
                {
                    if (step!=0) viewport.ZoomIn();
                    if (step is not (0 or 4 or 10)) continue;
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                    using var frame = Assert.IsAssignableFrom<Bitmap>(window.CaptureRenderedFrame());
                    Assert.Equal(new PixelSize(w,h),frame.PixelSize);
                    if (Environment.GetEnvironmentVariable("DARWINBOTS_GUI_AUDIT_DIR") is { } output)
                    {
                        Directory.CreateDirectory(output);
                        var objective = step switch {0=>"wide",4=>"mid",_=>"near"};
                        using var stream = File.Create(Path.Combine(output,$"colony-{objective}.png"));
                        frame.Save(stream,new PngBitmapEncoderOptions());
                    }
                }

                // At 6.19x the teal cell's pole is ~58 px from its center. It was
                // empty water under the old 28 px clamp; the actual pigment and the
                // hit target must now agree there, while a transparent corner misses.
                using var inspection = Assert.IsAssignableFrom<Bitmap>(window.CaptureRenderedFrame());
                using var rgba = new WriteableBitmap(inspection.PixelSize, inspection.Dpi, PixelFormat.Rgba8888, AlphaFormat.Unpremul);
                using (var pixels = rgba.Lock())
                {
                    inspection.CopyPixels(pixels);
                    var k = 170*pixels.RowBytes + 245*4;
                    Assert.True(Marshal.ReadByte(pixels.Address,k+1) > Marshal.ReadByte(pixels.Address,k)+36,
                        "Magnifying the cell should reveal teal material well past the previous radius limit.");
                }
                OrganismKey? hit = null;
                viewport.OrganismKeySelected += key => hit = key;
                Point AtScreen(double x, double y) => viewport.TranslatePoint(new Point(x,y),window)!.Value;
                void Pick(Point at)
                {
                    window.MouseDown(at,MouseButton.Right,RawInputModifiers.None);
                    window.MouseUp(at,MouseButton.Right,RawInputModifiers.None);
                }
                Pick(AtScreen(245,170));
                Assert.Equal(new OrganismKey(0,1),hit);
                hit=null;
                Pick(AtScreen(250,77));
                Assert.Null(hit);
                viewport.RenderSkins=false;
                Pick(AtScreen(245,170));
                Assert.Null(hit);
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }
}
