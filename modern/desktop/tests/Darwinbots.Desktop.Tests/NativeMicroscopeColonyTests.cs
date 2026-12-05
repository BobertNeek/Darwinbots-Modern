using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Darwinbots.Desktop.Controls;
using Darwinbots.Desktop.Core;
using Xunit;

namespace Darwinbots.Desktop.Tests;

/// <summary>Capture an unmodified *running native game's* world rather than the arranged art sheet.</summary>
public sealed class NativeMicroscopeColonyTests
{
    [Fact]
    public async Task RenderARealGrowingCultureAcrossThePlayableLens()
    {
        const ulong seed = 113;
        var cultures = new[]
        {
            ("Animal_Minimalis.txt", 8, false, 0xff54cbbeu),
            ("Historical/Animal_Minimalis_Connubialis.txt", 6, false, 0xffe4a96bu),
            ("Historical/Alga_Minimalis.txt", 22, true, 0xff96bc61u),
            ("Historical/Fruit_Fliesv0.21.txt", 5, false, 0xffbc88c7u),
        };
        using var world = new NativeEngineClient(new WorldSetupOptions
        {
            Backend="Cpu", WorldWidth=4800,WorldHeight=3000,PopulationCapacity=300,Seed=seed,
        });
        foreach (var (file,count,veg,color) in cultures)
        {
            string dna=File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"Bots",file));
            world.ImportSpecies(new(Path.GetFileNameWithoutExtension(file),dna,veg,color,count,2500,0,false,0));
        }
        var start=world.Snapshot();
        world.Tick(32);
        var snap=world.Snapshot();
        Assert.Equal(start.Tick+32,snap.Tick);
        Assert.InRange(snap.Organisms.Count,4,300);
        Assert.True(snap.RenderInstances.Select(i=>i.Color).Distinct().Count()>=3);
        Assert.Contains(snap.Organisms,o=>start.Organisms.Any(i=>i.Slot==o.Slot && i.Generation==o.Generation &&
            (Math.Abs(i.Position[0]-o.Position[0])+Math.Abs(i.Position[1]-o.Position[1])>1)));
        // Follow an established animal, not one of the many radius-one newborns. This is
        // an inspection capture; the unchanged wide view still includes every newborn.
        var focal=snap.Organisms.Where(o=>!o.Vegetable && !o.IsCorpse && o.Radius>=30).MinBy(o=>Math.Pow(o.Position[0]/snap.WorldSize[0]-.5,2)+Math.Pow(o.Position[1]/snap.WorldSize[1]-.5,2))!;
        Assert.NotNull(focal);
        string? dir=Environment.GetEnvironmentVariable("DARWINBOTS_GUI_AUDIT_DIR");
        await DesktopTestApplication.Session.Dispatch(()=>
        {
            var v=new WorldViewport{ShowResourceGauges=false,ShowMovementVectors=false,ShowSelectedVision=false,FixedRatio=true};
            var w=new Window{Width=960,Height=600,Content=v};
            try
            {
                w.Show(); w.UpdateLayout(); v.SetSnapshot(snap);
                foreach (var lens in new[]{("wide",0),("mid",4),("near",10)})
                {
                    v.FitWorld();
                    for (int n=0;n<lens.Item2;n++) v.ZoomIn();
                    if(lens.Item2>0) v.FollowKey(new(focal.Slot,focal.Generation));
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                    using var image=Assert.IsAssignableFrom<Bitmap>(w.CaptureRenderedFrame());
                    if (dir is not null) {Directory.CreateDirectory(dir);image.Save(Path.Combine(dir,"native-colony-"+lens.Item1+".png"),new PngBitmapEncoderOptions());}
                }
                if(dir is not null)
                    File.WriteAllText(Path.Combine(dir,"native-colony.json"),JsonSerializer.Serialize(new
                    {
                        seed,originalTick=start.Tick,snap.Tick,snap.NativeCycle,originalPopulation=start.Population,snap.Population,
                        fixtures=cultures.Select(c=>new{file=c.Item1,n=c.Item2}),
                        bodies=snap.RenderInstances.Count,colours=snap.RenderInstances.Select(i=>i.Color).Distinct(),
                        nativeRadii=snap.RenderInstances.Select(i=>i.Radius).Order().ToArray(),
                        target=new{focal.Slot,focal.Generation,focal.Species,focal.Position,focal.Radius},snap.WorldSize,view="native snapshot; no hand position, pigment or mesh overrides"
                    },new JsonSerializerOptions{WriteIndented=true}));
            }
            finally {w.Close();}
        },CancellationToken.None);
    }
}
