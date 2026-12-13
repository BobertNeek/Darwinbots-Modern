using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Darwinbots.Desktop.Core;

namespace Darwinbots.Desktop.Views;

/// <summary>An explicitly separate, read-only-at-the-camera experimental world.</summary>
public sealed class ResidentLabWindow : Window
{
    private static readonly FilePickerFileType LabFiles = new("Resident Lab world") { Patterns = ["*.dbres"] };
    private const uint DefaultStandardBatch = 16;
    private static readonly (string Label, uint Capacity, uint Plants, uint Animals, uint MutationPerMillion)[] TurboPresets =
    [
        ("Starter (400 / 512)", 512, 300, 100, 150_000),
        ("Turbo 1K (800 / 1024)", 1024, 600, 200, 150_000),
        ("Turbo 2K (1600 / 2048)", 2048, 1200, 400, 150_000),
        ("Massive 4K (3200 / 4096)", 4096, 2400, 800, 150_000),
    ];
    private static readonly uint[] BatchChoices = [16, 64, 256];
    private readonly LabCanvas _canvas = new() { Name = "ResidentWorldCanvas" };
    private readonly TextBlock _status = new() { Name = "ResidentStatus", Text = "Start a colony or open a Lab save.", TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _selection = new() { Text = "Click a cell to inspect it.", TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _diagnostics = new() { Name = "ResidentDiagnostics", TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _slotDnaText = new() { Name = "ResidentSlotDna", FontFamily = new FontFamily("Consolas, Monospace"), FontSize = 11, TextWrapping = TextWrapping.Wrap };
    private readonly Expander _slotDnaExpander = new() { Header = "Selected cell DNA (GPU)", IsVisible = false };
    private readonly TextBlock _openError = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Expander _openErrorDetails = new() { Header = "Open error details", IsVisible = false };
    private readonly Button _new = Button("New colony", "NewResidentColony");
    private readonly Button _play = Button("Play", "PlayResidentColony");
    private readonly Button _step = Button("Step", "StepResidentColony");
    private readonly Button _open = Button("Open Lab", "OpenResidentLab");
    private readonly Button _save = Button("Save Lab", "SaveResidentLab");
    private readonly Button _fit = Button("Fit view", "FitResidentView");
    private readonly ComboBox _presetSelector = new() { Name = "TurboPondPresetSelector", SelectedIndex = 1, Margin = new Thickness(0, 0, 7, 4), VerticalAlignment = VerticalAlignment.Center };
    private readonly ComboBox _speedSelector = new() { Name = "TurboPondSpeedSelector", SelectedIndex = 1, Margin = new Thickness(0, 0, 7, 4), VerticalAlignment = VerticalAlignment.Center };
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private readonly ResidentLabProfile _profile;
    private ResidentLabClient? _client;
    private bool _playing, _busy, _closeRequested;
    private uint _epoch;
    private uint _nextSeed = 37;
    private uint _savedOrOpenedTick;
    private double _lastTicksPerSecond;
    private Button? _decisionFocus;

    public ResidentLabWindow() : this(ResidentLabProfile.Standard) { }

    public ResidentLabWindow(ResidentLabProfile profile)
    {
        _profile = profile;
        var trial = profile == ResidentLabProfile.PlantPhysicsTrial;
        var turbo = profile == ResidentLabProfile.TurboPond;
        var headingText = turbo ? "GPU Turbo Pond" : trial ? "Resident Lab: Plant Physics Trial" : "Resident Lab";
        Title = $"Darwinbots • {headingText}";
        Width = turbo ? 1040 : 920;
        Height = turbo ? 720 : 650;
        MinWidth = 535;
        MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        if (turbo)
        {
            _timer.Interval = TimeSpan.FromMilliseconds(60);
            foreach (var preset in TurboPresets) _presetSelector.Items.Add(preset.Label);
            _presetSelector.SelectedIndex = 1;
            foreach (var batch in BatchChoices) _speedSelector.Items.Add($"{batch}× batch");
            _speedSelector.SelectedIndex = 1;
            AutomationProperties.SetName(_presetSelector, "GPU Turbo Pond size preset");
            AutomationProperties.SetName(_speedSelector, "GPU ticks per batch");
        }
        var controls = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var button in new[] { _new, _play, _step, _open, _save, _fit })
        {
            button.Margin = new Thickness(0, 0, 7, 4);
            controls.Children.Add(button);
        }
        if (turbo)
        {
            controls.Children.Add(_presetSelector);
            controls.Children.Add(_speedSelector);
        }
        var instructions = new TextBlock
        {
            FontSize = 12, TextWrapping = TextWrapping.Wrap,
            Text = "Green: algae  •  Blue: animals  •  Gold: outgoing energy shots  •  Mint: returning energy",
        };
        var heading = new StackPanel { Spacing = 3 };
        heading.Children.Add(new TextBlock { Text = headingText, FontSize = 23, FontWeight = FontWeight.SemiBold });
        heading.Children.Add(new TextBlock
        {
            Text = turbo
                ? "Bulk-synchronous GPU evolution pond with per-organism mutable DNA. Separate from Classic DB2 CPU worlds and saves."
                : trial
                    ? "Experimental plant movement and collisions. Trial saves only; separate from the standard Resident Lab."
                    : "Experimental colony. Separate from your normal worlds and saves.",
            TextWrapping = TextWrapping.Wrap, FontSize = 13
        });
        heading.Children.Add(controls);
        heading.Children.Add(instructions);
        var footer = new StackPanel { Spacing = 3 };
        footer.Children.Add(_status);
        footer.Children.Add(_selection);
        _slotDnaExpander.Content = new ScrollViewer { MaxHeight = 140, Content = _slotDnaText };
        footer.Children.Add(_slotDnaExpander);
        footer.Children.Add(new Expander { Header = "Lab details", Content = _diagnostics });
        _openErrorDetails.Content = _openError;
        footer.Children.Add(_openErrorDetails);
        var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), Margin = new Thickness(16), RowSpacing = 10 };
        layout.Children.Add(heading);
        Grid.SetRow(_canvas, 1);
        layout.Children.Add(_canvas);
        Grid.SetRow(footer, 2);
        layout.Children.Add(footer);
        Content = layout;
        AutomationProperties.SetName(_canvas, "Colony view. Click a cell to inspect. Right drag to pan. Scroll to zoom.");
        _canvas.SelectionChanged += cell =>
        {
            if (cell is null)
            {
                _selection.Text = "Click a cell to inspect it.";
                _slotDnaExpander.IsVisible = false;
                _slotDnaText.Text = string.Empty;
                return;
            }
            var muts = _profile == ResidentLabProfile.TurboPond ? $"  ·  Mutations {cell.LineageMutations}" : string.Empty;
            _selection.Text = $"{(cell.Genome == 0 ? "Alga" : "Animal")} #{cell.Slot}  ·  Energy {cell.Energy}  ·  Chloroplasts {cell.Chloroplasts}{muts}";
            if (_profile == ResidentLabProfile.TurboPond && _client is not null && !_busy)
                _ = LoadSelectedCellDnaAsync(cell.Slot);
        };
        _new.Click += (_, _) => _ = RunAsync(NewAsync, "Could not start the colony");
        _open.Click += (_, _) => _ = RunAsync(OpenAsync, "Could not open the Lab save");
        _save.Click += (_, _) => _ = RunAsync(SaveAsync, "Could not save the Lab");
        _play.Click += (_, _) => TogglePlay();
        _step.Click += (_, _) => _ = RunAsync(() => AdvanceAsync(1), "Could not step");
        _fit.Click += (_, _) => _canvas.Fit();
        _timer.Tick += (_, _) =>
        {
            if (_playing && !_busy) _ = RunAsync(() => AdvanceAsync(CurrentRunningBatch()), "The Lab stopped");
        };
        Closing += (_, e) =>
        {
            Pause();
            if (_busy)
            {
                _closeRequested = true;
                e.Cancel = true;
            }
        };
        Closed += (_, _) =>
        {
            _timer.Stop();
            _client?.Dispose();
            _client = null;
        };
        Opened += (_, _) => _new.Focus();
        UpdateControls();
    }

    private static Button Button(string caption, string name) => new() { Content = caption, Name = name };

    private uint CurrentRunningBatch()
    {
        if (_profile != ResidentLabProfile.TurboPond) return DefaultStandardBatch;
        var index = _speedSelector.SelectedIndex;
        return index >= 0 && index < BatchChoices.Length ? BatchChoices[index] : 64;
    }

    private void TogglePlay()
    {
        if ((_busy && !_playing) || _client is null || _canvas.Faulted) return;
        ClearOpenError();
        if (_playing)
        {
            Pause();
            if (!_busy) _status.Text = $"Paused at tick {_canvas.Tick}.";
        }
        else
        {
            _playing = true;
            _status.Text = "Colony running.";
            _timer.Start();
            _ = RunAsync(() => AdvanceAsync(CurrentRunningBatch()), "The Lab stopped");
        }
        UpdateControls();
    }

    private void Pause()
    {
        _playing = false;
        _timer.Stop();
    }

    private async Task RunAsync(Func<Task> work, string failure)
    {
        if (_busy || _closeRequested) return;
        _busy = true;
        UpdateControls();
        try { await work(); }
        catch (Exception error)
        {
            Pause();
            var detail = error is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException
                ? "This build does not have the Resident Lab engine."
                : error.Message;
            _status.Text = $"{failure}: {detail}";
        }
        finally
        {
            _busy = false;
            UpdateControls();
            if (_closeRequested) Close();
            else if (_decisionFocus is { } control) control.Focus(NavigationMethod.Tab);
            _decisionFocus = null;
        }
    }

    private async Task NewAsync()
    {
        Pause();
        if (!await ConfirmReplaceAsync("Start a new colony?", "Start new", _new)) return;
        _status.Text = "Preparing a new colony…";
        var seed = _nextSeed;
        (ResidentLabClient Client, ResidentLabPresentation Presentation) replacement;
        if (_profile == ResidentLabProfile.TurboPond)
        {
            var index = Math.Clamp(_presetSelector.SelectedIndex, 0, TurboPresets.Length - 1);
            var preset = TurboPresets[index];
            replacement = await PrepareWorldAsync(() => ResidentLabClient.CreateTurbo(
                seed, preset.Capacity, preset.Plants, preset.Animals, preset.MutationPerMillion));
        }
        else
        {
            replacement = await PrepareWorldAsync(() => ResidentLabClient.Create(seed, _profile));
        }
        if (await InstallWorldAsync(replacement, $"Colony ready. Seed {seed}. Press Play to begin.")) _nextSeed++;
    }

    private async Task LoadSelectedCellDnaAsync(uint slot)
    {
        var session = _client;
        var epoch = _epoch;
        if (session is null) return;
        try
        {
            var dna = await Task.Run(() => session.ReadSlotDna(slot));
            if (epoch == _epoch && !_closeRequested)
            {
                _slotDnaText.Text = dna;
                _slotDnaExpander.IsVisible = true;
            }
        }
        catch
        {
            // Slot may have died between click and readback; keep UI quiet.
        }
    }

    private async Task OpenAsync()
    {
        Pause();
        IReadOnlyList<IStorageFile> files;
        try
        {
            files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Open a Lab world", AllowMultiple = false, FileTypeFilter = [LabFiles]
            });
        }
        catch (Exception error)
        {
            ReportOpenError("The file chooser couldn't open. Use Open Lab to try again.", error);
            return;
        }
        if (_closeRequested) return;
        if (files.Count == 0)
        {
            ClearOpenError();
            _status.Text = _client is null ? "No Lab save selected." : $"Paused at tick {_canvas.Tick}.";
            return;
        }
        var path = files[0].TryGetLocalPath();
        if (path is null)
        {
            ReportOpenError("Choose a .dbres Lab save on this computer.");
            return;
        }
        var extension = Path.GetExtension(path);
        if (extension.Equals(".db3s", StringComparison.OrdinalIgnoreCase) || extension.Equals(".sim", StringComparison.OrdinalIgnoreCase))
        {
            ReportOpenError("Open regular Darwinbots saves in Darwinbots. Resident Lab opens .dbres saves.");
            return;
        }
        if (!extension.Equals(ResidentLabClient.Extension, StringComparison.OrdinalIgnoreCase))
        {
            ReportOpenError("Choose a .dbres save made in Resident Lab.");
            return;
        }
        (ResidentLabClient Client, ResidentLabPresentation Presentation) replacement;
        try
        {
            replacement = await PrepareWorldAsync(() => ResidentLabClient.Restore(ResidentLabClient.ReadLocalCheckpoint(path), _profile));
        }
        catch (Exception error)
        {
            ReportOpenError(ExplainOpenFailure(error), error);
            return;
        }
        await InstallWorldAsync(replacement, $"Opened {Path.GetFileName(path)}. Press Play to continue.",
            () => ConfirmReplaceAsync("Open this Lab save?", "Open save", _open));
    }

    private void ReportOpenError(string message, Exception? error = null)
    {
        _status.Text = $"Could not open the Lab save: {message}" + (_client is null ? "" : " Your current colony is unchanged.");
        _openError.Text = error?.Message;
        _openErrorDetails.IsExpanded = false;
        _openErrorDetails.IsVisible = error is not null;
    }

    private void ClearOpenError()
    {
        _openErrorDetails.IsExpanded = false;
        _openErrorDetails.IsVisible = false;
        _openError.Text = null;
    }

    private static string ExplainOpenFailure(Exception error)
    {
        if (error.Message.Contains("belongs to a different Resident Lab mode", StringComparison.OrdinalIgnoreCase))
            return "This save belongs to a different Resident Lab mode. Open it in the mode that made it.";
        if (error is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
            return "This build does not have the Resident Lab engine.";
        if (error is FileNotFoundException or DirectoryNotFoundException)
            return "That Lab save couldn't be found. Check where it is and try again.";
        if (error is UnauthorizedAccessException)
            return "That Lab save can't be read here. Try a copy in a folder you can open.";
        // The native API returns the condition as a message. Only known format
        // failures should suggest file damage or a version mismatch to the player.
        if (error is InvalidOperationException && (error.Message.Contains("unreadable resident lab checkpoint", StringComparison.Ordinal)
            || error.Message.Contains("unsupported resident lab format", StringComparison.Ordinal)
            || error.Message.Contains("declared fresh stock profile", StringComparison.Ordinal)))
            return "This Lab save may be damaged or from a different version. Try another .dbres save.";
        return "This file couldn't be opened in Resident Lab. Try another .dbres save or check Open error details.";
    }

    private async Task<bool> ConfirmReplaceAsync(string question, string action, Button trigger)
    {
        if (_closeRequested) return false;
        if (_client is null || _canvas.Tick == _savedOrOpenedTick) return true;

        var keep = new Button { Content = "Keep colony", IsDefault = true, IsCancel = true };
        var replace = new Button { Content = action };
        var prompt = new Window
        {
            Title = question, Width = 420, SizeToContent = SizeToContent.Height, CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel
            {
                Margin = new Thickness(18), Spacing = 12,
                Children =
                {
                    new TextBlock { Text = question, FontWeight = FontWeight.SemiBold },
                    new TextBlock
                    {
                        Text = "This will replace the current colony and discard unsaved changes. Keep colony to go back and use Save Lab first.",
                        TextWrapping = TextWrapping.Wrap,
                    },
                    new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                        Spacing = 8, Children = { keep, replace } },
                },
            },
        };
        keep.Click += (_, _) => prompt.Close(false);
        replace.Click += (_, _) => prompt.Close(true);
        prompt.Opened += (_, _) => keep.Focus(NavigationMethod.Tab);
        var approved = await prompt.ShowDialog<bool>(this);
        if (!approved) _decisionFocus = trigger;
        return approved && !_closeRequested;
    }

    private static Task<(ResidentLabClient Client, ResidentLabPresentation Presentation)> PrepareWorldAsync(Func<ResidentLabClient> create)
        => Task.Run(() =>
        {
            var client = create();
            try
            {
                var firstFrame = client.Present();
                if (firstFrame.Frame.Fault != 0) throw new InvalidDataException("The Lab world did not open at a healthy tick.");
                return (Client: client, Presentation: firstFrame);
            }
            catch { client.Dispose(); throw; }
        });

    private async Task<bool> InstallWorldAsync((ResidentLabClient Client, ResidentLabPresentation Presentation) replacement,
        string status, Func<Task<bool>>? confirm = null)
    {
        // A prospective Open must validate before it can prompt or displace the
        // live handle. Declining (including Escape/close) destroys only the candidate.
        var installed = false;
        try
        {
            if (_closeRequested || (confirm is not null && !await confirm()) || _closeRequested) return false;
            var old = _client;
            _client = replacement.Client;
            installed = true;
            _epoch++;
            Accept(_epoch, replacement.Presentation);
            _savedOrOpenedTick = replacement.Presentation.Frame.Tick;
            ClearOpenError();
            _status.Text = status;
            if (old is not null) await Task.Run(old.Dispose);
            return true;
        }
        finally
        {
            if (!installed) await Task.Run(replacement.Client.Dispose);
        }
    }

    private async Task SaveAsync()
    {
        Pause();
        var session = _client;
        if (session is null) return;
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save a Lab world to a new file", DefaultExtension = "dbres",
            SuggestedFileName = $"Colony-{_canvas.Tick}.dbres", FileTypeChoices = [LabFiles]
        });
        if (file is null)
        {
            _status.Text = $"Paused at tick {_canvas.Tick}.";
            return;
        }
        var path = file.TryGetLocalPath() ?? throw new IOException("Choose a local Lab save.");
        var allowOverwrite = _profile == ResidentLabProfile.TurboPond;
        await Task.Run(() => ResidentLabClient.SaveLocalCheckpoint(path, session.Checkpoint(), overwrite: allowOverwrite));
        _savedOrOpenedTick = _canvas.Tick;
        ClearOpenError();
        _status.Text = $"Saved {Path.GetFileName(path)} at tick {_canvas.Tick}.";
    }

    private async Task AdvanceAsync(uint ticks)
    {
        var session = _client;
        if (session is null || _canvas.Faulted) return;
        var epoch = _epoch;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var presentation = await Task.Run(() =>
        {
            session.Advance(ticks);
            return session.Present();
        });
        sw.Stop();
        if (sw.Elapsed.TotalSeconds > 0.0001)
            _lastTicksPerSecond = ticks / sw.Elapsed.TotalSeconds;
        if (!Accept(epoch, presentation)) return;
        ClearOpenError();
        if (presentation.Frame.Fault != 0)
        {
            Pause();
            _status.Text = $"The Lab stopped. Last completed tick: {_canvas.Tick}.";
        }
        else if (_profile == ResidentLabProfile.TurboPond)
        {
            var algae = presentation.Frame.Cells.Count(c => c.Genome == 0);
            var animals = presentation.Frame.Cells.Length - algae;
            _status.Text = $"{(_playing ? "Playing" : "Paused")} · tick {_canvas.Tick:N0} · {_lastTicksPerSecond:F0} ticks/s · {algae} algae, {animals} animals · {presentation.Frame.Mutations:N0} GPU mutations";
        }
        else
        {
            _status.Text = $"{(_playing ? "Playing" : "Paused")} · tick {_canvas.Tick} · {presentation.Frame.Cells.Length} living cells";
        }
    }

    private bool Accept(uint epoch, ResidentLabPresentation presentation)
    {
        if (epoch != _epoch || _closeRequested) return false;
        _canvas.Publish(epoch, presentation);
        var io = presentation.Io;
        var packets = presentation.LivePackets > presentation.Packets.Length
            ? $"{presentation.Packets.Length} drawn of {presentation.LivePackets} live packets (display limit)"
            : $"{presentation.LivePackets} live packets";
        var evo = presentation.Frame.MutableDna
            ? $"\nGPU Mutable DNA · Capacity {presentation.Frame.Capacity} · Births {presentation.Frame.Births:N0} · Deaths {presentation.Frame.Deaths:N0} · Mutations {presentation.Frame.Mutations:N0}"
            : string.Empty;
        _diagnostics.Text = $"{presentation.Adapter.Name} · {presentation.Adapter.DeviceType} · {presentation.Adapter.Backend}\n"
            + $"Committed tick {presentation.Frame.Tick} · {packets}{evo}\n"
            + $"{io.SimulationSubmissions} batches · {io.SubmittedTickRequests} tick requests · {io.FrameReads} frames\n"
            + $"{io.Maps} state readbacks · {io.DownloadedBytes:N0} bytes read";
        return true;
    }

    private void UpdateControls()
    {
        var usable = _client is not null && !_canvas.Faulted;
        _new.IsEnabled = !_busy && !_playing;
        _open.IsEnabled = !_busy && !_playing;
        _save.IsEnabled = !_busy && !_playing && usable;
        _step.IsEnabled = !_busy && !_playing && usable;
        _play.IsEnabled = usable && (!_busy || _playing);
        _play.Content = _playing ? "Pause" : "Play";
        AutomationProperties.SetName(_play, _playing ? "Pause" : "Play");
        _fit.IsEnabled = _client is not null;
    }

    private sealed class LabCanvas : Control
    {
        private static readonly IBrush Background = new SolidColorBrush(Color.Parse("#091922"));
        private static readonly IBrush Basin = new SolidColorBrush(Color.Parse("#112c36"));
        private static readonly IBrush Alga = new SolidColorBrush(Color.Parse("#7ac27a"));
        private static readonly IBrush Animal = new SolidColorBrush(Color.Parse("#66cadc"));
        private static readonly Pen Rim = new(new SolidColorBrush(Color.Parse("#376173")), 1);
        private static readonly Pen CellRim = new(new SolidColorBrush(Color.Parse("#0b2f37")), 1);
        private static readonly Pen Selected = new(Brushes.White, 2);
        private static readonly IBrush Outgoing = new SolidColorBrush(Color.Parse("#ffc66d"));
        private static readonly IBrush Returning = new SolidColorBrush(Color.Parse("#88f2d0"));
        private static readonly Pen OutgoingTrail = new(Outgoing, 1);
        private static readonly Pen ReturningTrail = new(Returning, 1);
        private ResidentLabPresentation? _scene;
        private uint _epoch;
        private (uint Slot, uint Generation)? _picked;
        private Vector _pan;
        private double _zoom = 1;
        private Point? _panStart;
        public uint Tick => _scene?.Frame.Tick ?? 0;
        public bool Faulted => (_scene?.Frame.Fault ?? 0) != 0;
        public event Action<ResidentLabCell?>? SelectionChanged;

        public LabCanvas() { Focusable = true; ClipToBounds = true; }

        public void Publish(uint epoch, ResidentLabPresentation scene)
        {
            if (epoch != _epoch)
            {
                _epoch = epoch;
                _picked = null;
                Fit();
            }
            _scene = scene;
            if (SelectedCell() is null) _picked = null;
            SelectionChanged?.Invoke(SelectedCell());
            InvalidateVisual();
        }

        public void Fit()
        {
            _zoom = 1;
            _pan = default;
            InvalidateVisual();
        }

        private ResidentLabCell? SelectedCell() => _picked is { } key
            ? _scene?.Frame.Cells.FirstOrDefault(cell => (cell.Slot, cell.Generation) == key)
            : null;

        private (Point Origin, double Scale) Transform()
        {
            if (_scene?.Frame.WorldSize is not [var w, var h]) return (new Point(), 1);
            var fit = Math.Max(.00001, Math.Min(Math.Max(1, Bounds.Width - 20) / w, Math.Max(1, Bounds.Height - 20) / h));
            var scale = fit * _zoom;
            return (new Point((Bounds.Width - w * scale) / 2, (Bounds.Height - h * scale) / 2) + _pan, scale);
        }

        public override void Render(DrawingContext context)
        {
            base.Render(context);
            context.FillRectangle(Background, new Rect(Bounds.Size));
            if (_scene is not { } scene) return;
            var (origin, scale) = Transform();
            var world = new Rect(origin, new Size(scene.Frame.WorldSize[0] * scale, scene.Frame.WorldSize[1] * scale));
            context.DrawRectangle(Basin, Rim, world);
            Point At(float[] p) => origin + new Vector(p[0] * scale, p[1] * scale);
            using var clip = context.PushClip(world);
            foreach (var cell in scene.Frame.Cells)
            {
                var p = At(cell.Position);
                var radius = Math.Max(1.2, cell.Radius * scale);
                context.DrawEllipse(cell.Genome == 0 ? Alga : Animal, CellRim, p, radius, radius);
            }
            foreach (var packet in scene.Packets)
            {
                var p = At(packet.Position);
                var brush = packet.Phase == 2 ? Returning : Outgoing;
                var pen = packet.Phase == 2 ? ReturningTrail : OutgoingTrail;
                var direction = new Vector(packet.Velocity[0] * scale, packet.Velocity[1] * scale);
                if (direction.Length > 0)
                    context.DrawLine(pen, p - direction * Math.Min(1, 6 / direction.Length), p);
                context.DrawEllipse(brush, null, p, 1.7, 1.7);
            }
            if (SelectedCell() is { } selected)
            {
                var p = At(selected.Position);
                var radius = Math.Max(1.2, selected.Radius * scale) + 3;
                context.DrawEllipse(null, Selected, p, radius, radius);
            }
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            if (_scene is null) return;
            var point = e.GetCurrentPoint(this);
            if (point.Properties.IsRightButtonPressed || point.Properties.IsMiddleButtonPressed)
            {
                _panStart = point.Position;
                e.Pointer.Capture(this);
                e.Handled = true;
                return;
            }
            if (!point.Properties.IsLeftButtonPressed) return;
            Focus();
            var (origin, scale) = Transform();
            var world = (point.Position - origin) / scale;
            var best = _scene.Frame.Cells.Select(cell => (Cell: cell, Distance: new Vector(world.X - cell.Position[0], world.Y - cell.Position[1]).Length))
                .Where(hit => hit.Distance <= Math.Max(hit.Cell.Radius, 4 / scale))
                .OrderBy(hit => hit.Distance).ThenBy(hit => hit.Cell.Slot).FirstOrDefault().Cell;
            _picked = best is null ? null : (best.Slot, best.Generation);
            SelectionChanged?.Invoke(best);
            InvalidateVisual();
            e.Handled = true;
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            if (_panStart is not { } start) return;
            var p = e.GetPosition(this);
            _pan += p - start;
            _panStart = p;
            InvalidateVisual();
            e.Handled = true;
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            base.OnPointerReleased(e);
            if (_panStart is null) return;
            _panStart = null;
            e.Pointer.Capture(null);
            e.Handled = true;
        }

        protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
        {
            base.OnPointerCaptureLost(e);
            _panStart = null;
        }

        protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
        {
            base.OnPointerWheelChanged(e);
            if (_scene is null) return;
            ZoomAt(e.GetPosition(this), Math.Pow(1.15, e.Delta.Y));
            e.Handled = true;
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (_scene is null) return;
            switch (e.Key)
            {
                case Key.Left: _pan += new Vector(24, 0); break;
                case Key.Right: _pan += new Vector(-24, 0); break;
                case Key.Up: _pan += new Vector(0, 24); break;
                case Key.Down: _pan += new Vector(0, -24); break;
                case Key.Add: ZoomAt(new Point(Bounds.Width / 2, Bounds.Height / 2), 1.15); break;
                case Key.Subtract: ZoomAt(new Point(Bounds.Width / 2, Bounds.Height / 2), 1 / 1.15); break;
                case Key.Home: Fit(); break;
                default: return;
            }
            InvalidateVisual();
            e.Handled = true;
        }

        private void ZoomAt(Point anchor, double multiplier)
        {
            var (origin, scale) = Transform();
            var world = (anchor - origin) / scale;
            _zoom = Math.Clamp(_zoom * multiplier, .5, 8);
            var (next, nextScale) = Transform();
            _pan += anchor - (next + world * nextScale);
            InvalidateVisual();
        }
    }
}
