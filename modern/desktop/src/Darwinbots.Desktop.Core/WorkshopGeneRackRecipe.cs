using System.Text.Json.Serialization;

namespace Darwinbots.Desktop.Core;

/// <summary>The optional cards equipped in a founder's Workshop rack.</summary>
public sealed record WorkshopGeneRackRecipe(
    HuntWhatYouSeeGene? Hunt = null,
    FamilyRecognitionGene? Family = null,
    CruisingGene? Cruise = null,
    ArmorAndSlimeGene? Armor = null,
    TieLeechGene? Tie = null)
{
    [JsonIgnore]
    public bool IsEmpty => Hunt is null && Family is null && Cruise is null && Armor is null && Tie is null;

    internal IWorkshopGene[] CompileWith(DivideWhenFullGene divide)
    {
        var genes = new List<IWorkshopGene>(6);
        if (Family?.CompileClassicRpn() is { Length: > 0 } signal)
            genes.Add(new Fragment(WorkshopGeneSlot.FamilySignal, signal));
        if (Cruise is { } cruise)
            genes.Add(new Fragment(WorkshopGeneSlot.Cruising, cruise.CompileClassicRpn(Family, Hunt is not null)));
        if (Hunt is { } hunt)
            genes.Add(new Fragment(WorkshopGeneSlot.Hunting, hunt.CompileClassicRpn(Family)));
        if (Armor is { } armor)
            genes.Add(new Fragment(WorkshopGeneSlot.Defense, armor.CompileClassicRpn()));
        if (Tie is { } tie)
            genes.Add(new Fragment(WorkshopGeneSlot.Tie, tie.CompileClassicRpn(Family)));
        genes.Add(divide);
        return genes.ToArray();
    }

    private sealed record Fragment(WorkshopGeneSlot Slot, string Code) : IWorkshopGene
    {
        public string RenderClassicRpn() => Code;
    }
}
