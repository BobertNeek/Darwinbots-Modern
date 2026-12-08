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
    private readonly SettingSlider _flagCount, _flagAngle, _flagSpread, _flagBeat;
    private readonly SettingSlider _fleeThrust, _fleeTurn;
    private readonly SettingSlider _bodyStoreAbove, _bodyBurnBelow, _bodyTransfer;
    private readonly SettingSlider _poisonTarget, _venomTarget, _toxinReserve;
    private readonly SettingSlider _wasteThreshold;
    private readonly SettingSlider _solarTarget, _solarRate;
    private readonly SettingSlider _virusGeneSlot, _virusProximity;

    private readonly ComboBox _shot, _familyMode, _tieMode, _flagPreset, _fleeTrigger;
    private readonly CheckBox _hunt, _family, _cruise, _armor, _tie;
    private readonly CheckBox _flagella, _flee, _bodyStore, _venomPoison, _fireVenom, _wasteFlush, _solar, _virus;
    private bool _restoring;
    private bool _updatingFlagPreset;

    public WorkshopGeneRack()
    {
        Spacing = 6;
        Children.Add(new TextBlock { Text = "Snap-in genes", FontSize = 15, FontWeight = FontWeight.SemiBold });
        Children.Add(new TextBlock
        {
            Text = "Mix and match plain-English biological genes. Organelle genes (like Flagella) enhance any preset; movement and hunting cards replace the preset's basic swimming and feeding.",
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12,
            Opacity = 0.85,
        });

        // ── PROPULSION & MOVEMENT ──────────────────────────────────────────────
        AddSectionHeader("PROPULSION & MOVEMENT");

        _flagPreset = Choice("FlagellaPreset", "Flagella layout preset",
        [
            "Rear Propulsion Tail (Fast forward)",
            "3-Tail Rear Tuft (High-speed sprint)",
            "Twin Side Stabilizers (Agile turning & strafe)",
            "Offset Corkscrew Rudder (Curved spiral search)",
            "Dual-Pole Front & Rear (Forward + reverse)",
            "6-Tail Full Ring (All-terrain current grip)",
            "Custom placement & beat",
        ]);
        _flagCount = Setting("FlagellaCount", "Flagella count", 1, 6, 1);
        _flagAngle = Setting("FlagellaAngle", "Mount angle (0 = rear, ±314 = flanks, 628 = front)", -628, 628, 0);
        _flagSpread = Setting("FlagellaSpread", "Fan spread between tails", 0, 628, 0);
        _flagBeat = Setting("FlagellaBeat", "Autonomous beat thrust (0 = assist swim genes only)", 0, 50, 0);
        _flagPreset.SelectionChanged += (_, _) =>
        {
            if (_restoring || _updatingFlagPreset) return;
            var preset = (WorkshopFlagellaPreset)Math.Max(0, _flagPreset.SelectedIndex);
            if (preset == WorkshopFlagellaPreset.Custom) return;
            _updatingFlagPreset = true;
            try
            {
                var (count, angle, spread, beat) = FlagellaPropulsionGene.PresetValues(preset);
                _flagCount.Value = count;
                _flagAngle.Value = angle;
                _flagSpread.Value = spread;
                _flagBeat.Value = beat;
            }
            finally { _updatingFlagPreset = false; }
            Changed();
        };
        _flagella = AddCard(
            "Flagella",
            "Grow & Position Flagella (Propulsion & Steering)",
            "Grows real physical tails on the cell membrane. Rear tails boost forward speed; side mounts add turning torque and strafing; works with all swimming genes.",
            Field("Placement preset", _flagPreset),
            Field("Number of flagella (1–6)", _flagCount),
            Field("Mount position (0 = rear tail, +314 = right flank, -314 = left flank, 628 = front)", _flagAngle),
            Field("Fan spread between multiple tails (0–628)", _flagSpread),
            Field("Continuous auto-beat strength (0 = boost existing swim genes only)", _flagBeat));

        _cruiseThrust = Setting("CruiseThrust", "Cruising thrust", 0, 60, 20);
        _turn = Setting("CruiseTurn", "Turn strength", 1, 140, 35);
        _cruise = AddCard(
            "Cruise",
            "Explore Open Water & Turn Toward Motion",
            "Swims forward through open water and steers smoothly toward cells spotted in the left or right peripheral eyes.",
            Field("Forward cruising speed", _cruiseThrust),
            Field("Turning responsiveness", _turn));

        _fleeTrigger = Choice("FleeTrigger", "Escape trigger",
        [
            "When hit or taking damage",
            "When seeing a larger cell ahead",
            "Both (hit or larger predator ahead)",
        ]);
        _fleeTrigger.SelectedIndex = 2;
        _fleeThrust = Setting("FleeThrust", "Escape burst thrust", 5, 60, 40);
        _fleeTurn = Setting("FleeTurn", "Turn-away angle", 60, 628, 314);
        _flee = AddCard(
            "Flee",
            "Flee From Danger & Larger Predators",
            "Quickly turns away and bursts forward when bitten or confronted by a bigger organism.",
            Field("When to flee", _fleeTrigger),
            Field("Escape sprint thrust", _fleeThrust),
            Field("Turn-away angle (314 = 90°, 628 = 180°)", _fleeTurn));

        // ── FEEDING & HUNTING ──────────────────────────────────────────────────
        AddSectionHeader("FEEDING & HUNTING");

        _huntProximity = Setting("HuntProximity", "Shot proximity (center eye)", 1, 32_000, 50);
        _shot = Choice("HuntShot", "Feeding shot type", ["Energy drain (-1)", "Body bite (-6)"]);
        _approach = Setting("HuntApproach", "Approach thrust", 0, 60, 30);
        _hunt = AddCard(
            "Hunt",
            "Chase & Attack Nearby Prey",
            "Locks onto a cell in the center eye, matches its velocity, closes in, and fires feeding shots at close range.",
            Field("Attack distance (higher = closer)", _huntProximity),
            Field("Feeding shot type", _shot),
            Field("Chase approach thrust", _approach));

        _tieMode = Choice("TieMode", "Bio-tie behavior", ["Drain energy from prey", "Share energy with family"]);
        _transfer = Setting("TieTransfer", "Energy per tick", 1, 1_000, 100);
        _tie = AddCard(
            "Tie",
            "Form Bio-Ties (Drain Prey or Share Energy)",
            "Latches onto nearby cells with a living tether to siphon food from prey or link into a cooperative multibot.",
            Field("Tether behavior", _tieMode),
            Field("Energy transferred per tick", _transfer),
            new TextBlock
            {
                Text = "Tip: Ties automatically use eye-count family checks if the Kin Recognition card is turned off.",
                TextWrapping = TextWrapping.Wrap,
                FontSize = 11,
                Opacity = 0.8,
            });

        _solarTarget = Setting("SolarTarget", "Target chloroplasts", 50, 3_200, 600);
        _solarRate = Setting("SolarRate", "Chloroplast growth rate", 10, 320, 120);
        _solar = AddCard(
            "Solar",
            "Solar Chloroplast Harvester (Photosynthesis)",
            "Grows green chloroplasts to generate passive solar energy—turns any swimmer or hunter into a hybrid mixotroph.",
            Field("Target chloroplast amount", _solarTarget),
            Field("Synthesis rate per tick", _solarRate));

        // ── DEFENSE & SURVIVAL ─────────────────────────────────────────────────
        AddSectionHeader("DEFENSE & SURVIVAL");

        _shell = Setting("ArmorShell", "Shell armor target", 0, 3_000, 250);
        _slime = Setting("ArmorSlime", "Slime coat target", 0, 3_000, 100);
        _reserve = Setting("ArmorReserve", "Minimum energy reserve", 100, 24_000, 3000);
        _armor = AddCard(
            "Armor",
            "Grow Protective Shell & Slime Coat",
            "Builds hard chitin shell plates against feeding shots and a slippery slime capsule that blocks ties and viruses.",
            Field("Target shell armor", _shell),
            Field("Target slime coat", _slime),
            Field("Only build when energy is above", _reserve));

        _poisonTarget = Setting("PoisonTarget", "Defensive poison reserve", 0, 3_000, 250);
        _venomTarget = Setting("VenomTarget", "Offensive venom reserve", 0, 3_000, 150);
        _toxinReserve = Setting("ToxinReserve", "Minimum energy reserve", 200, 24_000, 3_500);
        _fireVenom = new CheckBox
        {
            Name = "FireVenomToggle",
            Content = "Fire paralyzing venom darts at close strangers",
            IsChecked = true,
        };
        _fireVenom.IsCheckedChanged += (_, _) => Changed();
        _venomPoison = AddCard(
            "VenomPoison",
            "Toxic Venom & Poison Counterattack",
            "Stores poison that retaliates when bitten, and synthesizes venom darts to disorient nearby attackers.",
            Field("Defensive poison target", _poisonTarget),
            Field("Offensive venom target", _venomTarget),
            Field("Only synthesize when energy is above", _toxinReserve),
            _fireVenom);

        _bodyStoreAbove = Setting("BodyStoreAbove", "Store body above energy", 500, 28_000, 6_000);
        _bodyBurnBelow = Setting("BodyBurnBelow", "Burn body below energy", 100, 20_000, 2_000);
        _bodyTransfer = Setting("BodyTransfer", "Conversion rate per tick", 10, 500, 80);
        _bodyStore = AddCard(
            "BodyStore",
            "Store Fat Body & Emergency Energy Buffer",
            "Banks excess energy into durable body mass during feast times, then burns it back into energy if starving.",
            Field("Store energy into body when above", _bodyStoreAbove),
            Field("Burn body back into energy when below", _bodyBurnBelow),
            Field("Conversion speed per tick", _bodyTransfer));

        _wasteThreshold = Setting("WasteThreshold", "Flush waste above", 20, 390, 150);
        _wasteFlush = AddCard(
            "WasteFlush",
            "Flush Metabolic Waste (Prevent Alzheimer's)",
            "Expels accumulated toxic waste before it passes 400 and begins randomly corrupting the cell's memory.",
            Field("Flush waste when level exceeds", _wasteThreshold));

        // ── COLONY & GENETICS ──────────────────────────────────────────────────
        AddSectionHeader("COLONY & GENETICS");

        _familyMode = Choice("FamilyMode", "Kin recognition method", ["Shared eye gene count", "Secret colony signal code"]);
        _signal = Setting("FamilySignal", "Colony signal code", 1, 32_000, 1897);
        _signal.IsEnabled = false;
        _familyMode.SelectionChanged += (_, _) => _signal.IsEnabled = _familyMode.SelectedIndex == 1;
        _family = AddCard(
            "Family",
            "Recognize & Protect Kin (Don't Eat Family)",
            "Stops your species from attacking its own children by checking eye genes or broadcasting a private colony ID.",
            Field("Recognition method", _familyMode),
            Field("Colony signal number", _signal));

        _virusGeneSlot = Setting("VirusGeneSlot", "Gene number to package", 1, 12, 1);
        _virusProximity = Setting("VirusProximity", "Injection distance (center eye)", 5, 200, 45);
        _virus = AddCard(
            "Virus",
            "Viral Payload Injector (Spread Genetic Code)",
            "Copies one of your genes into a viral packet and shoots it into passing strangers to infect their genome.",
            Field("Gene slot to copy (1 = first gene)", _virusGeneSlot),
            Field("Fire distance (higher = closer)", _virusProximity));
    }

    internal event EventHandler? RecipeChanged;

    internal WorkshopGeneRackRecipe Read() => new(
        Hunt: _hunt.IsChecked == true ? new(Read(_huntProximity), Read(_approach), (WorkshopShot)_shot.SelectedIndex) : null,
        Family: _family.IsChecked == true ? new(_familyMode.SelectedIndex == 1 ? Read(_signal) : null) : null,
        Cruise: _cruise.IsChecked == true ? new(Read(_cruiseThrust), Read(_turn)) : null,
        Armor: _armor.IsChecked == true ? new(Read(_shell), Read(_slime), Read(_reserve)) : null,
        Tie: _tie.IsChecked == true ? new(Read(_transfer), (WorkshopTieMode)_tieMode.SelectedIndex) : null,
        Flagella: _flagella.IsChecked == true
            ? new(Read(_flagCount), Read(_flagAngle), Read(_flagSpread), Read(_flagBeat), (WorkshopFlagellaPreset)Math.Max(0, _flagPreset.SelectedIndex))
            : null,
        Flee: _flee.IsChecked == true ? new(Read(_fleeThrust), Read(_fleeTurn), (WorkshopFleeTrigger)Math.Max(0, _fleeTrigger.SelectedIndex)) : null,
        BodyStore: _bodyStore.IsChecked == true ? new(Read(_bodyStoreAbove), Read(_bodyBurnBelow), Read(_bodyTransfer)) : null,
        VenomPoison: _venomPoison.IsChecked == true ? new(Read(_poisonTarget), Read(_venomTarget), Read(_toxinReserve), _fireVenom.IsChecked == true) : null,
        WasteFlush: _wasteFlush.IsChecked == true ? new(Read(_wasteThreshold)) : null,
        Solar: _solar.IsChecked == true ? new(Read(_solarTarget), Read(_solarRate)) : null,
        Virus: _virus.IsChecked == true ? new(Read(_virusGeneSlot), Read(_virusProximity)) : null);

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

            _flagella.IsChecked = rack?.Flagella is not null;
            _flagPreset.SelectedIndex = (int)(rack?.Flagella?.Preset ?? WorkshopFlagellaPreset.RearTail);
            _flagCount.Value = rack?.Flagella?.Count ?? 1;
            _flagAngle.Value = rack?.Flagella?.MountAngle ?? 0;
            _flagSpread.Value = rack?.Flagella?.Spread ?? 0;
            _flagBeat.Value = rack?.Flagella?.BeatStrength ?? 0;

            _flee.IsChecked = rack?.Flee is not null;
            _fleeTrigger.SelectedIndex = (int)(rack?.Flee?.Trigger ?? WorkshopFleeTrigger.Both);
            _fleeThrust.Value = rack?.Flee?.EscapeThrust ?? 40;
            _fleeTurn.Value = rack?.Flee?.TurnAngle ?? 314;

            _bodyStore.IsChecked = rack?.BodyStore is not null;
            _bodyStoreAbove.Value = rack?.BodyStore?.StoreAboveEnergy ?? 6_000;
            _bodyBurnBelow.Value = rack?.BodyStore?.BurnBelowEnergy ?? 2_000;
            _bodyTransfer.Value = rack?.BodyStore?.TransferAmount ?? 80;

            _venomPoison.IsChecked = rack?.VenomPoison is not null;
            _poisonTarget.Value = rack?.VenomPoison?.PoisonTarget ?? 250;
            _venomTarget.Value = rack?.VenomPoison?.VenomTarget ?? 150;
            _toxinReserve.Value = rack?.VenomPoison?.EnergyReserve ?? 3_500;
            _fireVenom.IsChecked = rack?.VenomPoison?.FireVenomAtCloseRange ?? true;

            _wasteFlush.IsChecked = rack?.WasteFlush is not null;
            _wasteThreshold.Value = rack?.WasteFlush?.FlushAboveWaste ?? 150;

            _solar.IsChecked = rack?.Solar is not null;
            _solarTarget.Value = rack?.Solar?.TargetChloroplasts ?? 600;
            _solarRate.Value = rack?.Solar?.GrowthRate ?? 120;

            _virus.IsChecked = rack?.Virus is not null;
            _virusGeneSlot.Value = rack?.Virus?.GeneSlot ?? 1;
            _virusProximity.Value = rack?.Virus?.FireProximity ?? 45;
        }
        finally { _restoring = false; }
    }

    private void AddSectionHeader(string title)
    {
        var label = new TextBlock
        {
            Text = title,
            FontSize = 11,
            FontWeight = FontWeight.SemiBold,
            LetterSpacing = 1.2,
            Margin = new Thickness(2, 6, 0, 1),
            Opacity = 0.78,
        };
        label.Classes.Add("section");
        Children.Add(label);
    }

    private CheckBox AddCard(string key, string title, string summary, params Control[] fields)
    {
        var include = new CheckBox { Name = key + "Include", Content = "Include", IsChecked = false, VerticalAlignment = VerticalAlignment.Center };
        var arrow = new TextBlock { Text = "▸", VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 0, 0) };
        var heading = new TextBlock { Text = title, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
        var blurb = new TextBlock { Text = summary, FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Opacity = 0.78 };
        var textStack = new StackPanel { Spacing = 2, Children = { heading, blurb } };
        var caption = new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 7, Children = { arrow, textStack } };
        Grid.SetColumn(textStack, 1);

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

        var fieldsPanel = new StackPanel { Spacing = 7, IsVisible = false, IsEnabled = false, Margin = new Thickness(4, 4, 4, 4) };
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
        var border = new Border { Child = body, Padding = new Thickness(8, 7), CornerRadius = new CornerRadius(7) };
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
        new StackPanel { Spacing = 2, Children = { new TextBlock { Text = label, FontSize = 11.5, TextWrapping = TextWrapping.Wrap }, setting } };

    private void Changed()
    {
        if (!_restoring) RecipeChanged?.Invoke(this, EventArgs.Empty);
    }

    private static int Read(SettingSlider setting) => (int)(setting.Value ?? setting.Minimum);
}
