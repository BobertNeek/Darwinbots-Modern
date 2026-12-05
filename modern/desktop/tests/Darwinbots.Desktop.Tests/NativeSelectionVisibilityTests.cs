using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Darwinbots.Desktop.Controls;
using Darwinbots.Desktop.Core;
using Xunit;

namespace Darwinbots.Desktop.Tests;

public sealed class NativeSelectionVisibilityTests
{
    [Fact]
    public async Task FocusIsVisibleAboveARealRobotMovedIntoContactAtNormalZoom()
    {
        using var engine = new NativeEngineClient(new WorldSetupOptions
        {
            Backend = "Cpu", Seed = 113, WorldWidth = 3400, WorldHeight = 1800,
            PopulationCapacity = 20, FixedBotRadii = true, BrownianMotion = 0,
        });
        engine.ImportDna("start stop", [1700,900]);
        engine.ImportDna("start stop", [1845,900]);
        engine.ImportDna("start stop", [1435,735]);
        engine.ImportDna("start stop", [1955,770]);
        engine.ImportDna("start stop", [1590,1060]);
        var actors = engine.Snapshot().Organisms.OrderBy(cell => cell.Slot).ToArray();
        Assert.Equal(5, actors.Length);
        uint[] pigments = [0xff55c7b4, 0xffe6a571, 0xffb088d6, 0xff9bc478, 0xffb088d6];
        for (int i=0; i<actors.Length; i++)
        {
            engine.SetOrganismColor(actors[i].Slot,actors[i].Generation,pigments[i]);
            engine.SetOrganismAim(actors[i].Slot,actors[i].Generation,0);
        }
        var separate = engine.Snapshot();
        var focal = actors[0];
        var moving = actors[1];
        var key = new OrganismKey(focal.Slot,focal.Generation);
        // Real world move, like the native drag command. Freeze exactly this snapshot
        // before the following physics tick separates the two contacting bodies.
        engine.Move(moving.Slot,moving.Generation,[1740,900]);
        var touching = engine.Snapshot();
        Assert.Equal(1740,Assert.Single(touching.Organisms,cell => cell.Slot == moving.Slot).Position[0]);
        await DesktopTestApplication.Session.Dispatch(() =>
        {
            const int width=680,height=360,x=340,y=180;
            var viewport = new WorldViewport
            {
                ShowResourceGauges=false, ShowSelectedVision=false, ShowMovementVectors=false, ToroidalWorld=false,
            };
            var window = new Window { Width=width, Height=height, Content=viewport };
            window.Show();
            try
            {
                (byte[] Bytes, int Row) Capture(string name)
                {
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                    using var frame = Assert.IsAssignableFrom<Bitmap>(window.CaptureRenderedFrame());
                    if (Environment.GetEnvironmentVariable("DARWINBOTS_GUI_AUDIT_DIR") is { } dir)
                    {
                        Directory.CreateDirectory(dir);
                        using var file=File.Create(Path.Combine(dir,name+".png"));
                        frame.Save(file,new PngBitmapEncoderOptions());
                    }
                    using var rgba = new WriteableBitmap(frame.PixelSize, frame.Dpi, PixelFormat.Rgba8888, AlphaFormat.Unpremul);
                    using var locked = rgba.Lock();
                    frame.CopyPixels(locked);
                    var bytes = new byte[locked.RowBytes * frame.PixelSize.Height];
                    Marshal.Copy(locked.Address, bytes, 0, bytes.Length);
                    return (bytes, locked.RowBytes);
                }
                viewport.SetSnapshot(separate);
                OrganismKey? selected=null;
                viewport.OrganismKeySelected += found => selected=found;
                var pointer = viewport.TranslatePoint(new Point(x,y), window)!.Value;
                window.MouseDown(pointer,MouseButton.Right,RawInputModifiers.None);
                window.MouseUp(pointer,MouseButton.Right,RawInputModifiers.None);
                Assert.Equal(key,selected);
                Capture("focus-separate");
                viewport.SetSnapshot(touching);
                var focus = Capture("focus-contact");
                viewport.SelectKey(null);
                var quiet = Capture("focus-none");
                Assert.Equal(1d, viewport.Zoom);
                Assert.Equal(focus.Row, quiet.Row);
                int Changed(int left, int top, int right, int bottom)
                {
                    var changed = 0;
                    for (var yy = top; yy < bottom; yy++)
                    for (var xx = left; xx < right; xx++)
                    {
                        var offset = yy * focus.Row + 4 * xx;
                        if (!focus.Bytes.AsSpan(offset, 3).SequenceEqual(quiet.Bytes.AsSpan(offset, 3))) changed++;
                    }
                    return changed;
                }
                Assert.True(Changed(351,176,357,185) >= 25,
                    "The cell in front still hides the selected cell's right-hand focus rim.");
                Assert.Equal(0, Changed(0,0,320,height));
                Assert.Equal(0, Changed(360,0,width,height));
            }
            finally { window.Close(); }
        },CancellationToken.None);
    }
}
