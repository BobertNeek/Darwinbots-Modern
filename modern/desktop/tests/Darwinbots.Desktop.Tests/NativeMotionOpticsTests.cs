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
                if(output is not null) File.WriteAllText(Path.Combine(output,"native-motion.json"),JsonSerializer.Serialize(new
                {
                    seed=723,view.Zoom,nativeChanged,correct,total=scored.Length,distances,motionFrames,
                    method="rendered hue mask unrotated only for analysis; same native pigment and raw camera for actual captures",
                },new JsonSerializerOptions{WriteIndented=true}));
            }
            finally {window.Close();}
        },CancellationToken.None);
    }
}
