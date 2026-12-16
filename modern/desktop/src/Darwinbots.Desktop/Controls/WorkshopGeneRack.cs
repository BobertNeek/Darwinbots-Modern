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

    private readonly SettingSlider _hairDensity;
    private readonly CheckBox _hairPullFood;
    private readonly ComboBox _scentDropKind;
    private readonly CheckBox _smellFollowFood, _smellAvoidDanger;
    private readonly SettingSlider _sleepBelow, _wakeAbove;
    private readonly SettingSlider _harpoonPower, _harpoonOffset, _harpoonDist;
    private readonly SettingSlider _armAngle;
    private readonly SettingSlider _packMinFriends;
    private readonly SettingSlider _bubbleLevel;
    private readonly CheckBox _bubbleOnlyWhenHungry;
    private readonly SettingSlider _buddyGeneSlot;
    private readonly SettingSlider _glowPower;
    private readonly CheckBox _glowOnlyWhenHurt, _disguiseCopyColor;

    private readonly ComboBox _shot, _familyMode, _tieMode, _flagPreset, _fleeTrigger;
    private readonly CheckBox _hunt, _family, _cruise, _armor, _tie;
    private readonly CheckBox _flagella, _flee, _bodyStore, _venomPoison, _fireVenom, _wasteFlush, _solar, _virus;
    private readonly CheckBox _swimHairs, _smellTrails, _solarThief, _hibernation, _harpoon, _stretchyArm, _packNest, _airBubbles, _geneBuddy, _glowDisguise;
    private bool _restoring;
    private bool _updatingFlagPreset;

    public WorkshopGeneRack()
    {
        Spacing = 6;
        var title = new TextBlock { Text = "Genes", FontSize = 17, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        var filter = new Grid { ColumnDefinitions = new("*,Auto"), Children = { title, Category } };
        Grid.SetColumn(Category, 1);
        AutomationProperties.SetName(Category, "Show genes");
        Children.Add(filter);
        Children.Add(new TextBlock
        {
            Text = "Check a gene to add it. Open its name to tune it.",
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12,
            Opacity = 0.85,
        });
        Children.Add(EmptySelection);

        // ── MOVEMENT ───────────────────────────────────────────────────────
        AddSectionHeader("MOVEMENT");

        _flagPreset = Choice("FlagellaPreset", "Tail layout preset",
        [
            "Single Back Tail (Fast straight swim)",
            "3-Tail Speed Tuft (Turbo sprint)",
            "Twin Side Fins (Sharp turns & sidestepping)",
            "Side Rudder Tail (Swims in wide spirals)",
            "Front & Back Tails (Forward + reverse)",
            "6-Tail Full Ring (Pushes through thick mud)",
            "Custom tails & angle",
        ]);
        _flagCount = Setting("FlagellaCount", "Number of tails", 1, 6, 1);
        _flagAngle = Setting("FlagellaAngle", "Where tails attach (0 = back)", -628, 628, 0);
        _flagSpread = Setting("FlagellaSpread", "Spread between tails", 0, 628, 0);
        _flagBeat = Setting("FlagellaBeat", "Auto-swim tail beat", 0, 50, 0);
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
            "Flagella",
            "Grow one to six tails. Rear tails add thrust. Side tails steer.",
            Field("Tail layout preset", _flagPreset),
            Field("How many tails (1–6)", _flagCount),
            Field("Where to put them (0 = back, +314 = right side, -314 = left side, 628 = front)", _flagAngle),
            Field("How wide to fan multiple tails (0–628)", _flagSpread),
            Field("Auto-beat strength (0 = only boost normal swimming)", _flagBeat));

        _hairDensity = Setting("HairDensity", "Swim hair thickness", 1, 3, 2);
        _hairPullFood = OptionCheck("HairPullFood", "Turn on Food Puller (gently pulls nearby food right toward your mouth)", true);
        _swimHairs = AddCard(
            "SwimHairs",
            "Cilia",
            "Beat tiny hairs to swim in thick water or pull food closer.",
            Field("Hair thickness (1 = light, 3 = thick fringe)", _hairDensity),
            _hairPullFood);

        _bubbleLevel = Setting("BubbleLevel", "Air bubble size", 5, 100, 55);
        _bubbleOnlyWhenHungry = OptionCheck("BubbleOnlyWhenHungry", "Only inflate bubbles to float up when hungry", false);
        _airBubbles = AddCard(
            "AirBubbles",
            "Buoyancy",
            "Inflate air pockets to rise. Release the air to sink.",
            Field("How big to fill air bubbles (5–100)", _bubbleLevel),
            _bubbleOnlyWhenHungry);

        _cruiseThrust = Setting("CruiseThrust", "Cruising speed", 0, 60, 20);
        _turn = Setting("CruiseTurn", "Turning speed", 1, 140, 35);
        _cruise = AddCard(
            "Cruise",
            "Cruising",
            "Swim ahead and turn toward movement at the edge of sight.",
            Field("Swimming speed", _cruiseThrust),
            Field("How fast to turn toward movement", _turn));

        _fleeTrigger = Choice("FleeTrigger", "When to run away",
        [
            "When bitten or hit",
            "When a bigger stranger is right ahead",
            "Both (hit OR bigger stranger ahead)",
        ]);
        _fleeTrigger.SelectedIndex = 2;
        _fleeThrust = Setting("FleeThrust", "Run-away speed", 5, 60, 40);
        _fleeTurn = Setting("FleeTurn", "Turn-away angle", 60, 628, 314);
        _flee = AddCard(
            "Flee",
            "Escape response",
            "Turn away and sprint when hurt or facing a larger stranger.",
            Field("When to run away", _fleeTrigger),
            Field("Escape sprint speed", _fleeThrust),
            Field("How far to turn (314 = quarter turn, 628 = full U-turn)", _fleeTurn));

        // ── FEEDING ────────────────────────────────────────────────────────
        AddSectionHeader("FEEDING");

        _huntProximity = Setting("HuntProximity", "Bite range (higher = closer)", 1, 32_000, 50);
        _shot = Choice("HuntShot", "Bite style", ["Drain energy (-1)", "Chomp body mass (-6)"]);
        _approach = Setting("HuntApproach", "Chase speed", 0, 60, 30);
        _hunt = AddCard(
            "Hunt",
            "Hunting",
            "Close in on a target and fire a feeding shot when it comes within reach.",
            Field("How close before biting (higher = closer)", _huntProximity),
            Field("Bite style", _shot),
            Field("Chase speed", _approach));

        _harpoonPower = Setting("HarpoonPower", "Harpoon yank strength", 10, 100, 65);
        _harpoonOffset = Setting("HarpoonOffset", "Harpoon aim offset (0 = straight ahead)", -628, 628, 0);
        _harpoonDist = Setting("HarpoonDist", "Fire range (center eye)", 5, 200, 28);
        _harpoon = AddCard(
            "Harpoon",
            "Hook and pull",
            "Pull another cell into feeding range.",
            Field("Harpoon yank power (10–100)", _harpoonPower),
            Field("Aim angle offset (0 = straight ahead)", _harpoonOffset),
            Field("How close target must be to fire", _harpoonDist));

        _armAngle = Setting("ArmAngle", "Arm reach direction (0 = straight ahead)", -628, 628, 0);
        _stretchyArm = AddCard(
            "StretchyArm",
            "Grasping arm",
            "Slow prey on contact and draw energy at close range.",
            Field("Which way the arm reaches (0 = front, ±314 = side)", _armAngle));

        _solarThief = AddCard(
            "SolarThief",
            "Chloroplast theft",
            "Take chloroplasts from plants as you feed.",
            new TextBlock
            {
                Text = "Stolen chloroplasts work in sunlight and fade over time.",
                TextWrapping = TextWrapping.Wrap,
                FontSize = 11.5,
                Opacity = 0.85,
            });

        _tieMode = Choice("TieMode", "Link mode", ["Siphon energy from prey", "Share energy with family"]);
        _transfer = Setting("TieTransfer", "Energy per tick", 1, 1_000, 100);
        _tie = AddCard(
            "Tie",
            "Energy tie",
            "Connect to another cell to drain or share energy.",
            Field("What the link does", _tieMode),
            Field("Energy moved each tick", _transfer),
            new TextBlock
            {
                Text = "Draining ties spare family even without kin recognition.",
                TextWrapping = TextWrapping.Wrap,
                FontSize = 11,
                Opacity = 0.8,
            });

        _solarTarget = Setting("SolarTarget", "How many solar blobs to grow", 50, 3_200, 600);
        _solarRate = Setting("SolarRate", "Growth speed", 10, 320, 120);
        _solar = AddCard(
            "Solar",
            "Photosynthesis",
            "Grow chloroplasts to collect energy from light.",
            Field("Target solar blobs", _solarTarget),
            Field("How fast to grow them", _solarRate));

        // ── DEFENSE ──────────────────────────────────────────────────
        AddSectionHeader("DEFENSE");

        _sleepBelow = Setting("SleepBelow", "Curl up when energy drops below", 100, 15_000, 1_400);
        _wakeAbove = Setting("WakeAbove", "Wake up once energy reaches", 200, 24_000, 2_800);
        _hibernation = AddCard(
            "Hibernation",
            "Dormancy",
            "Slow your metabolism when energy runs low.",
            Field("Go to sleep below energy", _sleepBelow),
            Field("Wake back up above energy", _wakeAbove));

        _shell = Setting("ArmorShell", "Hard shell target", 0, 3_000, 250);
        _slime = Setting("ArmorSlime", "Slippery slime target", 0, 3_000, 100);
        _reserve = Setting("ArmorReserve", "Only build when energy is above", 100, 24_000, 3000);
        _armor = AddCard(
            "Armor",
            "Shell and slime",
            "Shell absorbs bites. Slime helps block ties and viral shots.",
            Field("Hard shell armor target", _shell),
            Field("Slippery slime coat target", _slime),
            Field("Keep at least this much energy first", _reserve));

        _poisonTarget = Setting("PoisonTarget", "Poison skin target", 0, 3_000, 250);
        _venomTarget = Setting("VenomTarget", "Venom dart ammo target", 0, 3_000, 150);
        _toxinReserve = Setting("ToxinReserve", "Only make toxins when energy is above", 200, 24_000, 3_500);
        _fireVenom = OptionCheck("FireVenomToggle", "Shoot dizzying venom darts at close strangers", true);
        _venomPoison = AddCard(
            "VenomPoison",
            "Venom and poison",
            "Disrupt other cells when you fire or when they bite.",
            Field("Poison skin reserve", _poisonTarget),
            Field("Venom dart reserve", _venomTarget),
            Field("Keep at least this much energy first", _toxinReserve),
            _fireVenom);

        _glowPower = Setting("GlowPower", "Startle flash brightness", 0, 100, 75);
        _glowOnlyWhenHurt = OptionCheck("GlowOnlyWhenHurt", "Only flash when hit (uncheck to flash whenever a cell gets close)", true);
        _disguiseCopyColor = OptionCheck("DisguiseCopyColor", "Color Disguise: copy the color of the closest cell", true);
        _glowDisguise = AddCard(
            "GlowDisguise",
            "Flash and camouflage",
            "Flash to push attackers away or copy a neighbor’s color.",
            Field("Flash power (30+ pushes attackers back)", _glowPower),
            _glowOnlyWhenHurt,
            _disguiseCopyColor);

        _bodyStoreAbove = Setting("BodyStoreAbove", "Save energy into body above", 500, 28_000, 6_000);
        _bodyBurnBelow = Setting("BodyBurnBelow", "Use saved body when energy is below", 100, 20_000, 2_000);
        _bodyTransfer = Setting("BodyTransfer", "Save/burn speed", 10, 500, 80);
        _bodyStore = AddCard(
            "BodyStore",
            "Energy reserves",
            "Store surplus energy in body mass. Draw on it when food runs out.",
            Field("Save into body when energy is above", _bodyStoreAbove),
            Field("Burn back into energy when below", _bodyBurnBelow),
            Field("Conversion speed", _bodyTransfer));

        _wasteThreshold = Setting("WasteThreshold", "Dump trash above", 20, 390, 150);
        _wasteFlush = AddCard(
            "WasteFlush",
            "Waste removal",
            "Expel waste before it interferes with other genes.",
            Field("Spit out trash when level passes", _wasteThreshold));

        // ── COOPERATION ─────────────────────────────────────────────────
        AddSectionHeader("COOPERATION");

        _scentDropKind = Choice("ScentDropKind", "Scent trail to drop",
        [
            "Don't drop scent (just sniff)",
            "Drop Food Scent (warm gold trail)",
            "Drop Danger Scent (coral warning puff)",
            "Drop Home Scent (mint colony marker)",
        ]);
        _scentDropKind.SelectedIndex = 1;
        _smellFollowFood = OptionCheck("SmellFollowFood", "Steer toward Food Scent trails", true);
        _smellAvoidDanger = OptionCheck("SmellAvoidDanger", "Steer away from Danger Scent puffs", true);
        _smellTrails = AddCard(
            "SmellTrails",
            "Scent trails",
            "Leave chemical signals, follow food or avoid danger.",
            Field("Scent to leave behind", _scentDropKind),
            _smellFollowFood,
            _smellAvoidDanger);

        _packMinFriends = Setting("PackMinFriends", "Friends needed to lock into a nest", 2, 12, 2);
        _packNest = AddCard(
            "PackNest",
            "Colony nest",
            "Form a protective layer of slime when relatives gather.",
            Field("How many nearby friends before locking down", _packMinFriends));

        _familyMode = Choice("FamilyMode", "How to spot family", ["Match eye gene count", "Family signal"]);
        _signal = Setting("FamilySignal", "Family signal", 1, 32_000, 1897);
        _signal.IsEnabled = false;
        _familyMode.SelectionChanged += (_, _) => _signal.IsEnabled = _familyMode.SelectedIndex == 1;
        _family = AddCard(
            "Family",
            "Kin recognition",
            "Identify family by eye genes or a shared signal. Spare them when hunting.",
            Field("How to spot family", _familyMode),
            Field("Family signal", _signal));

        _buddyGeneSlot = Setting("BuddyGeneSlot", "Which gene number to share", 1, 12, 1);
        _geneBuddy = AddCard(
            "GeneBuddy",
            "Gene sharing",
            "Copy one of your genes to a relative on contact.",
            Field("Gene slot to share (1 = first gene)", _buddyGeneSlot));

        _virusGeneSlot = Setting("VirusGeneSlot", "Which gene number to shoot", 1, 12, 1);
        _virusProximity = Setting("VirusProximity", "Shooting distance (higher = closer)", 5, 200, 45);
        _virus = AddCard(
            "Virus",
            "Viral transfer",
            "Pass one gene to a stranger in a viral shot.",
            Field("Gene slot to pack (1 = first gene)", _virusGeneSlot),
            Field("How close before shooting", _virusProximity));
        Category.SelectionChanged += (_, _) => FilterCards();
        FilterCards();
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
        Virus: _virus.IsChecked == true ? new(Read(_virusGeneSlot), Read(_virusProximity)) : null,
        SwimHairs: _swimHairs.IsChecked == true ? new(Read(_hairDensity), _hairPullFood.IsChecked == true) : null,
        SmellTrails: _smellTrails.IsChecked == true ? new((WorkshopScentKind)Math.Max(0, _scentDropKind.SelectedIndex), _smellFollowFood.IsChecked == true, _smellAvoidDanger.IsChecked == true) : null,
        SolarThief: _solarThief.IsChecked == true ? new(true) : null,
        Hibernation: _hibernation.IsChecked == true ? new(Read(_sleepBelow), Read(_wakeAbove)) : null,
        Harpoon: _harpoon.IsChecked == true ? new(Read(_harpoonPower), Read(_harpoonOffset), Read(_harpoonDist)) : null,
        StretchyArm: _stretchyArm.IsChecked == true ? new(Read(_armAngle)) : null,
        PackNest: _packNest.IsChecked == true ? new(Read(_packMinFriends)) : null,
        AirBubbles: _airBubbles.IsChecked == true ? new(Read(_bubbleLevel), _bubbleOnlyWhenHungry.IsChecked == true) : null,
        GeneBuddy: _geneBuddy.IsChecked == true ? new(Read(_buddyGeneSlot)) : null,
        GlowDisguise: _glowDisguise.IsChecked == true ? new(Read(_glowPower), _glowOnlyWhenHurt.IsChecked == true, _disguiseCopyColor.IsChecked == true) : null);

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

            _swimHairs.IsChecked = rack?.SwimHairs is not null;
            _hairDensity.Value = rack?.SwimHairs?.Density ?? 2;
            _hairPullFood.IsChecked = rack?.SwimHairs?.PullFood ?? true;

            _smellTrails.IsChecked = rack?.SmellTrails is not null;
            _scentDropKind.SelectedIndex = (int)(rack?.SmellTrails?.DropKind ?? WorkshopScentKind.Food);
            _smellFollowFood.IsChecked = rack?.SmellTrails?.FollowFoodScents ?? true;
            _smellAvoidDanger.IsChecked = rack?.SmellTrails?.AvoidDangerScents ?? true;

            _solarThief.IsChecked = rack?.SolarThief is not null;

            _hibernation.IsChecked = rack?.Hibernation is not null;
            _sleepBelow.Value = rack?.Hibernation?.SleepBelowEnergy ?? 1_400;
            _wakeAbove.Value = rack?.Hibernation?.WakeAboveEnergy ?? 2_800;

            _harpoon.IsChecked = rack?.Harpoon is not null;
            _harpoonPower.Value = rack?.Harpoon?.Power ?? 65;
            _harpoonOffset.Value = rack?.Harpoon?.AimOffset ?? 0;
            _harpoonDist.Value = rack?.Harpoon?.FireDistance ?? 28;

            _stretchyArm.IsChecked = rack?.StretchyArm is not null;
            _armAngle.Value = rack?.StretchyArm?.ReachAngle ?? 0;

            _packNest.IsChecked = rack?.PackNest is not null;
            _packMinFriends.Value = rack?.PackNest?.MinFriendsToLock ?? 2;

            _airBubbles.IsChecked = rack?.AirBubbles is not null;
            _bubbleLevel.Value = rack?.AirBubbles?.FloatLevel ?? 55;
            _bubbleOnlyWhenHungry.IsChecked = rack?.AirBubbles?.OnlyFloatWhenHungry ?? false;

            _geneBuddy.IsChecked = rack?.GeneBuddy is not null;
            _buddyGeneSlot.Value = rack?.GeneBuddy?.GeneSlot ?? 1;

            _glowDisguise.IsChecked = rack?.GlowDisguise is not null;
            _glowPower.Value = rack?.GlowDisguise?.FlashPower ?? 75;
            _glowOnlyWhenHurt.IsChecked = rack?.GlowDisguise?.FlashOnlyWhenHurt ?? true;
            _disguiseCopyColor.IsChecked = rack?.GlowDisguise?.CopyNeighborColor ?? true;
        }
        finally { _restoring = false; FilterCards(); }
    }

    private CheckBox OptionCheck(string name, string text, bool isChecked)
    {
        var box = new CheckBox { Name = name, Content = text, IsChecked = isChecked };
        box.IsCheckedChanged += (_, _) => Changed();
        return box;
    }

    internal ComboBox Category { get; } = new()
    {
        Name = "GeneCategory", Width = 182, ItemsSource = new[] { "All genes", "Equipped", "Movement", "Feeding", "Defense", "Cooperation" },
        SelectedIndex = 0,
    };
    private TextBlock EmptySelection { get; } = new()
    {
        Text = "No optional genes yet. Choose a category to add one.",
        TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12),
    };

    private sealed record Card(CheckBox Include, Border Body);
    private sealed record Section(TextBlock Label, Grid Grid, List<Card> Cards);
    private readonly List<Section> _sections = [];
    private int _columns = 2;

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
        var grid = new Grid { ColumnDefinitions = new("*,*"), ColumnSpacing = 8, RowSpacing = 7 };
        _sections.Add(new Section(label, grid, []));
        Children.Add(grid);
    }

    internal void SetCompact(bool compact)
    {
        var columns = compact ? 1 : 2;
        if (columns == _columns) return;
        _columns = columns;
        foreach (var section in _sections) section.Grid.ColumnDefinitions = new(compact ? "*" : "*,*");
        FilterCards();
    }

    private void FilterCards()
    {
        // Reflow the existing controls. Moving between categories must never discard an edit.
        var filter = Category.SelectedIndex;
        var visible = 0;
        for (var i = 0; i < _sections.Count; i++)
        {
            var section = _sections[i];
            var grid = section.Grid;
            var position = 0;
            grid.RowDefinitions.Clear();
            foreach (var card in section.Cards)
            {
                card.Body.IsVisible = filter <= 0 || filter == i + 2 || (filter == 1 && card.Include.IsChecked == true);
                if (!card.Body.IsVisible) continue;
                if (position % _columns == 0) grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                Grid.SetColumn(card.Body, position % _columns);
                Grid.SetRow(card.Body, position / _columns);
                position++;
            }
            grid.IsVisible = section.Label.IsVisible = position > 0;
            visible += position;
        }
        EmptySelection.IsVisible = visible == 0;
    }

    private CheckBox AddCard(string key, string title, string summary, params Control[] fields)
    {
        var include = new CheckBox { Name = key + "Include", Content = "Include", IsChecked = false, VerticalAlignment = VerticalAlignment.Center };
        var arrow = new TextBlock { Text = "▸", VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 0, 0) };
        var heading = new TextBlock { Text = title, FontSize = 12.5, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
        var blurb = new TextBlock { Text = summary, FontSize = 11, TextWrapping = TextWrapping.Wrap, Opacity = 0.78 };
        var textStack = new StackPanel { Spacing = 1, Children = { heading, blurb } };
        var caption = new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 6, Children = { arrow, textStack } };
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

        var fieldsPanel = new StackPanel { Spacing = 6, IsVisible = false, IsEnabled = false, Margin = new Thickness(3, 3, 3, 3) };
        foreach (var field in fields) fieldsPanel.Children.Add(field);
        expand.IsCheckedChanged += (_, _) =>
        {
            fieldsPanel.IsVisible = expand.IsChecked == true;
            arrow.Text = fieldsPanel.IsVisible ? "▾" : "▸";
        };
        include.IsCheckedChanged += (_, _) =>
        {
            fieldsPanel.IsEnabled = include.IsChecked == true;
            if (!_restoring && Category.SelectedIndex == 1) FilterCards();
            Changed();
        };

        var header = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 6, Children = { expand, include } };
        Grid.SetColumn(include, 1);
        var body = new StackPanel { Spacing = 4, Children = { header, fieldsPanel } };
        var border = new Border { Child = body, Padding = new Thickness(7, 5), CornerRadius = new CornerRadius(7), VerticalAlignment = VerticalAlignment.Top };
        border.Classes.Add("panel");

        var section = _sections[^1];
        section.Cards.Add(new(include, border));
        section.Grid.Children.Add(border);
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
