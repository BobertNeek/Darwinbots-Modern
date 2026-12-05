using System.Text.Json.Serialization;

namespace Darwinbots.Desktop.Core;

public sealed record CampaignProgress(
    [property: JsonPropertyName("scenario")] string Scenario,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("reason")] string? Reason,
    [property: JsonPropertyName("completed_ticks")] ulong CompletedTicks,
    [property: JsonPropertyName("family_cycles")] ulong FamilyCycles,
    [property: JsonPropertyName("family_cycles_required")] ulong FamilyCyclesRequired,
    [property: JsonPropertyName("objectives")] NurseryObjectives? Objectives,
    [property: JsonPropertyName("cannibal")] CannibalProgress? Cannibal = null,
    [property: JsonPropertyName("protected_offspring")] bool? ProtectedOffspring = null,
    [property: JsonPropertyName("leviathan")] LeviathanProgress? Leviathan = null)
{
    public bool IsBetweenTrials => Status == "intermission";
    public bool IsFinished => Status is "won" or "lost" or "invalid";
}

public sealed record NurseryObjectives(
    [property: JsonPropertyName("native_light_shifted")] bool NativeLightShifted,
    [property: JsonPropertyName("light_entry_tick")] ulong? LightEntryTick,
    [property: JsonPropertyName("pre_birth_solar_energy")] ulong PreBirthSolarEnergy,
    [property: JsonPropertyName("first_natural_birth_tick")] ulong? FirstNaturalBirthTick,
    [property: JsonPropertyName("peak_family_alive")] int PeakFamilyAlive,
    [property: JsonPropertyName("sustained_cycles")] ulong SustainedCycles);

public sealed record CannibalProgress(
    [property: JsonPropertyName("arm")] string Arm,
    [property: JsonPropertyName("horizon")] int Horizon,
    [property: JsonPropertyName("parent_impacts_on_target")] int ImpactsOnTarget,
    [property: JsonPropertyName("paid_returns")] int PaidReturns,
    [property: JsonPropertyName("rival_release_hits")] int RivalHits);

public sealed record LeviathanProgress(
    [property: JsonPropertyName("tick_limit")] ulong TickLimit,
    [property: JsonPropertyName("opponent_vitals")] LeviathanVitals? Opponent,
    [property: JsonPropertyName("first_payment_tick")] ulong? FirstPaymentTick);

public sealed record LeviathanVitals(
    [property: JsonPropertyName("energy")] int Energy,
    [property: JsonPropertyName("shell")] int Shell);
