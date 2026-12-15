using System.Diagnostics;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Darwinbots.Desktop.Services;
using Darwinbots.Desktop.Survival;

namespace Darwinbots.Desktop.Views;

internal enum SurvivalMode { Evolution, Pilot }

public sealed partial class SurvivalWindow : Window
{
    internal const double DecisionSeconds = .24;
    private readonly SurvivalJournal _journal;
    private readonly Dictionary<(Strategy, Method), EvolutionPond> _quests = [];
    private readonly Dictionary<CellRole, CellTrial> _trials = [];
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private readonly Stopwatch _clock = new();
    private readonly HashSet<Key> _keys = [];
    private readonly bool _pilot;
    private readonly int _firstSeed;
    private Strategy _strategy;
    private Method _method;
    private PointRule _rule;
    private int _route, _speed = 1;
    private double _remaining;
    private bool _dragging;
    internal EvolutionPond? Quest => Pond.Quest;
    internal CellTrial? Trial => Pond.Trial;
    private PlayState State => Quest?.State ?? Trial!.State;
    private string RecordKey => Quest is { } pond
        ? SurvivalJournal.Key(pond.Strategy, pond.Method, pond.Rule) : $"pilot/{Trial!.Role}";

    public SurvivalWindow() : this(SurvivalMode.Evolution, AvaloniaDesktopStorageService.Instance, new Size(1280, 800)) { }

    internal SurvivalWindow(SurvivalMode mode, IDesktopStorageService storage, Size size, int? seed = null)
    {
        InitializeComponent();
        _pilot = mode == SurvivalMode.Pilot;
        _firstSeed = seed ?? Random.Shared.Next(1, int.MaxValue);
        _journal = new SurvivalJournal(storage);
        Width = Math.Max(MinWidth, size.Width);
        Height = Math.Max(MinHeight, size.Height);
        Title = "Darwinbots  ·  " + (ModeTitle.Text = _pilot ? "Play a cell" : "Evolution quests");
        Warn(_journal.Error);
        PilotTools.IsVisible = _pilot;
        QuestTools.IsVisible = MethodStrip.IsVisible = SpeedButton.IsVisible = !_pilot;
        if (_pilot) Grid.SetColumnSpan(RouteButtons, 2);
        CreateChoices();
        ResizePanels(new Size(Width, Height));
        SwitchTo(0, Method.Build);
        SizeChanged += (_, e) => ResizePanels(e.NewSize);
        _timer.Tick += Frame;
        AddHandler(KeyDownEvent, KeyPressed, RoutingStrategies.Tunnel);
        AddHandler(KeyUpEvent, KeyReleased, RoutingStrategies.Tunnel);
        Pond.PointerCaptureLost += (_, _) => _dragging = false;
        Deactivated += (_, _) => { Pause(); _keys.Clear(); };
        Closed += (_, _) =>
        {
            _timer.Stop();
            _timer.Tick -= Frame;
            foreach (var pond in _quests.Values) pond.Dispose();
            _quests.Clear();
        };
    }

    private void SwitchTo(int index, Method method, bool restart = false)
    {
        Pause();
        if (_pilot)
        {
            var role = (CellRole)index;
            if (restart || !_trials.TryGetValue(role, out var trial))
                _trials[role] = trial = new CellTrial(role);
            Pond.Trial = trial;
        }
        else
        {
            var key = ((Strategy)index, method);
            if (!_quests.TryGetValue(key, out var quest) || restart)
            {
                // The first Build and Evolve attempts face the same food layout.
                var fresh = new EvolutionPond(key.Item1, method, _rule,
                    restart ? Random.Shared.Next(1, int.MaxValue) : _firstSeed);
                quest?.Dispose();
                _quests[key] = quest = fresh;
            }
            Pond.Quest = quest;
            _strategy = quest.Strategy;
            _method = method;
            _rule = quest.Rule;
        }
        _route = index;
        _remaining = 0;
        Warn(_journal.Error);
        ShowSection(Quest?.Stage == 2);
        Pond.ResetCamera();
        SideScroll.Offset = default;
        Refresh();
    }

    private void Frame(object? sender, EventArgs args)
    {
        var dt = Math.Min(.1, _clock.Elapsed.TotalSeconds);
        _clock.Restart();
        Advance(dt);
    }

    internal void Advance(double dt)
    {
        if (State != PlayState.Running) return;
        _remaining += dt * _speed;
        var interval = _pilot ? CellTrial.Step : DecisionSeconds;
        var changed = false;
        try
        {
            while (_remaining >= interval && State == PlayState.Running)
            {
                _remaining -= interval;
                if (Quest is { } quest)
                {
                    Pond.BeginStep();
                    var stage = quest.Stage;
                    quest.Tick();
                    if (stage != quest.Stage) ShowSection(quest.Stage == 2);
                }
                else Trial!.Tick();
                changed = true;
            }
            Pond.Interpolation = State == PlayState.Running ? (float)(_remaining / interval) : 1;
            Pond.InvalidateVisual();
            if (!changed) return;
            if (State == PlayState.Won)
            {
                _journal.Finish(RecordKey, Quest?.Cycle ?? (int)Math.Round(Trial!.Seconds * 1000));
                Warn(_journal.Error);
            }
            Refresh();
        }
        catch (Exception e)
        {
            Pause();
            Warn($"The pond stopped. Restart to try again. {e.Message}");
        }
    }

    private void Pause()
    {
        _keys.RemoveWhere(IsDirection);
        _dragging = false;
        if (Quest is null && Trial is null || State != PlayState.Running) return;
        Quest?.Pause();
        Trial?.Pause();
        _remaining = 0;
        Pond.ResetCamera();
        Refresh();
    }

    private void TogglePause()
    {
        if (State == PlayState.Running) { Pause(); return; }
        if (State != PlayState.Paused) return;
        Quest?.Start();
        Trial?.Start();
        Refresh();
    }

    private void StartOrAct()
    {
        if (State is PlayState.Won or PlayState.Lost) { SwitchTo(_route, _method, true); return; }
        if (State == PlayState.Paused) { TogglePause(); return; }
        if (Quest is { } pond)
        {
            if (State == PlayState.Ready) pond.Start();
            else pond.ToggleFood();
        }
        else if (State == PlayState.Ready) Trial!.Start();
        else Trial!.UseAbility();
        Refresh();
    }

    private void KeyPressed(object? sender, KeyEventArgs e)
    {
        var key = e.Key;
        if (key is Key.Escape or Key.P or Key.R || _pilot && key == Key.Space)
        {
            e.Handled = true;
            if (!_keys.Add(key)) return;
            switch (key)
            {
                case Key.Escape: Close(); break;
                case Key.P: TogglePause(); break;
                case Key.R: SwitchTo(_route, _method, true); break;
                case Key.Space:
                    Trial!.UseAbility();
                    Refresh();
                    break;
            }
            return;
        }
        if (!_pilot || !IsDirection(key)) return;
        e.Handled = true;
        if (_keys.Add(key)) Steer();
    }

    private void KeyReleased(object? sender, KeyEventArgs e)
    {
        if (_keys.Remove(e.Key) && _pilot && IsDirection(e.Key)) Steer();
    }

    private static bool IsDirection(Key key) => key is Key.W or Key.A or Key.S or Key.D or Key.Up or Key.Down or Key.Left or Key.Right;
    private void Steer()
    {
        int Down(Key a, Key b) => _keys.Contains(a) || _keys.Contains(b) ? 1 : 0;
        Trial!.Steer(new Vector2(Down(Key.D, Key.Right) - Down(Key.A, Key.Left), Down(Key.S, Key.Down) - Down(Key.W, Key.Up)));
        Refresh();
    }

    private void Pond_Pressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(Pond).Properties.IsLeftButtonPressed) return;
        Pond.Focus();
        var target = Pond.WorldPoint(e.GetPosition(Pond));
        if (Quest is { } pond)
        {
            pond.InspectOrPlant(Pond.PickRelative(target));
            if (pond.Selected != null && pond.Method == Method.Evolve) ShowSection(false);
        }
        else
        {
            _dragging = true;
            e.Pointer.Capture(Pond);
            Trial!.SwimTo(target);
        }
        Refresh();
        e.Handled = true;
    }

    private void Pond_Moved(object? sender, PointerEventArgs e)
    {
        if (_dragging && _pilot) Trial!.SwimTo(Pond.WorldPoint(e.GetPosition(Pond)), false);
    }

    private void Pond_Released(object? sender, PointerReleasedEventArgs e)
    {
        _dragging = false;
        e.Pointer.Capture(null);
    }

    private void Warn(string? text)
    {
        Warning.Text = text;
        Warning.IsVisible = !string.IsNullOrWhiteSpace(text);
    }

    private void Traits_Click(object? sender, RoutedEventArgs e) => ShowSection(false);
    private void Habitat_Click(object? sender, RoutedEventArgs e) => ShowSection(true);
    private void Home_Click(object? sender, RoutedEventArgs e) => Close();
    private void Pause_Click(object? sender, RoutedEventArgs e) => TogglePause();
    private void Restart_Click(object? sender, RoutedEventArgs e) => SwitchTo(_route, _method, true);
    private void Action_Click(object? sender, RoutedEventArgs e) => StartOrAct();
    private void Next_Click(object? sender, RoutedEventArgs e) => SwitchTo((_route + 1) % RouteButtons.Children.Count, _method);
    private void Build_Click(object? sender, RoutedEventArgs e) => SwitchMethod(Method.Build);
    private void Evolve_Click(object? sender, RoutedEventArgs e) => SwitchMethod(Method.Evolve);
    private void Fasting_Click(object? sender, RoutedEventArgs e) => SetRule(PointRule.Fasting);
    private void Meals_Click(object? sender, RoutedEventArgs e) => SetRule(PointRule.Meals);
    private void SwitchMethod(Method method)
    {
        if (method != _method) SwitchTo((int)_strategy, method);
    }

    private void Speed_Click(object? sender, RoutedEventArgs e)
    {
        _speed = _speed == 4 ? 1 : _speed * 2;
        SpeedButton.Content = $"{_speed}×";
    }

    private void SetRule(PointRule rule)
    {
        Quest!.SetRule(rule);
        _rule = Quest.Rule;
        Refresh();
    }

    private void Isolate_Click(object? sender, RoutedEventArgs e)
    {
        Quest!.Isolate();
        Pond.ResetCamera();
        Refresh();
    }
}
