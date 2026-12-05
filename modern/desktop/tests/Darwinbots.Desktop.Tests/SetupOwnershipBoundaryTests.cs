using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.Services;
using Darwinbots.Desktop.Views;
using Xunit;

namespace Darwinbots.Desktop.Tests;

public sealed class SetupOwnershipBoundaryTests
{
    private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic;
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LateNativeOpenCannotLaunchFromAClosedOrReplacedSetup(bool create)
    {
        var profile = Directory.CreateTempSubdirectory("darwinbots-closed-open-");
        try
        {
            var storage = new AvaloniaDesktopStorageService(profile.FullName);
            var file = Path.Combine(profile.FullName, "still valid.db3s");
            byte[] old;
            using (var source = new NativeEngineClient(new WorldSetupOptions { Backend="Cpu", Seed=17, PopulationCapacity=12 }))
            {
                source.ImportSpecies(new("Late colony", "start stop", false, 0xff789abc, 1, 1000, 0, false, 0));
                source.Tick(7); old=source.Save();
            }
            await File.WriteAllBytesAsync(file, old);
            await DesktopTestApplication.Session.Dispatch(async () =>
            {
                var windows = new List<Window>();
                var selected = new List<WorldSetupOptions>();
                var setup = Assert.IsType<SetupWindow>(typeof(App).GetMethod("CreateStartupWindow", BindingFlags.Static|BindingFlags.NonPublic)!
                    .Invoke(null,[Array.Empty<string>(),storage,(Action<Window>)windows.Add]));
                setup.WorldCreated += selected.Add;
                var answer=new TaskCompletionSource<IReadOnlyList<IStorageFile>>(TaskCreationOptions.RunContinuationsAsynchronously);
                var provider=StorageProxy.Create<IStorageProvider>((method,_)=> method.Name==nameof(IStorageProvider.OpenFilePickerAsync)
                    ? answer.Task : throw new NotSupportedException(method.Name));
                typeof(TopLevel).GetField("_storageProvider",Fields)!.SetValue(setup,provider);
                try
                {
                    setup.Show();
                    var prior=Assert.IsAssignableFrom<SynchronizationContext>(SynchronizationContext.Current);
                    var pending=new MenuOpenCompletion(prior);
                    try {
                        SynchronizationContext.SetSynchronizationContext(pending);
                        setup.FindControl<MenuItem>("OpenSaveMenuItem")!.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                    }
                    finally { SynchronizationContext.SetSynchronizationContext(prior); }
                    if (create)
                    {
                        // Exercise the ordinary Create button -> App changes MainWindow and closes Setup.
                        setup.FindControl<Button>("CreateWorldButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        Assert.IsType<MainWindow>(Assert.Single(windows)); Assert.Null(Assert.Single(selected).LoadSavePath);
                    }
                    else { setup.Close(); Assert.Empty(windows); Assert.Empty(selected); }
                    Assert.False(setup.IsVisible);
                    var wanted=windows.SingleOrDefault();
                    answer.SetResult([StorageProxy.Create<IStorageFile>((method,_)=>method.Name switch
                    {
                        "get_Path"=>new Uri(file), "get_Name"=>Path.GetFileName(file), _=>throw new NotSupportedException(method.Name)
                    })]);
                    await pending.Completed.Task.WaitAsync(TimeSpan.FromSeconds(8));
                    Assert.True(windows.Count==(create?1:0) && selected.Count==(create?1:0),
                        $"Late chooser replaced the closed Setup's owner: create={create}, {windows.Count} published windows, {selected.Count} choices.");
                    if(create) { Assert.Same(wanted,windows.Single()); Assert.True(wanted!.IsVisible); }
                    Assert.Equal(old, await File.ReadAllBytesAsync(file));
                }
                finally
                {
                    answer.TrySetResult([]);
                    foreach(var main in windows.OfType<MainWindow>())
                    {
                        // Fixtures never allow the ordinary close handler to publish any real last-exit state.
                        var f=typeof(MainWindow).GetField("_session",Fields)!;
                        var session=(SimulationSession?)f.GetValue(main); f.SetValue(main,null);
                        if(main.IsVisible) main.Close(); if(session is not null) await session.DisposeAsync();
                    }
                    if(setup.IsVisible)setup.Close();
                }
            },CancellationToken.None);
        }
        finally { profile.Delete(recursive:true); }
    }
    private sealed class MenuOpenCompletion(SynchronizationContext inner) : SynchronizationContext
    {
        public TaskCompletionSource Completed {get;}=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override void Post(SendOrPostCallback callback,object? state)=>inner.Post(callback,state);
        public override void OperationCompleted()=>Completed.TrySetResult();
    }
}
