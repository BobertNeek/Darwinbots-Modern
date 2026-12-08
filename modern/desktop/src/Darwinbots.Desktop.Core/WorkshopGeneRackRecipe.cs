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
    ViralInjectorGene? Virus = null)
{
    [JsonIgnore]
    public bool IsEmpty =>
        Hunt is null && Family is null && Cruise is null && Armor is null && Tie is null
        && Flagella is null && Flee is null && BodyStore is null && VenomPoison is null
        && WasteFlush is null && Solar is null && Virus is null;

    /// <summary>
    /// True when classic swimming/hunting/core cards are equipped that replace the preset's
    /// default movement and feeding. Purely additive organelle cards (like Flagella alone)
    /// enhance the preset's existing behavior instead of wiping it out.
    /// </summary>
    [JsonIgnore]
    public bool ReplacesPresetSwimmingAndFeeding =>
        Hunt is not null || Family is not null || Cruise is not null || Armor is not null || Tie is not null;

    internal IWorkshopGene[] CompileWith(DivideWhenFullGene divide)
    {
        var genes = new List<IWorkshopGene>(13);
        if (Flagella is { } flagella)
            genes.Add(new Fragment(WorkshopGeneSlot.Flagella, flagella.CompileClassicRpn()));
        if (Family?.CompileClassicRpn() is { Length: > 0 } signal)
            genes.Add(new Fragment(WorkshopGeneSlot.FamilySignal, signal));
        if (Flee is { } flee)
            genes.Add(new Fragment(WorkshopGeneSlot.Flee, flee.CompileClassicRpn(Family)));
        if (Cruise is { } cruise)
            genes.Add(new Fragment(WorkshopGeneSlot.Cruising, cruise.CompileClassicRpn(Family, Hunt is not null)));
        if (Hunt is { } hunt)
            genes.Add(new Fragment(WorkshopGeneSlot.Hunting, hunt.CompileClassicRpn(Family)));
        if (Armor is { } armor)
            genes.Add(new Fragment(WorkshopGeneSlot.Defense, armor.CompileClassicRpn()));
        if (VenomPoison is { } venom)
            genes.Add(new Fragment(WorkshopGeneSlot.VenomPoison, venom.CompileClassicRpn(Family)));
        if (BodyStore is { } body)
            genes.Add(new Fragment(WorkshopGeneSlot.BodyStore, body.CompileClassicRpn()));
        if (WasteFlush is { } waste)
            genes.Add(new Fragment(WorkshopGeneSlot.WasteFlush, waste.CompileClassicRpn()));
        if (Solar is { } solar)
            genes.Add(new Fragment(WorkshopGeneSlot.Solar, solar.CompileClassicRpn()));
        if (Tie is { } tie)
            genes.Add(new Fragment(WorkshopGeneSlot.Tie, tie.CompileClassicRpn(Family)));
        if (Virus is { } virus)
            genes.Add(new Fragment(WorkshopGeneSlot.Virus, virus.CompileClassicRpn(Family)));
        genes.Add(divide);
        return genes.ToArray();
    }

    private sealed record Fragment(WorkshopGeneSlot Slot, string Code) : IWorkshopGene
    {
        public string RenderClassicRpn() => Code;
    }
}
