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

/// <summary>Real impact at a cell surface vs a quiet live packet; same camera and native material.</summary>
public sealed class MicroscopeContactTests
{
    [Fact]
    public async Task AContactInsideAMembraneReadsWithoutTurningAQuietPacketIntoAHit()
    {
        await DesktopTestApplication.Session.Dispatch(() =>
        {
            const int w=520,h=260;
            var cells=new (float X,float Y,float Radius,int Aim,uint Color,uint Species)[] {
                (187,128,27,145,0xff54cbbd,3), (257,137,25,95,0xffd588bd,2), (324,127,26,120,0xffefad6e,1),
                (225,85,15,246,0xffabd177,4), (298,166,14,95,0xffabd177,4)
            };
            var bots=cells.Select((p,i)=>new OrganismSnapshot((uint)i,1,[p.X,p.Y],[0,0],900,22,p.Species,p.Species==4)).ToArray();
            ShotSnapshot Packet(float x, float y, float tx, float ty, int kind, bool flash, uint pigment) =>
                new(new(2,1),[x,y],[tx,ty],[tx-x,ty-y],kind,1,1,100,20,flash,pigment);
            var snapshot = new EngineSnapshot(71,bots.Length,"CPU",bots)
            {
                WorldSize=[w,h], NativeCycle=71, NativeScenePalette = new(0xffdcecec,0xff162933),
                RenderInstances=cells.Select((p,i)=>new RenderInstanceSnapshot((uint)i,[p.X,p.Y],p.Radius,p.Color)
                    { Generation=1, Aim=p.Aim, Vegetable=p.Species==4,Skin=[] }).ToArray(),
                Shots=[
                    Packet(192,125,201,120,-7,true,0xffdb9b8d) with {Alive=false},
                    Packet(253,133,253,133,-5,true,0xffdfb36d) with {Stored=true},
                    Packet(288,119,292,115,-7,false,0xffdb9b8d),
                ],
            };
            // Compare successive frames without the living cells changing shape between ticks.
            var viewport = new WorldViewport { DisableCellPulse=true, ShowResourceGauges=false, ShowMovementVectors=false, ShowSelectedVision=false, ToroidalWorld=false };
            viewport.SetSnapshot(snapshot);
            var window=new Window { Content=viewport,Width=w,Height=h };
            window.Show();
            try
            {
                for (var i=0;i<5;i++) viewport.ZoomIn();
                (byte[] Rgba,int Stride) Capture(string name)
                {
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                    using var frame=Assert.IsAssignableFrom<Bitmap>(window.CaptureRenderedFrame());
                    if (Environment.GetEnvironmentVariable("DARWINBOTS_GUI_AUDIT_DIR") is {} output)
                    {
                        Directory.CreateDirectory(output);
                        using var f=File.Create(Path.Combine(output,name+".png"));
                        frame.Save(f,new PngBitmapEncoderOptions());
                    }
                    using var rgba=new WriteableBitmap(frame.PixelSize,frame.Dpi,PixelFormat.Rgba8888,AlphaFormat.Unpremul);
                    using var locked=rgba.Lock();
                    frame.CopyPixels(locked);
                    var bytes=new byte[locked.RowBytes*frame.PixelSize.Height];
                    Marshal.Copy(locked.Address,bytes,0,bytes.Length);
                    return (bytes,locked.RowBytes);
                }
                var active=Capture("contact-active");
                viewport.ShowShotImpacts=false;
                var quiet=Capture("contact-suppressed");
                Assert.Equal(active.Stride,quiet.Stride);
                int PixelX(float x) => (int)Math.Round((x-w/2.0)*viewport.Zoom+w/2.0);
                int PixelY(float y) => (int)Math.Round((y-h/2.0)*viewport.Zoom+h/2.0);
                int Changed(float x,float y,int radius)
                {
                    var changed=0;
                    for (int yy=PixelY(y)-radius; yy<=PixelY(y)+radius; yy++)
                    for (int xx=PixelX(x)-radius; xx<=PixelX(x)+radius; xx++)
                    {
                        int k=yy*active.Stride+xx*4;
                        if (!active.Rgba.AsSpan(k,3).SequenceEqual(quiet.Rgba.AsSpan(k,3))) changed++;
                    }
                    return changed;
                }
                Assert.True(Changed(192,125,16)>70,
                    "The cell-surface hit disappeared behind the opaque organism.");
                Assert.True(Changed(253,133,16)>70,
                    "A stationary impact needs a real but directionless contact.");
                // The saved virus next to them is visible but gets no false impact cue.
                Assert.Equal(0,Changed(292,115,8));
                int k=PixelY(125)*active.Stride+4*PixelX(192);
                Assert.Equal(new byte[] {0,255,255},active.Rgba.AsSpan(k,3).ToArray());
                // An absent or stored shot on the subsequent tick must never leave a synthetic contact.
                viewport.ShowShotImpacts=true;
                viewport.SetSnapshot(snapshot with { Tick=72, Shots=[snapshot.Shots[2]] });
                var reset=Capture("contact-next-tick");
                Assert.True(reset.Rgba.AsSpan().SequenceEqual(quiet.Rgba));
            }
            finally { window.Close(); }
        },CancellationToken.None);
    }
}
