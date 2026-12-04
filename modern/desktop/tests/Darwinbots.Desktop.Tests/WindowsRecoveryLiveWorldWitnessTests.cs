using System.Reflection;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.Services;
using Xunit;

namespace Darwinbots.Desktop.Tests;

// Exercise the Windows recovery state machine on real disposable game saves.
// The filesystem operations are real, but the Win32 error is injected: this is not NTFS coverage.
public sealed class WindowsRecoveryLiveWorldWitnessTests
{
    [Theory]
    [InlineData(false,false)]
    [InlineData(true,true)]
    public void RelocatedPreviousWorldReopensByNameOrDisclosedBackup(bool legacy,bool racer)
    {
        var work = Directory.CreateTempSubdirectory("db2-qa-winmodel-");
        try
        {
            var setup = new WorldSetupOptions {Backend="Cpu", Seed=331, PopulationCapacity=24};
            using var world = new NativeEngineClient(setup);
            world.ImportSpecies(new("QA previous colony","start stop",false,0xff915823,3,2000,0,false,0));
            world.Tick(4);
            var old = legacy?world.SaveLegacy():world.Save(); var oldCycle=world.Snapshot().NativeCycle;
            world.Tick(5);
            var newBytes = legacy?world.SaveLegacy():world.Save(); var newCycle=world.Snapshot().NativeCycle;
            world.Tick(6);
            var unrelated=legacy?world.SaveLegacy():world.Save(); var racerCycle=world.Snapshot().NativeCycle;
            var destination=Path.Combine(work.FullName,legacy?"player.sim":"player.db3s");
            var stage=Path.Combine(work.FullName,"new.tmp"); string? backup=null;
            File.WriteAllBytes(destination,old); File.WriteAllBytes(stage,newBytes);
            Action<string,string,string> relocate=(input,target,prior)=>{
                Assert.Equal(stage,input); Assert.Equal(destination,target);
                backup=prior; File.Move(target,prior);
                throw new IOException("Injected Win32 could-not-move replacement",unchecked((int)0x80070499));
            };
            Action<string,string> recover=(source,target)=>{
                if(racer) File.WriteAllBytes(target,unrelated);
                File.Move(source,target,overwrite:false);
            };
            var method=typeof(AvaloniaDesktopStorageService).Assembly.GetType(
                "Darwinbots.Desktop.Services.WindowsSelectedSaveReplacement",true)!
                .GetMethod("Replace",BindingFlags.Static|BindingFlags.NonPublic)!;
            var thrown=Assert.Throws<TargetInvocationException>(()=>method.Invoke(null,[stage,destination,legacy?SimulationSaveFormat.Legacy:SimulationSaveFormat.Modern,relocate,recover]));
            var error=Assert.IsType<IOException>(thrown.InnerException);
            Assert.NotNull(backup); Assert.Contains(backup,error.Message);
            Assert.Equal(Path.GetExtension(destination),Path.GetExtension(backup));
            using var reopened = new NativeEngineClient(setup);
            var route = racer?backup:destination;
            var saved=File.ReadAllBytes(route);
            Assert.True(old.AsSpan().SequenceEqual(saved));
            reopened.Load(saved); Assert.Equal(oldCycle,reopened.Snapshot().NativeCycle);
            if(racer){
                Assert.True(unrelated.AsSpan().SequenceEqual(File.ReadAllBytes(destination)));
                reopened.Load(File.ReadAllBytes(destination)); Assert.Equal(racerCycle,reopened.Snapshot().NativeCycle);
            }
            Assert.True(newBytes.AsSpan().SequenceEqual(File.ReadAllBytes(stage)));
            reopened.Load(File.ReadAllBytes(stage)); Assert.Equal(newCycle,reopened.Snapshot().NativeCycle);
        }
        finally { work.Delete(true); }
    }
}
