using System.Runtime.InteropServices;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Darwinbots.Desktop.Controls;
using Darwinbots.Desktop.Core;
using Xunit;

namespace Darwinbots.Desktop.Tests;

/// <summary>Equal tint, actual species/lineages, actual native DNA motion, ordinary 1x camera.</summary>
public sealed class NativeMotionOpticsTests
{
    private const int Width=960, Height=600;
    private const uint Pigment=0xff61cfbf;

    [Fact]
    public async Task FamiliesHaveDistinctOrdinaryZoomContoursAcrossNativeMotion()
    {
        using var engine = new NativeEngineClient(new WorldSetupOptions
        {
            Backend="Cpu", Seed=723, WorldWidth=4800, WorldHeight=3000,
            FixedBotRadii=true, BrownianMotion=0, PopulationCapacity=32,
            ToroidalWorld=false,WrapX=false,WrapY=false,
        });
        for (int i=0;i<8;i++)
        {
            var x=.19f+(i%4)*.20f;
            var y=.29f+(i/4)*.41f;
            var motion=i==3 ? "start stop" : $"start {34+i*2} .up store {28+i*4} .aimdx store stop";
            engine.ImportSpecies(new SpeciesImport($"Moving culture {i}",motion,i==3,Pigment,1,2500,0,false,0)
            {
                Placement=new SpeciesPlacement {Left=x,Right=x,Top=y,Bottom=y},
            });
        }
        var initial=engine.Snapshot();
        Assert.Equal(8,initial.Population);
        var samples = new EngineSnapshot[10];
        for (int i=0;i<samples.Length;i++)
        {
            engine.Tick(2);
            samples[i]=engine.Snapshot();
        }
        Assert.All(samples,snap=>Assert.All(snap.RenderInstances,body=>Assert.Equal(Pigment,body.Color)));
        var nativeChanged=samples.Last().RenderInstances.Count(body=>initial.RenderInstances.Any(start=>start.Slot==body.Slot
            && start.Generation==body.Generation && start.Aim!=body.Aim &&
            (Math.Abs(start.Position[0]-body.Position[0])+Math.Abs(start.Position[1]-body.Position[1])>15)));
        Assert.InRange(nativeChanged,5,8);
        string? output=Environment.GetEnvironmentVariable("DARWINBOTS_NATIVE_MOTION_DIR");
        await DesktopTestApplication.Session.Dispatch(()=>
        {
            var view=new WorldViewport {FixedRatio=true,ToroidalWorld=false,ShowResourceGauges=false,
                ShowMovementVectors=false,ShowSelectedVision=false};
            using var bitmap=new RenderTargetBitmap(new PixelSize(Width,Height),new Vector(96,96));
            var window=new Window {Width=Width,Height=Height,Content=view};
            window.Show();
            try
            {
                window.UpdateLayout();
                var forms = typeof(WorldViewport).Assembly.GetType("Darwinbots.Desktop.Controls.MicroscopePlate")!
                    .GetMethod("Form",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic)!;
                int Form(RenderInstanceSnapshot body,OrganismSnapshot actor) =>
                    (int)forms.Invoke(null,[body.Vegetable||actor.Vegetable,body.LineageId,actor.Species])!;
                var signature = new Dictionary<int,List<bool[]>>();
                var motionFrames=new List<object>();
                for (int n=0;n<samples.Length;n++)
                {
                    var snap=samples[n];
                    view.SetSnapshot(snap);
                    bitmap.Render(view);
                    if(output is not null)
                    {
                        Directory.CreateDirectory(output);
                        using var stream=File.Create(Path.Combine(output,$"motion-{n:D2}.png"));
                        bitmap.Save(stream,new PngBitmapEncoderOptions());
                    }
                    using var rgba=new WriteableBitmap(bitmap.PixelSize,bitmap.Dpi,PixelFormat.Rgba8888,AlphaFormat.Unpremul);
                    using var pixels=rgba.Lock();
                    bitmap.CopyPixels(pixels);
                    var renderedBodies=new List<object>();
                    foreach (var body in snap.RenderInstances)
                    {
                        var actor=snap.Organisms.Single(row=>row.Slot==body.Slot&&row.Generation==body.Generation);
                        var form=Form(body,actor);
                        var cx=body.Position[0]*Width/snap.WorldSize[0];
                        var cy=body.Position[1]*Height/snap.WorldSize[1];
                        var theta=-body.Aim/200.0;
                        var (sin,cos)=Math.SinCos(theta);
                        if(cx<20||cx>=Width-20||cy<20||cy>=Height-20) continue;
                        var mask=new bool[33*33];
                        for (int y=-16;y<=16;y++)
                        for (int x=-16;x<=16;x++)
                        {
                            int px=(int)Math.Round(cx+x*cos-y*sin);
                            int py=(int)Math.Round(cy+x*sin+y*cos);
                            if(px<0||px>=Width||py<0||py>=Height)continue;
                            var k=py*pixels.RowBytes+4*px;
                            int r=Marshal.ReadByte(pixels.Address,k),g=Marshal.ReadByte(pixels.Address,k+1),b=Marshal.ReadByte(pixels.Address,k+2);
                            mask[(y+16)*33+x+16]=g+b>164&&g+b-2*r>74;
                        }
                        if(!signature.TryGetValue(form,out var masks)) signature.Add(form,masks=[]);
                        masks.Add(mask);
                        renderedBodies.Add(new {body.Slot,body.Aim,body.LineageId,form,cx,cy,body.Radius,actor.Velocity});
                    }
                    motionFrames.Add(new {snap.NativeCycle, bodies=renderedBodies});
                }
                Assert.Equal(6,signature.Count);
                Assert.All(signature.Values,masks=>Assert.True(masks.Count>=5));
                bool[] Majority(List<bool[]> masks) => Enumerable.Range(0,masks[0].Length)
                    .Select(i=>masks.Count(mask=>mask[i])*2>=masks.Count).ToArray();
                double Difference(bool[] a,bool[] b) => (double)a.Zip(b,(x,y)=>x!=y).Count(value=>value)
                    /a.Zip(b,(x,y)=>x||y).Count(value=>value);
                var prototypes=signature.ToDictionary(entry=>entry.Key,entry=>Majority(entry.Value));
                var scored=signature.SelectMany(q=>q.Value.Select(mask=>(Truth:q.Key,
                    Guessed:prototypes.MinBy(p=>Difference(p.Value,mask)).Key))).ToArray();
                var distances=prototypes.SelectMany(a=>prototypes.Where(b=>b.Key>a.Key)
                    .Select(b=>new {first=a.Key,second=b.Key,distance=Difference(a.Value,b.Value)})).OrderBy(e=>e.distance).ToArray();
                var correct=scored.Count(p=>p.Truth==p.Guessed);
                Assert.True(correct>=scored.Length*0.90,$"Only {correct}/{scored.Length} real moving silhouettes match their tint-independent family.");
                Assert.Equal(1d,view.Zoom);
                CaptureMeasuredVelocityCue(view, bitmap, samples[2], output);
                if(output is not null) File.WriteAllText(Path.Combine(output,"native-motion.json"),JsonSerializer.Serialize(new
                {
                    seed=723,view.Zoom,nativeChanged,correct,total=scored.Length,distances,motionFrames,
                    method="rendered hue mask unrotated only for analysis; same native pigment and raw camera for actual captures",
                },new JsonSerializerOptions{WriteIndented=true}));
            }
            finally {window.Close();}
        },CancellationToken.None);
    }
    private static void CaptureMeasuredVelocityCue(WorldViewport view, RenderTargetBitmap image,
        EngineSnapshot snapshot, string? output)
    {
        // At a real turn, continued motion and cell heading diverge. The marker
        // must follow measured velocity rather than falsely copy cell facing.
        var candidates = snapshot.RenderInstances.Select(body =>
        {
            var actual=snapshot.Organisms.Single(bot=>bot.Slot==body.Slot&&bot.Generation==body.Generation);
            var v=new Vector(actual.Velocity[0]*Width/snapshot.WorldSize[0],actual.Velocity[1]*Height/snapshot.WorldSize[1]);
            var theta=Math.Atan2(v.Y,v.X)+body.Aim/200.0;
            return (body,actual,v,yawGap:Math.Abs(Math.Atan2(Math.Sin(theta),Math.Cos(theta))));
        });
        var focus=candidates.Where(actor=>actor.v.Length>=2).MaxBy(actor=>actor.yawGap);
        Assert.True(focus.yawGap>.3);
        view.SetSnapshot(snapshot);
        view.SelectKey(new OrganismKey(focus.body.Slot,focus.body.Generation));
        var radius=focus.body.Radius*Width/snapshot.WorldSize[0];
        var center=new Point(focus.body.Position[0]*Width/snapshot.WorldSize[0],focus.body.Position[1]*Height/snapshot.WorldSize[1]);
        var distance=Math.Min(12*focus.v.Length,Math.Max(16,radius+8)+10);
        var tip=center+focus.v*(distance/focus.v.Length);

        byte[] Capture(bool show,string name)
        {
            view.ShowMovementVectors=show;
            image.Render(view);
            if(output is not null)
            {
                using var file=File.Create(Path.Combine(output,name+".png"));
                image.Save(file,new PngBitmapEncoderOptions());
            }
            using var rgba=new WriteableBitmap(image.PixelSize,image.Dpi,PixelFormat.Rgba8888,AlphaFormat.Unpremul);
            using var pixels=rgba.Lock();
            image.CopyPixels(pixels);
            var bytes=new byte[pixels.RowBytes*image.PixelSize.Height];
            Assert.Equal(Width*4,pixels.RowBytes);
            Marshal.Copy(pixels.Address,bytes,0,bytes.Length);
            return bytes;
        }

        var moving=Capture(true,"native-velocity-on");
        var quiet=Capture(false,"native-velocity-off");
        var idle=Assert.Single(snapshot.Organisms,bot=>bot.Vegetable);
        Assert.Equal(0f,idle.Velocity[0]); Assert.Equal(0f,idle.Velocity[1]);
        view.SelectKey(new OrganismKey(idle.Slot,idle.Generation));
        var idleOn=Capture(true,"native-idle-on");
        var idleOff=Capture(false,"native-idle-off");
        Assert.True(idleOn.AsSpan().SequenceEqual(idleOff));

        int illuminated=0;
        for(int y=(int)tip.Y-7;y<=(int)tip.Y+7;y++)
        for(int x=(int)tip.X-7;x<=(int)tip.X+7;x++)
        {
            int index=(y*Width+x)*4;
            if(moving[index] >= 126 && moving[index+1] >= 155
                && !moving.AsSpan(index,3).SequenceEqual(quiet.AsSpan(index,3))) illuminated++;
        }
        if(output is not null) File.WriteAllText(Path.Combine(output,"native-velocity.json"),JsonSerializer.Serialize(new
        {
            snapshot.NativeCycle,focus.body.Slot,center,tip,vx=focus.v.X,vy=focus.v.Y,focus.yawGap,illuminated,
        },new JsonSerializerOptions{WriteIndented=true}));
        Assert.True(illuminated>=5,"The real moving cell has no legible velocity tip where the measured drift predicts one.");
    }

}
