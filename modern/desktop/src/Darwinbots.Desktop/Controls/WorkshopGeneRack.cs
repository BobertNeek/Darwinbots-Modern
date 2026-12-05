using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Darwinbots.Desktop.Core;

namespace Darwinbots.Desktop.Controls;

public sealed class WorkshopGeneRack : StackPanel
{
    private readonly SettingSlider _huntProximity, _approach, _signal, _cruiseThrust, _turn;
    private readonly SettingSlider _shell, _slime, _reserve, _transfer;
    private readonly ComboBox _shot, _familyMode, _tieMode;
    private readonly CheckBox _hunt, _family, _cruise, _armor, _tie;
    private bool _restoring;

    public WorkshopGeneRack()
    {
        Spacing = 5;
        Children.Add(new TextBlock { Text = "Snap-in genes", FontWeight = FontWeight.SemiBold });
        Children.Add(new TextBlock
        {
            Text = "Equipped cards replace the preset’s swimming and feeding. Sun cells keep photosynthesis.",
            TextWrapping = TextWrapping.Wrap,
        });

        _huntProximity = Setting("HuntProximity", "Shot proximity (center eye)", 1, 32_000, 50);
        _shot = Choice("HuntShot", "Shot type", ["Energy", "Body"]);
        _approach = Setting("HuntApproach", "Approach thrust", 0, 60, 30);
        _hunt = AddCard("Hunt", "Hunt What You See",
            Field("Shot proximity (center eye)", _huntProximity),
            Field("Shot type", _shot),
            Field("Approach thrust", _approach));

        _familyMode = Choice("FamilyMode", "Recognition method", ["Eye usage", "Signal code"]);
        _signal = Setting("FamilySignal", "Family signal code", 1, 32_000, 1897);
        _signal.IsEnabled = false;
        _familyMode.SelectionChanged += (_, _) => _signal.IsEnabled = _familyMode.SelectedIndex == 1;
        _family = AddCard("Family", "Don’t Eat Family",
            Field("Recognition method", _familyMode),
            Field("Family signal code", _signal));

        _cruiseThrust = Setting("CruiseThrust", "Cruising thrust", 0, 60, 20);
        _turn = Setting("CruiseTurn", "Turn strength", 1, 140, 35);
        _cruise = AddCard("Cruise", "Cruising and Peripheral Tracking",
            Field("Cruising thrust", _cruiseThrust),
            Field("Turn strength", _turn));

        _shell = Setting("ArmorShell", "Shell target", 0, 3_000, 250);
        _slime = Setting("ArmorSlime", "Slime target", 0, 3_000, 100);
        _reserve = Setting("ArmorReserve", "Energy reserve", 100, 24_000, 3000);
        _armor = AddCard("Armor", "Armor and Slime",
            Field("Shell target", _shell),
            Field("Slime target", _slime),
            Field("Energy reserve", _reserve));

        _tieMode = Choice("TieMode", "Energy transfer", ["Drain", "Share"]);
        _transfer = Setting("TieTransfer", "Energy per tick", 1, 1_000, 100);
        _tie = AddCard("Tie", "Tie-Leech or Multibot",
            Field("Energy transfer", _tieMode),
            Field("Energy per tick", _transfer),
            new TextBlock { Text = "Ties use eye usage for family recognition when the family card is off.", TextWrapping = TextWrapping.Wrap });
    }

    internal event EventHandler? RecipeChanged;

    internal WorkshopGeneRackRecipe Read() => new(
        _hunt.IsChecked == true ? new(Read(_huntProximity), Read(_approach), (WorkshopShot)_shot.SelectedIndex) : null,
        _family.IsChecked == true ? new(_familyMode.SelectedIndex == 1 ? Read(_signal) : null) : null,
        _cruise.IsChecked == true ? new(Read(_cruiseThrust), Read(_turn)) : null,
        _armor.IsChecked == true ? new(Read(_shell), Read(_slime), Read(_reserve)) : null,
        _tie.IsChecked == true ? new(Read(_transfer), (WorkshopTieMode)_tieMode.SelectedIndex) : null);

    internal void Restore(WorkshopGeneRackRecipe? rack)
    {
        _restoring = true;
        try
        {
            _hunt.IsChecked = rack?.Hunt is not null;
            _huntProximity.Value = rack?.Hunt?.ShotProximity ?? 50;
            _approach.Value = rack?.Hunt?.ApproachThrust ?? 30;
            _shot.SelectedIndex = (int)(rack?.Hunt?.Shot ?? WorkshopShot.Energy);
            _family.IsChecked = rack?.Family is not null;
            _familyMode.SelectedIndex = rack?.Family?.SignalCode is null ? 0 : 1;
            _signal.Value = rack?.Family?.SignalCode ?? 1897;
            _cruise.IsChecked = rack?.Cruise is not null;
            _cruiseThrust.Value = rack?.Cruise?.Thrust ?? 20;
            _turn.Value = rack?.Cruise?.TurnStrength ?? 35;
            _armor.IsChecked = rack?.Armor is not null;
            _shell.Value = rack?.Armor?.ShellTarget ?? 250;
            _slime.Value = rack?.Armor?.SlimeTarget ?? 100;
            _reserve.Value = rack?.Armor?.EnergyReserve ?? 3000;
            _tie.IsChecked = rack?.Tie is not null;
            _tieMode.SelectedIndex = (int)(rack?.Tie?.Mode ?? WorkshopTieMode.Drain);
            _transfer.Value = rack?.Tie?.EnergyPerTick ?? 100;
        }
        finally { _restoring = false; }
    }

    private CheckBox AddCard(string key, string title, params Control[] fields)
    {
        var include = new CheckBox { Name = key + "Include", Content = "Include", IsChecked = false };
        var arrow = new TextBlock { Text = "▸", VerticalAlignment = VerticalAlignment.Center };
        var heading = new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap };
        var caption = new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 6, Children = { arrow, heading } };
        Grid.SetColumn(heading, 1);
        var expand = new ToggleButton
        {
            Name = key + "Details",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Content = caption,
        };
        expand.Classes.Add("rackDisclosure");
        AutomationProperties.SetName(include, $"Include {title}");
        AutomationProperties.SetName(expand, $"{title} settings");

        var fieldsPanel = new StackPanel { Spacing = 7, IsVisible = false, IsEnabled = false, Margin = new Thickness(2, 3, 2, 4) };
        foreach (var field in fields) fieldsPanel.Children.Add(field);
        expand.IsCheckedChanged += (_, _) =>
        {
            fieldsPanel.IsVisible = expand.IsChecked == true;
            arrow.Text = fieldsPanel.IsVisible ? "▾" : "▸";
        };
        include.IsCheckedChanged += (_, _) =>
        {
            fieldsPanel.IsEnabled = include.IsChecked == true;
            Changed();
        };

        var header = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 8, Children = { expand, include } };
        Grid.SetColumn(include, 1);
        var body = new StackPanel { Spacing = 5, Children = { header, fieldsPanel } };
        var border = new Border { Child = body, Padding = new Thickness(6), CornerRadius = new CornerRadius(5) };
        border.Classes.Add("panel");
        Children.Add(border);
        return include;
    }

    private SettingSlider Setting(string name, string label, int min, int max, int value)
    {
        var setting = new SettingSlider
        {
            Name = name, Minimum = min, Maximum = max, Increment = 1, WholeNumbers = true,
            Value = value, FormatString = "N0", HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        AutomationProperties.SetName(setting, label);
        setting.ValueChanged += (_, _) => Changed();
        return setting;
    }

    private ComboBox Choice(string name, string label, string[] values)
    {
        var choice = new ComboBox { Name = name, ItemsSource = values, SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(choice, label);
        choice.SelectionChanged += (_, _) => Changed();
        return choice;
    }

    private static Control Field(string label, Control setting) =>
        new StackPanel { Spacing = 2, Children = { new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap }, setting } };

    private void Changed()
    {
        if (!_restoring) RecipeChanged?.Invoke(this, EventArgs.Empty);
    }

    private static int Read(SettingSlider setting) => (int)(setting.Value ?? setting.Minimum);
}
