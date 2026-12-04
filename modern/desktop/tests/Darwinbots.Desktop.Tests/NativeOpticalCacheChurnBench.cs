using System.Collections;
using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Darwinbots.Desktop.Controls;
using Darwinbots.Desktop.Core;
using Xunit;

namespace Darwinbots.Desktop.Tests;

public sealed class NativeOpticalCacheChurnBench
{
    private const int Width = 960, Height = 600;
    private static readonly uint[] Original = [0xff63cabc,0xffefa56c,0xffbf86cf,0xffa5d16f,0xff70bacd,0xfff29eaa];
    private static readonly uint[] Refresh = [0xffef8350,0xff83bbff,0xffd6a5e8,0xffd4de66,0xff82db9d,0xffe0b69b];

    [Fact]
    public async Task NativeRecolourAndMovingCameraCannotLeaveWarmSurfacesStale()
    {
        if (Environment.GetEnvironmentVariable("DARWINBOTS_OPTICAL_CHURN_DIR") is not { } output) return;
        Directory.CreateDirectory(output);
        using var engine = new NativeEngineClient(new WorldSetupOptions
        {
            Backend = "Cpu", Seed = 812, WorldWidth = 4_800, WorldHeight = 3_000,
            PopulationCapacity = 384, BrownianMotion = 0, FixedBotRadii = true,
        });
        for (var i = 0; i < Original.Length; i++)
        {
            var placement = new SpeciesPlacement { Left=.37f,Right=.63f,Top=.34f,Bottom=.66f };
            engine.ImportSpecies(new SpeciesImport($"Optical colony {i}", "start stop", i==3, Original[i], 54, 2300, 0, false, 0)
                { Placement=placement });
        }
        engine.Tick(4);
        EngineSnapshot seed = engine.Snapshot();
        Assert.Equal(324, seed.Population);
        var frames = new EngineSnapshot[16];
        for (var i = 0; i < frames.Length; i++)
        {
            engine.Tick();
            frames[i] = engine.Snapshot();
        }
        var focus = seed.Organisms.MinBy(bot => Math.Abs(bot.Position[0] - Width/.4) + Math.Abs(bot.Position[1] - Height/.4))!;
        var key = new OrganismKey(focus.Slot,focus.Generation);

        for (var i=0; i<seed.Organisms.Count; i++)
        {
            var actor = seed.Organisms[i];
            // Distinct native ARGB, through the actual gameplay command rather than renderer fabrication.
            uint unusual = (uint)(0xff000000L | (uint)((i*83417 + 5549056) & 0x00ffffff));
            engine.SetOrganismColor(actor.Slot,actor.Generation,unusual);
        }
        var unique = engine.Snapshot();
        Assert.Equal(seed.Population,unique.RenderInstances.Select(body => body.Color).Distinct().Count());
        for (var i=0; i<seed.Organisms.Count; i++)
        {
            var actor = seed.Organisms[i];
            engine.SetOrganismColor(actor.Slot,actor.Generation,Refresh[actor.Species % (uint)Refresh.Length]);
        }
        var recoloured = engine.Snapshot();
        Assert.InRange(recoloured.RenderInstances.Select(body => body.Color).Distinct().Count(),3,Refresh.Length);

        await DesktopTestApplication.Session.Dispatch(() =>
        {
            List<object> rows = [];
            WorldViewport MakeViewport() => new() { FixedRatio=true,ToroidalWorld=false,ShowSelectedVision=false,
                ShowMovementVectors=false,ShowResourceGauges=false };
            using var image = new RenderTargetBitmap(new PixelSize(Width,Height),new Vector(96,96));
            var first = MakeViewport();
            var host = new Window { Content=first,Width=Width,Height=Height };
            host.Show();
            try
            {
                host.UpdateLayout();
                Capture(first,"warm",_=>Camera(first,seed,0));
                Capture(first,"moving-zoom",n=>Camera(first,frames[n%frames.Length],n%5));
                Capture(first,"unique-native-colours",_=>Camera(first,unique,0));
                Capture(first,"recoloured-existing",_=>Camera(first,recoloured,0));
                var fresh = MakeViewport();
                host.Content = fresh;
                host.UpdateLayout();
                Capture(fresh,"recoloured-new-viewport",_=>Camera(fresh,recoloured,0));
            }
            finally {host.Close();}
            File.WriteAllText(Path.Combine(output,"churn.json"),JsonSerializer.Serialize(new
            {
                seed=812, bodies=seed.Population, nativeCycle=seed.NativeCycle, lastCycle=recoloured.NativeCycle,
                uniqueColors=unique.RenderInstances.Select(body=>body.Color).Distinct().Count(),
                refreshedColors=recoloured.RenderInstances.Select(body=>body.Color).Distinct().Count(),
                stage="native snapshots, synchronous Skia software RenderTargetBitmap only; excludes engine and camera/snapshot work",
                rows,
            },new JsonSerializerOptions {WriteIndented=true}));

            void Camera(WorldViewport view,EngineSnapshot snapshot,int steps)
            {
                view.FitWorld();
                view.SetSnapshot(snapshot);
                view.SelectKey(key);
                for (int i=0;i<steps;i++) view.ZoomIn();
                if (steps != 0) view.FollowKey(key);
            }

            void Capture(WorldViewport view,string name,Action<int> move)
            {
                const int rounds=24,warmup=4;
                var time = new double[rounds];
                var cacheCounts = new int[rounds];
                var cacheBytes = new int[rounds];
                var covered = new int[rounds];
                var keyCounts = new int[rounds];
                var stateField = typeof(WorldViewport).GetField("_precomposedSurfaces",BindingFlags.Instance|BindingFlags.NonPublic)!;
                var cache = stateField.GetValue(view)!;
                var surfaceTable = (IDictionary)cache.GetType().GetField("_surfaces",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(cache)!;
                var byteCounter = cache.GetType().GetField("_bytes",BindingFlags.Instance|BindingFlags.NonPublic)!;
                for (int r=-warmup;r<rounds;r++)
                {
                    move(Math.Max(0,r));
                    var t = Stopwatch.GetTimestamp();
                    image.Render(view);
                    if (r<0) continue;
                    time[r] = Stopwatch.GetElapsedTime(t).TotalMilliseconds;
                    // Private counters plus demand reconstruction outside the timed frame.
                    cacheCounts[r] = surfaceTable.Count;
                    cacheBytes[r] = (int)byteCounter.GetValue(cache)!;
                    var current = name switch
                    {
                        "moving-zoom"=>frames[r%frames.Length],
                        "warm"=>seed,
                        "unique-native-colours"=>unique,
                        _=>recoloured,
                    };
                    var demand = Demand(view,current,key);
                    keyCounts[r] = demand.Count;
                    covered[r] = demand.Count(variant=>surfaceTable.Contains(variant));
                }
                using var stream = File.Create(Path.Combine(output,name+".png"));
                image.Save(stream,new PngBitmapEncoderOptions());
                var sorted=time.Order().ToArray();
                Assert.All(cacheCounts,c=>Assert.InRange(c,0,128));
                Assert.All(cacheBytes,b=>Assert.InRange(b,0,2*1024*1024));
                rows.Add(new {name,p50=sorted[rounds/2],p90=sorted[(int)(rounds*.9)],time,cacheCounts,cacheBytes,
                    covered,keyCounts,meanDemandCoverage=(double)covered.Sum()/keyCounts.Sum()});
            }
        },CancellationToken.None);
    }

    private static List<(int Form,uint Tint,int Pixels)> Demand(WorldViewport view,EngineSnapshot snap,OrganismKey focus)
    {
        var geometry = typeof(WorldViewport).Assembly.GetType("Darwinbots.Desktop.Controls.MicroscopePlate")!
            .GetMethod("Form",BindingFlags.Static|BindingFlags.NonPublic)!;
        var organisms = snap.Organisms.ToDictionary(actor=>new OrganismKey(actor.Slot,actor.Generation));
        List<(int,uint,int)> keys = [];
        var scale = Math.Min(view.Bounds.Width/snap.WorldSize[0],view.Bounds.Height/snap.WorldSize[1])*view.Zoom;
        foreach (var body in snap.RenderInstances)
        {
            var key = new OrganismKey(body.Slot,body.Generation);
            if (key==focus || !organisms.TryGetValue(key,out var actor) || actor.IsHidden || actor.IsCorpse || body.Color>>24!=255) continue;
            var radius = body.Radius*scale;
            if (radius is <6 or >28) continue;
            var x = body.Position[0]*scale+view.Pan.X;
            var y = body.Position[1]*scale+view.Pan.Y;
            if (x+radius+7<0 || y+radius+7<0 || x-radius-7>view.Bounds.Width || y-radius-7>view.Bounds.Height) continue;
            var diameter = radius*2*view.RenderScale;
            if(diameter>56) continue;
            var resolution = diameter<=18?40:diameter<=27?58:diameter<=36?78:120;
            var form = (int)geometry.Invoke(null,[body.Vegetable||actor.Vegetable,body.LineageId,actor.Species])!;
            keys.Add((form,body.Color,resolution));
        }
        return keys;
    }
}
