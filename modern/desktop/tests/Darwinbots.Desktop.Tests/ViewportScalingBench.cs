using System.Diagnostics;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Darwinbots.Desktop.Controls;
using Darwinbots.Desktop.Core;
using Xunit;

namespace Darwinbots.Desktop.Tests;

/// <summary>Opt-in synchronous software viewport benchmark, excluding simulation, snapshot import, encoding and UI layout.</summary>
public sealed class ViewportScalingBench
{
    private const int Width = 920, Height = 580, Samples = 24, Warmup = 4;
    private static readonly uint[] Pigments = [0xff54cbbd, 0xffefad6e, 0xffc991c0, 0xffabd177, 0xff7bb9f3, 0xffe8a0bc];
    private static readonly SkinPointSnapshot[] Skin = [new(.45f, 0),new(.55f, 314),new(.45f, 628),new(.55f, 942)];

    [Fact]
    public async Task CaptureCountsAndRenderingCostAcrossTwoEcologies()
    {
        if (Environment.GetEnvironmentVariable("DARWINBOTS_VIEWPORT_BENCH_DIR") is not { } output) return;
        Directory.CreateDirectory(output);
        float[]? focusVelocity = null;
        if (Environment.GetEnvironmentVariable("DARWINBOTS_SCALE_FOCUS_VELOCITY") is { } velocity)
        {
            focusVelocity = velocity.Split(',').Select(term => float.Parse(term,System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            Assert.Equal(2,focusVelocity.Length);
        }
        await DesktopTestApplication.Session.Dispatch(() =>
        {
            var viewport = new WorldViewport { ToroidalWorld=false, ShowSelectedVision=false, ShowMovementVectors=focusVelocity is not null };
            var window = new Window { Content=viewport, Width=Width, Height=Height };
            window.Show();
            try
            {
                window.UpdateLayout();
                List<object> report = [];
                foreach (var (count,dense) in
                    from count in new[] {300,1000,2000} from dense in new[] {false,true} select (count,dense))
                {
                    // Stable imported-like render payloads, not an evolving performance workload.
                    var snapshot = Culture(count,dense,focusVelocity);
                    viewport.SetSnapshot(snapshot);
                    viewport.SelectKey(new(0,1));
                    var layout = dense ? "dense" : "normal";
                    using var frame = new RenderTargetBitmap(new PixelSize(Width,Height),new Vector(96,96));
                    foreach (var skins in new[]{true,false})
                    {
                        viewport.RenderSkins = skins;
                        for (int i=0;i<Warmup;i++) frame.Render(viewport);
                        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
                        var elapsed = new double[Samples];
                        var managed = new long[Samples];
                        for (int i=0;i<Samples;i++)
                        {
                            var allocated = GC.GetAllocatedBytesForCurrentThread();
                            var start = Stopwatch.GetTimestamp();
                            frame.Render(viewport);
                            elapsed[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                            managed[i] = GC.GetAllocatedBytesForCurrentThread() - allocated;
                        }
                        var sorted = elapsed.Order().ToArray();
                        report.Add(new {count,layout,skins,elapsed,managed,p50=sorted[Samples/2],p90=sorted[(int)(Samples*.9)],
                            medianManagedBytes=managed.Order().ElementAt(Samples/2)});
                        if (skins)
                        {
                            using var file = File.Create(Path.Combine(output,$"viewport-{count}-{layout}.png"));
                            frame.Save(file,new PngBitmapEncoderOptions());
                        }
                    }
                }
                File.WriteAllText(Path.Combine(output,"viewport-scaling.json"),JsonSerializer.Serialize(new
                {
                    width=Width,height=Height,samples=Samples,warmup=Warmup,
                    focusVelocity,
                    stage="Avalonia RenderTargetBitmap synchronous software Skia; not native GPU frame time or engine tick",
                    report,
                },new JsonSerializerOptions {WriteIndented=true}));
                Assert.Equal(12,report.Count);
            }
            finally { window.Close(); }
        },CancellationToken.None);
    }

    private static EngineSnapshot Culture(int count, bool dense,float[]? focusVelocity)
    {
        var random = new Random(842);
        var bots = new OrganismSnapshot[count];
        var instances = new RenderInstanceSnapshot[count];
        for (var index=0;index<count;index++)
        {
            var family = index % Pigments.Length;
            var vegetable = family == 3;
            var species = family switch {4=>8u,5=>9u,_=>(uint)(family+3)};
            float x,y;
            if (dense)
            {
                var cluster = index % 7;
                var angle = random.NextDouble()*Math.Tau;
                var distance = Math.Sqrt(random.NextDouble()) * (cluster==0 ? 102 : 78);
                x=(float)(Width/2.0 + Math.Cos(cluster*Math.Tau/7)*228*(cluster==0?0:1)+Math.Cos(angle)*distance);
                y=(float)(Height/2.0 + Math.Sin(cluster*Math.Tau/7)*164+Math.Sin(angle)*distance);
            }
            else
            {
                x=random.Next(13,Width-13); y=random.Next(13,Height-13);
            }
            if (index==0) {x=Width/2; y=Height/2;}
            float[] position = [x,y];
            var radius = random.Next(3,14);
            bots[index] = new((uint)index,1,position,index==0&&focusVelocity is not null?focusVelocity:[0,0],600 + index % 460,554,Species:species,Vegetable:vegetable)
                { Radius=radius,UniqueId=(ulong)index+1 };
            instances[index] = new((uint)index,position,radius,Pigments[family])
                { Generation=1,Aim=random.Next(0,1256),LineageId=species,Vegetable=vegetable,Skin=Skin };
        }
        return new(420,count,"CPU",bots)
        {
            WorldSize=[Width,Height],NativeCycle=420,NativeScenePalette=new(0xffcee6e2,0xff162933),RenderInstances=instances,
        };
    }
}
