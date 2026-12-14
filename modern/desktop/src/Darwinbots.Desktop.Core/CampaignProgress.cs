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
    [property: JsonPropertyName("extraction_limit")] ulong ExtractionLimit = 0,
    [property: JsonPropertyName("fen")] DividedFenProgress? Fen = null,
    [property: JsonPropertyName("deadline")] ulong Deadline = 0,
    [property: JsonPropertyName("min_survivors")] int MinimumSurvivors = 0,
    [property: JsonPropertyName("viruses_observed")] ulong VirusesObserved = 0,
    [property: JsonPropertyName("max_slime")] int MaxSlime = 0,
    [property: JsonPropertyName("peak_hardened_ties")] int PeakHardenedTies = 0,
    [property: JsonPropertyName("protected_cells")] int ProtectedCells = 0,
    [property: JsonPropertyName("required_slime")] int RequiredSlime = 0,
    [property: JsonPropertyName("vectors")] int Vectors = 0)
{
    public bool IsBetweenTrials => Status == "intermission";
    public bool IsFinished => Status is "won" or "lost" or "invalid";
    public bool CanRefitStage => Status != "invalid" && NextAction is
        ("enter_contested_lane" or "retry_contested_lane" or "enter_armored_channel" or "retry_armored_channel");
}

public sealed record DividedFenProgress(
    [property: JsonPropertyName("phase")] string Phase,
    [property: JsonPropertyName("west_living")] int WestLiving,
    [property: JsonPropertyName("east_living")] int EastLiving = 0,
    [property: JsonPropertyName("west_reserve")] ulong WestReserve = 0,
    [property: JsonPropertyName("east_reserve")] ulong EastReserve = 0,
    [property: JsonPropertyName("west_charge")] ulong WestCharge = 0,
    [property: JsonPropertyName("east_charge")] ulong EastCharge = 0,
    [property: JsonPropertyName("crate_energy")] ulong CrateEnergy = 0,
    [property: JsonPropertyName("west_packed")] ulong WestPacked = 0,
    [property: JsonPropertyName("east_packed")] ulong EastPacked = 0,
    [property: JsonPropertyName("west_draw_size")] ulong WestDrawSize = 0,
    [property: JsonPropertyName("east_draw_size")] ulong EastDrawSize = 0,
    [property: JsonPropertyName("west_crates")] int WestCrates = 0,
    [property: JsonPropertyName("east_crates")] int EastCrates = 0,
    [property: JsonPropertyName("crates_per_bank")] int CratesPerBank = 0,
    [property: JsonPropertyName("migrant_energy")] int MigrantEnergy = 0,
    [property: JsonPropertyName("trims")] int Trims = 0,
    [property: JsonPropertyName("distance")] double Distance = 0,
    [property: JsonPropertyName("lamp_east")] bool LampEast = false,
    [property: JsonPropertyName("local_birth")] bool LocalBirth = false,
    [property: JsonPropertyName("retry_available")] bool RetryAvailable = false,
    [property: JsonPropertyName("refuel_available")] bool RefuelAvailable = false,
    [property: JsonPropertyName("west_pigment")] int WestPigment = 0,
    [property: JsonPropertyName("east_pigment")] int EastPigment = 0,
    [property: JsonPropertyName("west_treatments")] int WestTreatments = 0,
    [property: JsonPropertyName("east_treatments")] int EastTreatments = 0,
    [property: JsonPropertyName("treatment_limit")] int TreatmentLimit = 0,
    [property: JsonPropertyName("treatment_cost")] ulong TreatmentCost = 0,
    [property: JsonPropertyName("migrant_slot")] uint? MigrantSlot = null,
    [property: JsonPropertyName("migrant_generation")] uint? MigrantGeneration = null,
    [property: JsonPropertyName("west_edge")] float WestEdge = 0,
    [property: JsonPropertyName("station_x")] float StationX = 0,
    [property: JsonPropertyName("east_edge")] float EastEdge = 0,
    [property: JsonPropertyName("route")] string? Route = null,
    [property: JsonPropertyName("west_available")] ulong WestAvailable = 0,
    [property: JsonPropertyName("east_available")] ulong EastAvailable = 0);

public sealed record DividedFenAction(
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("donor")] OrganismKey? Donor = null,
    [property: JsonPropertyName("route")] string? Route = null,
    [property: JsonPropertyName("bank")] string? Bank = null);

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
