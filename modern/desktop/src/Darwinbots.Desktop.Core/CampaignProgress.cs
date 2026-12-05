using System.Text.Json.Serialization;

namespace Darwinbots.Desktop.Core;

public sealed record CampaignProgress(
    [property: JsonPropertyName("scenario")] string Scenario,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("reason")] string? Reason,
    [property: JsonPropertyName("completed_ticks")] ulong CompletedTicks,
    [property: JsonPropertyName("family_cycles")] ulong FamilyCycles,
    [property: JsonPropertyName("family_cycles_required")] ulong FamilyCyclesRequired,
    [property: JsonPropertyName("objectives")] NurseryObjectives Objectives)
{
    public bool IsFinished => Status is "won" or "lost" or "invalid";
}

public sealed record NurseryObjectives(
    [property: JsonPropertyName("native_light_shifted")] bool NativeLightShifted,
    [property: JsonPropertyName("light_entry_tick")] ulong? LightEntryTick,
    [property: JsonPropertyName("pre_birth_solar_energy")] ulong PreBirthSolarEnergy,
    [property: JsonPropertyName("first_natural_birth_tick")] ulong? FirstNaturalBirthTick,
    [property: JsonPropertyName("peak_family_alive")] int PeakFamilyAlive,
    [property: JsonPropertyName("sustained_cycles")] ulong SustainedCycles);
