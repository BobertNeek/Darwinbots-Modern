using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.VisualTree;
using Darwinbots.Desktop.Controls;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.Views;
using Xunit;

namespace Darwinbots.Desktop.Tests;

public sealed class RetinalInspectorTests
{
    [Theory]
    [InlineData(1.0)]
    [InlineData(1.5)]
    public async Task RightClickTracksNativeReadoutWithoutTouchingTheClock(double scale)
    {
        var setup = new WorldSetupOptions
        {
            Backend = "Cpu", Seed = 81, WorldWidth = 4800, WorldHeight = 3000,
            PopulationCapacity = 12, FixedBotRadii = true, BrownianMotion = 0,
        };
        using var engine = new NativeEngineClient(setup);
        engine.ImportDna("start 80 .eye2dir store 100 .eye2width store *.eye5 181 store stop cond 0 1 > start 97 181 store stop",
            [1300, 1700]);
        engine.ImportDna("start 42 182 store stop", [1900, 1700]);
        var beforeTick = engine.Snapshot();
        Assert.NotNull(beforeTick.NativeCycle);
        Assert.Equal(2, beforeTick.Organisms.Count);
        var firstKey = KeyOf(beforeTick.Organisms[0]);
        var secondKey = KeyOf(beforeTick.Organisms[1]);
        engine.SetOrganismAim(firstKey.Slot, firstKey.Generation, 0);
        engine.Tick(2);
        var actual = engine.Snapshot();
        var first = Assert.Single(actual.Organisms, bot => KeyOf(bot) == firstKey);
        var second = Assert.Single(actual.Organisms, bot => KeyOf(bot) == secondKey);
        Assert.True(first.HasNativeRetinalSample);
        Assert.True(second.HasNativeRetinalSample);
        Assert.Equal(9, first.Vision.Eyes.Length);
        Assert.Equal(80, first.Vision.Eyes[1].Direction);
        Assert.Equal(100, first.Vision.Eyes[1].Width);
        Assert.InRange(first.Vision.Eyes[1].CenterRadians, .9235f, .9237f);
        Assert.InRange(first.Vision.Eyes[1].HalfWidthRadians, .3372f, .3374f);
        Assert.True(first.Vision.Eyes[4].Value > 0);
        Assert.Equal(actual.Tick, first.ActivationHistory[^1].Tick);
        Assert.Equal((bool[])[false, true, false], first.ActivationHistory[^1].Activations);
        Assert.Equal((bool[])[false, true], second.ActivationHistory[^1].Activations);
        var frozen = engine.Save();
        await using var session = new SimulationSession(engine);

        await DesktopTestApplication.Session.Dispatch(async () =>
        {
            var main = new MainWindow([], setup, NativeEngineClientFactory.Instance, new AuditStorageService())
                { Width = 720, Height = 520, WindowState = WindowState.Normal };
            try
            {
                DesktopTestApplication.UseSession(main, session);
                main.SetRenderScaling(scale);
                main.Show();
                main.UpdateLayout();
                var world = Assert.IsType<WorldViewport>(main.FindControl<WorldViewport>("Viewport"));
                var before = (world.Zoom, world.Pan, world.IsFollowing);
                var menu = Assert.IsType<ContextMenu>(world.ContextMenu);

                ClickWorld(first, MouseButton.Right);
                var inspect = Assert.Single(menu.Items.OfType<MenuItem>(), item => item.Name == "InspectEyesAndGenesMenuItem");
                Assert.True(menu.IsOpen);
                Assert.True(inspect.IsEnabled);
                inspect.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                menu.Close();
                var pane = Assert.Single(main.OwnedWindows, window => window.Title == "Eyes and genes");
                pane.SetRenderScaling(scale);
                pane.UpdateLayout();
                Assert.True(world.IsFollowing);
                Assert.Equal(before.Zoom, world.Zoom);
                Assert.NotEqual(before.Pan, world.Pan);
                var firstPan = world.Pan;
                var track = Named<CheckBox>("TrackRetinalCell");
                Assert.True(track.Focus());
                RenderedSliderInput.Press(pane, Key.Space, PhysicalKey.Space);
                Assert.False(world.IsFollowing);
                RenderedSliderInput.Press(pane, Key.Space, PhysicalKey.Space);
                Assert.True(world.IsFollowing);
                Assert.Contains($"Cell {firstKey.Slot}:{firstKey.Generation}", Text("RetinalSubject"));
                Assert.True(Named<Control>("RetinalConeDiagram").IsVisible);
                for (var i = 0; i < 9; i++)
                {
                    var row = Named<RadioButton>($"RetinalEye{i + 1}");
                    Assert.Contains($"reading {first.Vision.Eyes[i].Value}", AutomationProperties.GetName(row));
                }
                Assert.True(Named<RadioButton>($"RetinalEye{first.Vision.FocusEye + 1}").IsChecked);
                Assert.Equal("Gene 1 · Active", Text("RetinalGeneRow1"));
                Assert.Equal("Gene 2 · Off", Text("RetinalGeneRow2"));
                Capture(pane, "eyes");
                Capture(main, "pond");
                var eye = Named<RadioButton>("RetinalEye2");
                eye.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Contains("width 38.6", Text("RetinalEyeReading")
                    .Replace(CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator, ".", StringComparison.Ordinal));
                Assert.Contains("bearing 52.9", Text("RetinalEyeReading")
                    .Replace(CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator, ".", StringComparison.Ordinal));
                AssertActualConePaint(Named<Control>("RetinalConeDiagram"), first.Vision);

                var tabs = Named<TabControl>("RetinalTabs");
                tabs.SelectedIndex = 1;
                pane.UpdateLayout();
                Assert.Equal(first.Energy.ToString("N0"), Text("RetinalResourceEnergy"));
                Assert.Equal(first.Body.ToString("N0"), Text("RetinalResourceBody"));
                Assert.Equal(first.Poison.ToString("N0"), Text("RetinalResourcePoison"));
                var justAbove = first with { Waste = 0, PermanentWaste = 402 };
                world.SetSnapshot(actual with { Organisms = [justAbove, second] });
                await Until(() => Text("RetinalResourceWaste") == "402");
                Assert.False(Named<TextBlock>("RetinalWasteWarning").IsVisible);
                world.SetSnapshot(actual with { Organisms = [justAbove with { PermanentWaste = 403 }, second] });
                await Until(() => Named<TextBlock>("RetinalWasteWarning").IsVisible);
                Assert.Contains("Alzheimer’s risk", Text("RetinalWasteWarning"));
                Capture(pane, "resources");
                world.SetSnapshot(actual);
                tabs.SelectedIndex = 0;
                pane.UpdateLayout();

                ClickWorld(second, MouseButton.Left);
                await Until(() => Text("RetinalSubject").Contains($"Cell {secondKey.Slot}:{secondKey.Generation}",
                    StringComparison.Ordinal));
                Assert.Equal("Gene 1 · Active", Text("RetinalGeneRow1"));
                Assert.Equal(string.Empty, Text("RetinalGeneRow2"));
                Assert.Equal(before.Zoom, world.Zoom);
                Assert.NotEqual(firstPan, world.Pan);
                Assert.True(world.IsFollowing);
                var secondPan = world.Pan;
                var moved = second with { Position = [second.Position[0] + 400, second.Position[1]] };
                world.SetSnapshot(actual with { Organisms = [first, moved] });
                Assert.NotEqual(secondPan, world.Pan);
                Assert.Equal(actual.Tick, session.LatestSnapshot.Tick);
                Assert.Equal(frozen, await session.SaveAsync());

                // Keep the slot but not its generation: no old highlights or
                // geometry are allowed to masquerade as this replacement.
                var replacement = second with { Generation = second.Generation + 1 };
                world.SetSnapshot(actual with { Organisms = [first, replacement] });
                world.SelectKey(secondKey);
                await Until(() => Text("RetinalSubject") == "Click a live cell in the pond to inspect it.");
                Assert.False(world.IsFollowing);
                Assert.False(Named<Control>("RetinalConeDiagram").IsVisible);
                Assert.Equal(string.Empty, Text("RetinalGeneRow1"));

                // These negative cuts mutate only the presented records. They
                // exercise unsupported inputs without pretending to be engine runs.
                world.SetSnapshot(actual with { Organisms = [first with
                {
                    HasNativeRetinalSample = false,
                    CurrentGene = 99,
                    ActivationHistory = [new(actual.Tick - 1, [false, true, true])],
                }, second] });
                world.SelectKey(firstKey);
                await Until(() => Text("RetinalEyeReading") == "No eye data was published for this cell.");
                Assert.False(Named<Control>("RetinalConeDiagram").IsVisible);
                Assert.Equal("No gene activity sample for this tick.", Text("RetinalGeneStatus"));
                Assert.Equal(string.Empty, Text("RetinalGeneRow1"));
                Assert.Equal(frozen, await session.SaveAsync());

                // Use the actual native restriction commands now, not fabricated
                // booleans. The ordinary executable retains the last positive
                // eye reading while the selected robot is barred from seeing.
                var noVision = new RestrictionColumn(DisableVision: true);
                await session.ApplyNativeRestrictionOverwritesAsync(new RestrictionOptions(noVision, noVision));
                var visionDisabled = session.LatestSnapshot;
                var actor = SelectNative(visionDisabled);
                Assert.Equal(actual.Tick, visionDisabled.Tick);
                Assert.Equal<bool?>(false, actor.NativeCanSee);
                Assert.Equal<bool?>(true, actor.NativeCanExecuteDna);
                Assert.True(actor.HasNativeRetinalSample);
                Assert.Equal(first.Vision.Eyes[4].Value, actor.Vision.Eyes[4].Value);
                await Until(() => Text("RetinalEyeReading").StartsWith("Vision is disabled", StringComparison.Ordinal));
                Assert.False(Named<Control>("RetinalConeDiagram").IsVisible);
                Assert.Equal("Gene 1 · Active", Text("RetinalGeneRow1"));

                await session.StepAsync();
                var afterBlindTick = session.LatestSnapshot;
                actor = SelectNative(afterBlindTick);
                Assert.Equal(actual.Tick + 1, afterBlindTick.Tick);
                Assert.Equal(first.Vision.Eyes[4].Value, actor.Vision.Eyes[4].Value);
                Assert.Equal(afterBlindTick.Tick, actor.ActivationHistory[^1].Tick);

                var noDna = new RestrictionColumn(DisableDna: true);
                await session.ApplyNativeRestrictionOverwritesAsync(new RestrictionOptions(noDna, noDna));
                var pausedDna = session.LatestSnapshot;
                actor = SelectNative(pausedDna);
                Assert.Equal(afterBlindTick.Tick, pausedDna.Tick);
                Assert.Equal<bool?>(true, actor.NativeCanSee);
                Assert.Equal<bool?>(false, actor.NativeCanExecuteDna);
                await Until(() => Text("RetinalGeneStatus").StartsWith("DNA is now disabled.", StringComparison.Ordinal));
                Assert.Equal("Gene 1 · Active", Text("RetinalGeneRow1"));
                Assert.StartsWith("DNA execution is disabled", Text("RetinalEyeReading"));
                Assert.False(Named<Control>("RetinalConeDiagram").IsVisible);

                await session.StepAsync();
                var afterDnaTick = session.LatestSnapshot;
                actor = SelectNative(afterDnaTick);
                Assert.Equal(pausedDna.Tick + 1, afterDnaTick.Tick);
                Assert.Equal(pausedDna.Tick, actor.ActivationHistory[^1].Tick);
                Assert.Equal(first.Vision.Eyes[4].Value, actor.Vision.Eyes[4].Value);
                await Until(() => Text("RetinalGeneStatus") == "DNA execution is disabled. No gene activity sample for this tick.");
                Assert.Equal(string.Empty, Text("RetinalGeneRow1"));

                await session.ApplyNativeRestrictionOverwritesAsync(RestrictionOptions.Default);
                await session.StepAsync();
                var restored = session.LatestSnapshot;
                actor = SelectNative(restored);
                Assert.Equal<bool?>(true, actor.NativeCanSee);
                Assert.Equal<bool?>(true, actor.NativeCanExecuteDna);
                Assert.Equal(restored.Tick, actor.ActivationHistory[^1].Tick);
                await Until(() => Named<Control>("RetinalConeDiagram").IsVisible && Text("RetinalGeneRow1") == "Gene 1 · Active");

                // A complete older row is still real data, but missing flag
                // fields must not assert seeing is enabled.
                var unknownActor = actor with { NativeCanSee = null, NativeCanExecuteDna = null };
                var older = restored with { Organisms = restored.Organisms
                    .Select(bot => KeyOf(bot) == firstKey ? unknownActor : bot).ToArray() };
                SelectNative(older);
                await Until(() => Text("RetinalEyeReading").Contains("readings may be retained", StringComparison.Ordinal));
                Assert.True(Named<Control>("RetinalConeDiagram").IsVisible);
                Assert.Equal("Gene 1 · Active", Text("RetinalGeneRow1"));
                pane.Close();
                Assert.False(world.IsFollowing);

                OrganismSnapshot SelectNative(EngineSnapshot frame)
                {
                    world.SetSnapshot(frame);
                    world.SelectKey(firstKey);
                    return Assert.Single(frame.Organisms, bot => KeyOf(bot) == firstKey);
                }

                T Named<T>(string name) where T : Control =>
                    Assert.IsAssignableFrom<T>(Assert.Single(pane.GetVisualDescendants().OfType<Control>(), c => c.Name == name));
                string Text(string name) => Named<TextBlock>(name).Text ?? string.Empty;

                void ClickWorld(OrganismSnapshot bot, MouseButton button)
                {
                    var sx = world.Bounds.Width / actual.WorldSize[0];
                    var sy = world.Bounds.Height / actual.WorldSize[1];
                    if (world.FixedRatio) sx = sy = Math.Min(sx, sy);
                    var inView = new Point(bot.Position[0] * sx * world.Zoom + world.Pan.X,
                        bot.Position[1] * sy * world.Zoom + world.Pan.Y);
                    var point = world.TranslatePoint(inView, main)!.Value;
                    main.MouseDown(point, button, RawInputModifiers.None);
                    main.MouseUp(point, button, RawInputModifiers.None);
                }

                void Capture(Window window, string suffix)
                {
                    if (Environment.GetEnvironmentVariable("DB2_RETINAL_INSPECTOR_PNG") is not { Length: > 0 } path)
                        return;
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                    using var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("No inspector frame.");
                    var stem = Path.GetFileNameWithoutExtension(path);
                    var receipt = Path.Combine(Path.GetDirectoryName(path) ?? string.Empty, $"{stem}-{suffix}-{scale:0.0}.png");
                    using var output = File.Create(receipt);
                    frame.Save(output, new PngBitmapEncoderOptions());
                }
            }
            finally
            {
                foreach (var child in main.OwnedWindows.ToArray()) child.Close();
                typeof(MainWindow).GetField("_skipLastExitCheckpoint", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .SetValue(main, true);
                main.Close();
            }
        }, CancellationToken.None);
    }

    private static void AssertActualConePaint(Control diagram, VisionSnapshot vision)
    {
        var size = new PixelSize((int)Math.Ceiling(diagram.Bounds.Width), (int)Math.Ceiling(diagram.Bounds.Height));
        using var frame = new RenderTargetBitmap(size, new Vector(96, 96));
        frame.Render(diagram);
        using var bitmap = new WriteableBitmap(size, frame.Dpi, PixelFormat.Rgba8888, AlphaFormat.Unpremul);
        using var pixels = bitmap.Lock();
        frame.CopyPixels(pixels);

        var eye = vision.Eyes[1];
        var commonFrameRadius = Math.Min(diagram.Bounds.Width, diagram.Bounds.Height) / 2 - 8;
        var sampleDistance = .72 * commonFrameRadius * eye.Range / vision.Eyes.Max(value => value.Range);
        var x = (int)Math.Round(diagram.Bounds.Width / 2 + Math.Cos(eye.CenterRadians) * sampleDistance);
        var y = (int)Math.Round(diagram.Bounds.Height / 2 - Math.Sin(eye.CenterRadians) * sampleDistance);
        // This native asymmetric cone reaches above the axis. Mirroring the Y
        // bearing or painting the same-size default rays cannot pass the pair.
        Assert.NotEqual(Pixel(2, 2), Pixel(x, y));
        Assert.Equal(Pixel(2, 2), Pixel(x, size.Height - 1 - y));

        int Pixel(int x, int y) => Marshal.ReadInt32(pixels.Address, y * pixels.RowBytes + x * 4);
    }

    private static OrganismKey KeyOf(OrganismSnapshot bot) => new(bot.Slot, bot.Generation);

    private static async Task Until(Func<bool> ready)
    {
        for (var i = 0; i < 80 && !ready(); i++) await Task.Delay(20);
        Assert.True(ready());
    }
}
