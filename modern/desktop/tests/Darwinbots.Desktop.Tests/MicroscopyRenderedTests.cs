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

public sealed class MicroscopyRenderedTests
{
    [Fact]
    public async Task OrdinaryObjectiveGivesOnlyAnAirborneCourierACompactFacet()
    {
        await DesktopTestApplication.Session.Dispatch(() =>
        {
            const int width = 480, height = 300;
            const int x = 240, y = 135;
            const uint cyan = 0xff00ffff;
            var key = new OrganismKey(0, 1);
            var ordinary = new ShotSnapshot(key, [6005, 7005], [6005, 7005], [0, 0], -2, 1, 4, 20, 10, false, cyan);
            var courier = ordinary with { Kind = -7, End = [8005, 4505], Start = [7945, 4505] };
            var actor = new OrganismSnapshot(key.Slot, key.Generation, [8005, 6905], [0, 0], 900, 60);
            var snapshot = new EngineSnapshot(8, 1, "CPU", [actor])
            {
                WorldSize = [16000, 10000], NativeCycle = 8, NativeScenePalette = new(0xffcadcda, 0xff3d2c08),
                RenderInstances = [new(key.Slot, actor.Position, 60, cyan) { Generation = key.Generation }],
            };
            var view = new WorldViewport
            {
                ToroidalWorld = false, FixedRatio = true, ShowResourceGauges = false,
                ShowMovementVectors = false, ShowSelectedVision = false,
            };
            var window = new Window { Content = view, Width = width, Height = height };
            using var image = new RenderTargetBitmap(new PixelSize(width, height), new Vector(96, 96));
            window.Show();
            try
            {
                window.UpdateLayout();
                Assert.Equal(1d, view.Zoom);
                byte[] Capture(params ShotSnapshot[] shots)
                {
                    view.SetSnapshot(snapshot with { Shots = shots });
                    image.Render(view);
                    using var rgba = new WriteableBitmap(image.PixelSize, image.Dpi, PixelFormat.Rgba8888, AlphaFormat.Unpremul);
                    using var pixels = rgba.Lock();
                    image.CopyPixels(pixels);
                    var bytes = new byte[pixels.RowBytes * height];
                    Marshal.Copy(pixels.Address, bytes, 0, bytes.Length);
                    Assert.Equal(4 * width, pixels.RowBytes);
                    return bytes;
                }
                var quiet = Capture(ordinary);
                var shown = Capture(ordinary, courier);
                var changed = 0;
                for (var py = 0; py < height; py++)
                for (var px = 0; px < width; px++)
                {
                    var at = (py * width + px) * 4;
                    if (quiet.AsSpan(at, 3).SequenceEqual(shown.AsSpan(at, 3))) continue;
                    changed++;
                    Assert.InRange(px, x - 3, x + 3);
                    Assert.InRange(py, y - 3, y + 3);
                }
                Assert.InRange(changed, 10, 32);
                Assert.Equal(new byte[] { 0, 255, 255 }, shown.AsSpan((y * width + x) * 4, 3).ToArray());
                Assert.Equal(quiet, Capture(ordinary, courier with { Stored = true }));
                Assert.Equal(quiet, Capture(ordinary, courier with { Alive = false }));
                view.OldColors = true;
                var classicQuiet = Capture(ordinary);
                var classicShot = Capture(ordinary, courier);
                Assert.Equal(1, Enumerable.Range(0, width * height).Count(i =>
                    !classicQuiet.AsSpan(i * 4, 3).SequenceEqual(classicShot.AsSpan(i * 4, 3))));
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task RealViewportAddsCellReliefAndVirusShellWithoutRecoloringDistantBotsOrSavedPacket()
    {
        await DesktopTestApplication.Session.Dispatch(() =>
        {
            const int width = 540, height = 272;
            const double zoom = 1.2 * 1.2 * 1.2 * 1.2;
            static float[] At(double x, double y) =>
                [(float)((x - width / 2.0)/zoom + width/2.0), (float)((y-height/2.0)/zoom + height/2.0)];
            var cells = new (double X,double Y,int R,int Aim,uint Species,uint Pigment)[] {
                (100,80,28,0,3,0xff63c5ba), (208,64,26,190,1,0xffe6a56b), (344,84,24,425,2,0xffbea4db),
                (431,63,26,100,4,0xffa0c486), (64,178,15,310,4,0xffa0c486),
                (133,194,23,90,2,0xffbea4db), (205,157,19,0,3,0xff63c5ba),
                (311,193,28,480,1,0xffe6a56b), (387,194,17,300,4,0xffa0c486),
                (453,174,8,140,1,0xffe6a56b), (498,187,3,0,3,0xff63c5ba),
            };
            var bots = cells.Select((c,i) => new OrganismSnapshot((uint)i, 1, At(c.X,c.Y), [0,0], 900, 10,
                Species:c.Species, Vegetable:c.Species==4)).ToArray();
            var snapshot = new EngineSnapshot(20, bots.Length, "CPU", bots)
            {
                WorldSize = [width, height], NativeCycle = 20, NativeScenePalette = new(0xffcedded,0xff15272e),
                RenderInstances = cells.Select((c,i) => new RenderInstanceSnapshot((uint)i,bots[i].Position,
                    (float)(c.R/zoom),c.Pigment) { Generation=1, Aim=c.Aim, Vegetable=c.Species==4, Skin=[] }).ToArray(),
                Shots = [
                    new(new(0,1),At(258,112),At(269,114),[0,0],-7,1,1,90,10,false,0xfff69c85),
                    new(new(0,1),At(274,112),At(280,114),[0,0],-2,1,1,90,10,false,0xfff69c85),
                ],
            };
            var viewport=new WorldViewport { ShowResourceGauges=false, ShowMovementVectors=false, ShowSelectedVision=false,
                ToroidalWorld=false };
            viewport.SetSnapshot(snapshot);
            var window=new Window { Width=width, Height=height, Content=viewport };
            window.Show();
            try
            {
                for (var i=0;i<4;i++) viewport.ZoomIn();
                viewport.SelectKey(new(0,1));
                (byte[] Rgba, int Row) Capture(bool skins, string name)
                {
                    viewport.RenderSkins=skins;
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                    using var frame=Assert.IsAssignableFrom<Bitmap>(window.CaptureRenderedFrame());
                    if (Environment.GetEnvironmentVariable("DARWINBOTS_GUI_AUDIT_DIR") is { } output)
                    {
                        Directory.CreateDirectory(output);
                        using var file=File.Create(Path.Combine(output,name));
                        frame.Save(file,new PngBitmapEncoderOptions());
                    }
                    using var rgba=new WriteableBitmap(frame.PixelSize,frame.Dpi,PixelFormat.Rgba8888,AlphaFormat.Unpremul);
                    using var locked=rgba.Lock();
                    frame.CopyPixels(locked);
                    var bytes=new byte[locked.RowBytes*frame.PixelSize.Height];
                    Marshal.Copy(locked.Address,bytes,0,bytes.Length);
                    return (bytes,locked.RowBytes);
                }
                var classic=Capture(false,"microscope-classic.png");
                var remaster=Capture(true,"microscope-remaster.png");
                Assert.Equal(classic.Row,remaster.Row);
                int Diff(int left,int top,int right,int bottom)
                {
                    var changed=0;
                    for (var y=top;y<bottom;y++)
                    for (var x=left;x<right;x++)
                    {
                        var k=y*classic.Row+4*x;
                        if (!classic.Rgba.AsSpan(k,3).SequenceEqual(remaster.Rgba.AsSpan(k,3))) changed++;
                    }
                    return changed;
                }
                Assert.True(Diff(82,67,120,92)>550, "The close organism lost its optical relief.");
                Assert.True(Diff(265,110,274,119)>5, "The magnified virus shell is missing.");
                // Stop before the y=192 grid line: the slide grid changes contrast, the dot must not.
                Assert.Equal(0,Diff(493,183,504,191));
                // Original native packet pigment survives even with a shell, on the same endpoint pixel.
                var ink = false;
                for (int y=112;y<=115;y++)
                for (int x=267;x<=270;x++)
                {
                    int k=y*remaster.Row+4*x;
                    ink |= remaster.Rgba[k]==0xf6 && remaster.Rgba[k+1]==0x9c && remaster.Rgba[k+2]==0x85;
                }
                Assert.True(ink);

                // Move the actual camera, not the image: saved-color normal and virus packets
                // share pigment, while only the virus acquires a faceted inspection silhouette.
                for (var i=0;i<6;i++) viewport.ZoomIn();
                classic=Capture(false,"microscope-packets-classic.png");
                remaster=Capture(true,"microscope-packets-remaster.png");
                Assert.True(Diff(253,56,281,84)>65);
                Assert.Equal(0,Diff(295,66,305,76));
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }
}
