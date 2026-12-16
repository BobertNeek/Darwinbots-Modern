using Avalonia;
using Avalonia.Interactivity;
using Darwinbots.Desktop.Controls;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.Services;

namespace Darwinbots.Desktop.Views;

public sealed partial class MainWindow
{
    private enum Lesson { Inspect, Feed, Mutate, Habitat, Design, Grow, Extinct, Bloom, Complete }
    private Lesson _lesson;
    private bool _showGuide;
    private uint _strain;
    private string _strainName = "";
    private int _population = -1;
    private int _peak;
    private const int EstablishGoal = 4;
    private const int SpreadGoal = 8;
    private const ulong SurvivalGoal = 120;
    private ulong _established;
    private ulong _survived;
    private ulong _releaseTick;

    private void BeginFieldGuide()
    {
        if (InMission) return;
        if (_lesson == Lesson.Complete && !_showGuide) _lesson = Lesson.Inspect;
        _showGuide = true;
        Hud.ShowLab(false);
        Hud.ShowGuidePanel(true);
        if (_lesson == Lesson.Inspect) SetDishTool(DishToolMode.None);
        DrawLesson();
    }

    private void DismissFieldGuide()
    {
        _showGuide = false;
        Viewport.MarkedFamily = null;
        Hud.ShowGuidePanel(false);
    }

    private void GuideSelected(OrganismSnapshot cell)
    {
        if (_showGuide && _lesson == Lesson.Inspect && !cell.IsHidden) AdvanceLesson(Lesson.Feed);
    }

    private void GuideApplied(DishToolMode tool)
    {
        if (!_showGuide) return;
        var next = (_lesson, tool) switch
        {
            (Lesson.Feed, DishToolMode.NutrientDropper) => Lesson.Mutate,
            (Lesson.Mutate, DishToolMode.MutagenBrush) => Lesson.Habitat,
            (Lesson.Habitat, DishToolMode.Habitat) => Lesson.Design,
            _ => _lesson,
        };
        if (next == _lesson) return;
        // A completed lesson releases its brush so the next click cannot accidentally repeat it.
        if (Viewport.ActiveDishTool == tool) SetDishTool(DishToolMode.None);
        AdvanceLesson(next);
    }

    private void GuideReleased(OrganismSnapshot founder)
    {
        if (!_showGuide || _session is not { } session || InMission) return;
        var snapshot = session.LatestSnapshot;
        if (founder.Species >= snapshot.Species.Count) return;
        _strain = founder.Species;
        _strainName = snapshot.Species[(int)_strain].Name;
        _population = _peak = 1;
        _established = _survived = 0;
        _releaseTick = snapshot.Tick;
        AdvanceLesson(Lesson.Grow);
        FollowEvolutionCell(new(founder.Slot, founder.Generation), $"Following {_strainName}");
    }

    private void UpdateFieldGuide(EngineSnapshot snapshot)
    {
        if (_lesson is not (Lesson.Grow or Lesson.Bloom) || snapshot.CampaignProgress is not null || snapshot.Tick < _releaseTick) return;
        if (_strain >= snapshot.Species.Count || snapshot.Species[(int)_strain].Name != _strainName)
        {
            AdvanceLesson(Lesson.Design);
            return;
        }
        var alive = 0;
        foreach (var cell in snapshot.Organisms)
            if (cell.Exists && !cell.IsCorpse && !cell.IsHidden && cell.Species == _strain) alive++;
        if (alive == _population && _lesson != Lesson.Bloom) return;
        _population = alive;
        _peak = Math.Max(_peak, alive);
        if (alive == 0)
        {
            AdvanceLesson(Lesson.Extinct);
            return;
        }
        if (_lesson == Lesson.Grow && alive >= EstablishGoal)
        {
            _established = snapshot.Tick;
            AdvanceLesson(Lesson.Bloom);
        }
        if (_lesson == Lesson.Bloom)
        {
            _survived = snapshot.Tick - Math.Min(snapshot.Tick, _established);
            if (alive >= SpreadGoal || _survived >= SurvivalGoal)
            {
                Journal.MarkBloomed();
                AdvanceLesson(Lesson.Complete);
                return;
            }
        }
        DrawLesson();
    }

    private void AdvanceLesson(Lesson lesson)
    {
        _lesson = lesson;
        if (!_showGuide) return;
        if (lesson == Lesson.Complete)
        {
            BioLabAudioEngine.Shared.PlaySfx(BioLabSfxKind.Birth);
            Hud.Notify(Journal.Error ?? "First Bloom complete!");
        }
        else if (lesson == Lesson.Bloom)
        {
            BioLabAudioEngine.Shared.PlaySfx(BioLabSfxKind.Birth);
            Hud.Notify($"{_strainName} bloomed!  ·  {_peak} living cells");
        }
        DrawLesson();
    }

    private void DrawLesson()
    {
        if (!_showGuide) return;
        Viewport.MarkedFamily = _lesson is Lesson.Grow or Lesson.Bloom ? _strain : null;
        var (title, hint, action) = _lesson switch
        {
            Lesson.Inspect => ("Meet the locals", "Click a cell to see how it lives. Scroll to zoom in.", ""),
            Lesson.Feed => ("Feeding time", "Drop food in front of a swimmer. Watch for a shot as it takes a bite.", "Feed"),
            Lesson.Mutate => ("Change a strain", "Brush a cluster of cells. Their new DNA can pass to offspring.", "Mutate"),
            Lesson.Habitat => ("Shape the current", "Place a habitat in open water. A warm vent helps a new family get started.", "Habitat"),
            Lesson.Design => ("Start a family", "Build a sun cell. Give it enough energy to split twice and watch the daughters turn.", "Build a cell"),
            Lesson.Grow => ($"{_strainName}  ·  {_population}/{EstablishGoal}", "Grow four cells with gold markers. Place a vent under plants or feed hunters.", "Find family"),
            Lesson.Extinct => ("Last of its kind", $"{_strainName} peaked at {_peak}. Try an earlier split or give the next founder a tail.", "Try a new design"),
            Lesson.Bloom => ("Family established",
                $"Grow to {SpreadGoal} cells or survive {SurvivalGoal - _survived} more cycles. Use a barrier to divert grazers.  ·  {_population} alive", "Find family"),
            Lesson.Complete => ("First Bloom complete",
                _peak >= SpreadGoal ? $"{_strainName} spread to {_peak} cells. Keep experimenting or take on a mission."
                    : $"{_strainName} survived {SurvivalGoal} cycles. Leave it growing or try a mission.", "Explore missions"),
            _ => throw new InvalidOperationException(),
        };
        Hud.GuideStage.Text = _lesson < Lesson.Grow ? $"FIRST BLOOM    {1 + (int)_lesson} / 5" : "FAMILY CHALLENGE";
        Hud.GuideTitle.Text = title;
        Hud.GuideHint.Text = hint;
        Hud.GuideAction.Content = action;
        Hud.GuideAction.IsVisible = action.Length > 0;
        Hud.GuideProgress.Maximum = 1;
        Hud.GuideProgress.Value = _lesson switch
        {
            Lesson.Grow => (double)_population / EstablishGoal,
            Lesson.Bloom => Math.Max((double)_population / SpreadGoal, (double)_survived / SurvivalGoal),
            Lesson.Complete => 1,
            Lesson.Extinct => 0,
            _ => ((int)_lesson + .5) / 5,
        };
    }

    private void GuideAction()
    {
        switch (_lesson)
        {
            case Lesson.Feed: SetDishTool(DishToolMode.NutrientDropper); break;
            case Lesson.Mutate: SetDishTool(DishToolMode.MutagenBrush); break;
            case Lesson.Habitat: SetDishTool(DishToolMode.Habitat); break;
            case Lesson.Design:
            case Lesson.Extinct:
                BuildFounder_Click(this, new RoutedEventArgs());
                break;
            case Lesson.Grow:
            case Lesson.Bloom:
                if (_session?.LatestSnapshot.Organisms.FirstOrDefault(cell =>
                    cell.Exists && !cell.IsCorpse && !cell.IsHidden && cell.Species == _strain) is { } member)
                {
                    SetDishTool(DishToolMode.None);
                    FollowEvolutionCell(new(member.Slot, member.Generation), $"Following {_strainName}");
                    PresentSelection();
                }
                break;
            case Lesson.Complete:
                Campaign_Click(this, new RoutedEventArgs());
                break;
        }
    }
}
