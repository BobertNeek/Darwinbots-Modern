using Avalonia.Controls;
using Darwinbots.Desktop.Survival;

namespace Darwinbots.Desktop.Views;

public sealed partial class SurvivalWindow
{
    private static void Mark(Button item, bool current) => item.Classes.Set("selected", current);

    private void Refresh()
    {
        if (State == PlayState.Running && !_timer.IsEnabled)
        {
            _clock.Restart();
            _timer.Start();
        }
        else if (State != PlayState.Running) _timer.Stop();

        for (var i = 0; i < _routes.Count; i++)
        {
            Mark(_routes[i], i == _route);
            var rule = _quests.GetValueOrDefault(((Strategy)i, _method))?.Rule ?? _rule;
            var key = _pilot ? $"pilot/{(CellRole)i}" : SurvivalJournal.Key((Strategy)i, _method, rule);
            if (_routes[i].Content is StackPanel panel)
                panel.Children[^1].IsVisible = _journal.Best(key) > 0 && Width >= 980;
        }
        PauseButton.IsEnabled = State is PlayState.Running or PlayState.Paused;
        PauseButton.Content = State == PlayState.Paused ? "Resume" : "Pause";
        Verdict.IsVisible = State is PlayState.Won or PlayState.Lost;
        VerdictTitle.Text = State == PlayState.Won ? (_pilot ? "Trial complete" : "Quest complete")
                                                  : (_pilot ? "Trial over" : "Family extinct");
        NextButton.Content = _pilot ? "Next role" : "Next quest";
        if (State == PlayState.Lost) NextButton.Content = "Try another";
        var best = _journal.Best(RecordKey);
        Record.IsVisible = best > 0;
        Record.Text = _pilot ? $"Best   {best / 1000.0:0.0} s" : $"Best   {best:N0} cycles";
        if (Quest is { } pond) UpdateQuest(pond);
        else UpdateTrial(Trial!);
        Pond.InvalidateVisual();
    }

    private void UpdateQuest(EvolutionPond pond)
    {
        var goal = pond.Current;
        var build = pond.Method == Method.Build;
        var ready = State == PlayState.Ready;
        var fasting = pond.Rule == PointRule.Fasting;
        var selected = pond.Selected;
        var hallmark = SurvivalGenes.Parts[(int)pond.Signature].Name;
        Mark(BuildButton, build);
        Mark(EvolveButton, !build);
        Mark(FastingButton, fasting);
        Mark(MealsButton, !fasting);
        RuleStrip.IsVisible = build && ready;
        StageCounter.Text = $"{(State == PlayState.Paused ? "Paused" : "Step")} {pond.Stage + 1} / {EvolutionPond.Stages}";
        GoalTitle.Text = goal.Title;
        GoalHint.Text = ready ? build
            ? $"Try {hallmark.ToLowerInvariant()} first. Spend points now or as the family grows. Refunds end at release."
            : $"Let daughters vary. Gold rings mark cells with {hallmark.ToLowerInvariant()}. Change the habitat to favor them."
            : goal.Hint;
        GoalReadout.Text = $"{goal.Value:N0} / {goal.Target:N0} {goal.Unit}";
        GoalBar.Value = Math.Min(100, goal.Value * 100.0 / goal.Target);
        StatFirst.Text = $"Population   {pond.Family.Count}";
        StatSecond.Text = $"Generation   {pond.Generations}";
        var average = pond.Family.Count == 0 ? 0 : pond.Family.Sum(c => c.Bot.Energy) / pond.Family.Count;
        var low = pond.Family.Count(c => c.Bot.Energy < 1100);
        StatThird.Text = selected == null ? $"Avg. energy   {average:N0}" : $"Energy   {selected.Bot.Energy:N0}";
        StatThird.Foreground = (selected?.Bot.Energy ?? average) < 1100 ? LowEnergy : Normal;
        WaterHint.Text = selected is { } cell
            ? $"Cell {cell.Bot.UniqueId}   ·   Generation {cell.Generation}   ·   Age {cell.Bot.Age}   ·   Body {cell.Bot.Body:N0}   ·   Shell {cell.Bot.Shell}"
            : pond.Withhold && low > 0
                ? $"Food withheld   ·   Low energy in {low} of {pond.Family.Count} cells. Resume feeding to protect them."
                : $"Cycle {pond.Cycle:N0}   ·   Meals {pond.Meals:N0}   ·   Click a cell to inspect it or open water to move the bloom.";
        WaterHint.Foreground = pond.Withhold && low > 0 && selected == null ? LowEnergy : Normal;
        if (selected == null && pond.Milestones.Count > 0 && !pond.Finished &&
            pond.Cycle - pond.Milestones[^1].Cycle < 65 && !(pond.Withhold && low > 0))
        {
            var mark = pond.Milestones[^1];
            WaterHint.Text = $"Step {pond.Stage} complete   ·   {mark.Outcome}   ·   Cycle {mark.Cycle:N0}";
            WaterHint.Foreground = Highlight;
        }
        TraitsTitle.Text = build ? "Inherited traits" : selected == null ? "Trait carriers" : $"Cell {selected.Bot.UniqueId}";
        Credits.Text = build ? $"{pond.Points} pts" : $"{pond.Variants} changes";
        Rules.Text = build
            ? fasting
                ? ready ? "+1 per 100 cycles without food" : $"Fasting   {pond.FastProgress} / 100 cycles to +1 point"
                : "+1 point per meal in the family"
            : selected == null ? "Traits vary at birth. Gold marks the target trait. Select a cell to inspect its genes."
                : "Level out of three. Keep just this cell to breed from it alone.";
        foreach (var row in _parts)
        {
            var trait = row.Part;
            var rank = build ? pond.Design[trait] : selected?.Genes[trait] ?? pond.Carriers(trait);
            row.Rank.Text = build ? rank.ToString() : $"{rank} / {(selected == null ? pond.Family.Count : SurvivalGenes.Maximum)}";
            row.Minus.IsVisible = row.Plus.IsVisible = build;
            row.Minus.IsEnabled = pond.CanChange(trait, -1);
            row.Plus.IsEnabled = pond.CanChange(trait, 1);
            row.Cost.IsVisible = build;
            row.Cost.Text = rank == SurvivalGenes.Maximum ? "Max level" :
                trait == Trait.Sharing && pond.Design.Ties == 0 ? "Needs ties" :
                $"{pond.Design.Price(trait)} pts";
            row.Box.BorderBrush = trait == pond.Signature ? Highlight : Standard;
        }
        IsolateButton.IsVisible = !build && selected != null && pond.Family.Count > 1 && !pond.Finished;
        Wave.Text = pond.Stage == 2 && pond.Habitat == pond.Challenge ? $"Test in {pond.NextTest}" : $"Wave in {pond.NextPulse}";
        for (var i = 0; i < _habitats.Count; i++) Mark(_habitats[i], (Habitat)i == pond.Habitat);
        Habitats.IsEnabled = !pond.Finished;
        HabitatHint.Text = EvolutionPond.Habitats[(int)pond.Habitat].Effect;
        ActionButton.Content = State switch
        {
            PlayState.Ready => "Release founder",
            PlayState.Won or PlayState.Lost => "New attempt",
            PlayState.Paused => "Resume",
            _ => pond.Withhold ? "Resume feeding" : "Withhold food"
        };
        if (pond.Finished)
        {
            WaterHint.Foreground = Normal;
            WaterHint.Text = $"Cycle {pond.Cycle:N0}   ·   {pond.Births} births   ·   {pond.Meals} meals   ·   {pond.Generations} generations";
            Wave.Text = "Run ended";
            Rules.Text = build ? $"{(fasting ? "Fasting" : "Meals")}   ·   {pond.Design.Cost} points spent" :
                $"The family produced {pond.Variants} new variations.";
            VerdictDetail.Text = State == PlayState.Won
                ? $"{pond.Cycle:N0} cycles   ·   {pond.Births} births   ·   {pond.Meals} meals\n" +
                  string.Join("\n", pond.Milestones.Select(m => $"{m.Cycle:N0}   ·   {m.Outcome}"))
                : $"Reached step {pond.Stage + 1} in {pond.Cycle:N0} cycles. " +
                  (pond.Withhold ? "Resume feeding earlier next time." : "Try sheltered water while your family grows.");
        }
    }

    private static readonly Avalonia.Media.IBrush Highlight = Tint("#76CB9D");
    private static readonly Avalonia.Media.IBrush Standard = Tint("#305951");
    private static readonly Avalonia.Media.IBrush LowEnergy = Tint("#FFA287");
    private static readonly Avalonia.Media.IBrush Normal = Tint("#D6EEE1");

    private void UpdateTrial(CellTrial t)
    {
        var spec = t.Spec;
        var paused = State == PlayState.Paused;
        StageCounter.Text = paused ? "Paused" : $"Role {_route + 1} / {TrialSpec.All.Length}";
        GoalTitle.Text = spec.Goal;
        GoalHint.IsVisible = false;
        GoalReadout.Text = t.Readout;
        GoalBar.Value = Math.Min(100, 100d * t.Progress / spec.Target);
        RoleTitle.Text = spec.Name;
        RoleHint.Text = spec.Hint;
        StatFirst.Text = $"Energy   {(int)t.Energy}";
        StatSecond.Text = $"{t.Seconds:0.0} s";
        StatThird.Text = t.Role switch
        {
            CellRole.SunCell => t.Night ? "Night" : "Daylight",
            CellRole.Partners => $"Gold   {(int)t.PartnerEnergy}",
            CellRole.FilterFeeder => t.Filtering ? "Filtering" : "Closed",
            CellRole.Parasite => t.Host == null ? "Free" : "Attached",
            _ => $"{spec.Ability}   {(t.Cooldown > 0 ? $"{t.Cooldown:0.0} s" : t.CanAct ? "ready" : "–")}"
        };
        Reserve.Text = $"Energy   {(int)t.Energy} / 100";
        ReserveBar.Value = t.Energy;
        var name = t.Sleeping ? "Wake" : spec.Ability;
        PowerHint.Text = t.Cooldown > 0 ? $"{name} ready in {t.Cooldown:0.0} s" : t.CanAct
            ? $"Space   ·   {name}" : t.Role switch
            {
                CellRole.Parasite => "Latch onto a host to use Release.",
                CellRole.SunCell => "Sleep is available at night.",
                CellRole.Partners => "Both partners have about the same energy.",
                CellRole.Colony when t.Links.Count == 3 => "All four cells are linked.",
                _ => "Too little energy for this ability."
            };
        WaterHint.Text = t.Role switch
        {
            CellRole.Colony => "The blue current pushes left. Get every cell past the green line.",
            CellRole.FilterFeeder => "Your filter opens when you stop. Follow the pale band of food.",
            CellRole.Parasite => "Move away or press Space when the host’s ring turns gold.",
            CellRole.Partners => "Keep the gold cell inside the moving circle of sunlight.",
            _ => "The mint ring marks your cell. Click a destination or hold a direction to swim."
        };
        ActionButton.Content = State switch
        {
            PlayState.Ready => "Start swimming",
            PlayState.Paused => "Resume",
            PlayState.Won or PlayState.Lost => "Play again",
            _ => t.Cooldown > 0 ? $"{name}   ·   {t.Cooldown:0.0} s" : name
        };
        ActionButton.IsEnabled = State != PlayState.Running || t.CanAct;
        VerdictDetail.Text = t.Result;
    }
}
