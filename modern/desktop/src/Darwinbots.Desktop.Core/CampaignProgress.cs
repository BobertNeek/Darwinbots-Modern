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
    [property: JsonPropertyName("leviathan")] LeviathanProgress? Leviathan = null,
    [property: JsonPropertyName("nursery_culture")] NurseryCultureProgress? Culture = null,
    [property: JsonPropertyName("stage")] string? Stage = null,
    [property: JsonPropertyName("next_action")] string? NextAction = null,
    [property: JsonPropertyName("required_returns")] int RequiredReturns = 1,
    [property: JsonPropertyName("extraction")] CampaignExtractionProgress? Extraction = null,
    [property: JsonPropertyName("extraction_limit")] ulong ExtractionLimit = 0)
{
    public bool IsBetweenTrials => Status == "intermission";
    public bool IsFinished => Status is "won" or "lost" or "invalid";
    public bool CanRefitStage => Status != "invalid" && NextAction is
        ("enter_contested_lane" or "retry_contested_lane" or "enter_armored_channel" or "retry_armored_channel");
}

public sealed record CampaignExtractionProgress(
    [property: JsonPropertyName("destination_x")] double DestinationX,
    [property: JsonPropertyName("player_x")] double PlayerX,
    [property: JsonPropertyName("energy")] int Energy);

public sealed record NurseryCultureProgress(
    [property: JsonPropertyName("phase")] string Phase,
    [property: JsonPropertyName("phase_ticks")] ulong PhaseTicks,
    [property: JsonPropertyName("phase_limit")] ulong PhaseLimit,
    [property: JsonPropertyName("living")] int Living,
    [property: JsonPropertyName("target_population")] int TargetPopulation,
    [property: JsonPropertyName("reserve_recovered")] ulong ReserveRecovered,
    [property: JsonPropertyName("reserve_required")] ulong ReserveRequired,
    [property: JsonPropertyName("extra_upkeep")] int ExtraUpkeep,
    [property: JsonPropertyName("new_births")] int NewBirths);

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
    [property: JsonPropertyName("first_payment_tick")] ulong? FirstPaymentTick,
    [property: JsonPropertyName("tie_present")] bool TiePresent = false,
    [property: JsonPropertyName("counterpoison_hit")] bool CounterpoisonHit = false);

public sealed record LeviathanVitals(
    [property: JsonPropertyName("energy")] int Energy,
    [property: JsonPropertyName("shell")] int Shell);
