using System.Text.Json.Serialization;

namespace Darwinbots.Desktop.Core;

/// <summary>The optional cards equipped in a founder's Workshop rack.</summary>
public sealed record WorkshopGeneRackRecipe(
    HuntWhatYouSeeGene? Hunt = null,
    FamilyRecognitionGene? Family = null,
    CruisingGene? Cruise = null,
    ArmorAndSlimeGene? Armor = null,
    TieLeechGene? Tie = null,
    FlagellaPropulsionGene? Flagella = null,
    FleeFromDangerGene? Flee = null,
    BodyFatStorageGene? BodyStore = null,
    VenomAndPoisonGene? VenomPoison = null,
    WasteFlushGene? WasteFlush = null,
    SolarChloroplastGene? Solar = null,
    ViralInjectorGene? Virus = null,
    SwimHairsGene? SwimHairs = null,
    SmellTrailsGene? SmellTrails = null,
    SolarThiefGene? SolarThief = null,
    HibernationShellGene? Hibernation = null,
    StickyHarpoonGene? Harpoon = null,
    StretchyArmGene? StretchyArm = null,
    PackNestGene? PackNest = null,
    AirBubblesGene? AirBubbles = null,
    GeneBuddyGene? GeneBuddy = null,
    GlowAndDisguiseGene? GlowDisguise = null,
    bool TurnBeforeDivision = false)
{
    [JsonIgnore]
    public bool IsEmpty =>
        Hunt is null && Family is null && Cruise is null && Armor is null && Tie is null
        && Flagella is null && Flee is null && BodyStore is null && VenomPoison is null
        && WasteFlush is null && Solar is null && Virus is null
        && SwimHairs is null && SmellTrails is null && SolarThief is null && Hibernation is null
        && Harpoon is null && StretchyArm is null && PackNest is null && AirBubbles is null
        && GeneBuddy is null && GlowDisguise is null && !TurnBeforeDivision;

    /// <summary>
    /// True when classic swimming/hunting/core cards are equipped that replace the preset's
    /// default movement and feeding. Purely additive organelle &amp; power cards (like Flagella,
    /// Swim Hairs, Air Bubbles, Harpoon, etc.) stack right on top of the preset!
    /// </summary>
    [JsonIgnore]
    public bool ReplacesPresetSwimmingAndFeeding =>
        Hunt is not null || Family is not null || Cruise is not null || Armor is not null || Tie is not null;

    internal IWorkshopGene[] CompileWith(DivideWhenFullGene divide)
    {
        var genes = new List<IWorkshopGene>(23);
        if (Flagella is { } flagella)
            genes.Add(new Fragment(WorkshopGeneSlot.Flagella, flagella.CompileClassicRpn()));
        if (SwimHairs is { } hairs)
            genes.Add(new Fragment(WorkshopGeneSlot.SwimHairs, hairs.CompileClassicRpn()));
        if (AirBubbles is { } bubbles)
            genes.Add(new Fragment(WorkshopGeneSlot.AirBubbles, bubbles.CompileClassicRpn()));
        if (Family?.CompileClassicRpn() is { Length: > 0 } signal)
            genes.Add(new Fragment(WorkshopGeneSlot.FamilySignal, signal));
        if (SmellTrails is { } smell)
            genes.Add(new Fragment(WorkshopGeneSlot.SmellTrails, smell.CompileClassicRpn()));
        if (Flee is { } flee)
            genes.Add(new Fragment(WorkshopGeneSlot.Flee, flee.CompileClassicRpn(Family)));
        if (Cruise is { } cruise)
            genes.Add(new Fragment(WorkshopGeneSlot.Cruising, cruise.CompileClassicRpn(Family, Hunt is not null)));
        if (Hunt is { } hunt)
            genes.Add(new Fragment(WorkshopGeneSlot.Hunting, hunt.CompileClassicRpn(Family)));
        if (Harpoon is { } harpoon)
            genes.Add(new Fragment(WorkshopGeneSlot.Harpoon, harpoon.CompileClassicRpn(Family)));
        if (StretchyArm is { } arm)
            genes.Add(new Fragment(WorkshopGeneSlot.StretchyArm, arm.CompileClassicRpn()));
        if (SolarThief is { } thief)
            genes.Add(new Fragment(WorkshopGeneSlot.SolarThief, thief.CompileClassicRpn()));
        if (Hibernation is { } sleep)
            genes.Add(new Fragment(WorkshopGeneSlot.Hibernation, sleep.CompileClassicRpn()));
        if (Armor is { } armor)
            genes.Add(new Fragment(WorkshopGeneSlot.Defense, armor.CompileClassicRpn()));
        if (VenomPoison is { } venom)
            genes.Add(new Fragment(WorkshopGeneSlot.VenomPoison, venom.CompileClassicRpn(Family)));
        if (GlowDisguise is { } glow)
            genes.Add(new Fragment(WorkshopGeneSlot.GlowDisguise, glow.CompileClassicRpn()));
        if (BodyStore is { } body)
            genes.Add(new Fragment(WorkshopGeneSlot.BodyStore, body.CompileClassicRpn()));
        if (WasteFlush is { } waste)
            genes.Add(new Fragment(WorkshopGeneSlot.WasteFlush, waste.CompileClassicRpn()));
        if (Solar is { } solar)
            genes.Add(new Fragment(WorkshopGeneSlot.Solar, solar.CompileClassicRpn()));
        if (PackNest is { } nest)
            genes.Add(new Fragment(WorkshopGeneSlot.PackNest, nest.CompileClassicRpn()));
        if (Tie is { } tie)
            genes.Add(new Fragment(WorkshopGeneSlot.Tie, tie.CompileClassicRpn(Family)));
        if (GeneBuddy is { } buddy)
            genes.Add(new Fragment(WorkshopGeneSlot.GeneBuddy, buddy.CompileClassicRpn()));
        if (Virus is { } virus)
            genes.Add(new Fragment(WorkshopGeneSlot.Virus, virus.CompileClassicRpn(Family)));
        if (TurnBeforeDivision)
            genes.Add(new Fragment(WorkshopGeneSlot.Budding, FormattableString.Invariant($"""
                ' Turn before budding so a second daughter can clear the first.
                cond
                  *.nrg {divide.EnergyThreshold} >
                start
                  470 .aimdx store
                stop
                """)));
        genes.Add(divide);
        return genes.ToArray();
    }

    private sealed record Fragment(WorkshopGeneSlot Slot, string Code) : IWorkshopGene
    {
        public string RenderClassicRpn() => Code;
    }
}
