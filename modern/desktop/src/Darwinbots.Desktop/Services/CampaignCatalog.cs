using System.Security.Cryptography;
using System.Text.Json;

namespace Darwinbots.Desktop.Services;

internal sealed record CampaignMission(
    string Id,
    string Title,
    string Brief,
    string Objective,
    string? Restrictions,
    string? Checkpoint,
    string? ExpectedSha256,
    string? UnavailableReason,
    string? Rules = null)
{
    public bool CanStart => UnavailableReason is null;
    public bool IsTutorial => Id is "nursery" or "cannibal" or "leviathan";
    public string NativeScenario => Rules ?? Id;

    public async Task<byte[]> ReadCheckpointAsync(CancellationToken cancellationToken)
    {
        if (!CanStart || Checkpoint is null || ExpectedSha256 is null)
            throw new InvalidOperationException("This mission is awaiting qualification.");

        var bytes = await File.ReadAllBytesAsync(Checkpoint, cancellationToken);
        if (!bytes.AsSpan().StartsWith("DB3S"u8)
            || !Convert.ToHexString(SHA256.HashData(bytes)).Equals(ExpectedSha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The campaign checkpoint failed verification.");
        return bytes;
    }
}

internal static class CampaignCatalog
{
    private static readonly (string Id, string Title, string Brief, string Objective)[] Missions =
    [
        ("nursery", "The Nursery", "Build a cell that can turn light into a growing family.",
            "Establish a self-sustaining family in the illuminated pond."),
        ("cannibal", "The Cannibal Problem", "Teach a hunter to recognize its own offspring.",
            "Spare your offspring, then feed on a stranger while a rival competes for it."),
        ("leviathan", "The Armored Leviathan", "Feed past an opponent’s heavy shell and poison.",
            "Use a feeding tie to drain the armored strain and survive."),
        ("pandemic", "Pandemic", "Keep your colony alive through an outbreak. A coat of slime can protect a cell from infection.",
            "Protect 2 cells with 100 slime for 180 consecutive cycles, or eliminate the outbreak with 2 survivors."),
        ("symbiosis", "Symbiosis (Multibot)", "Link your cells into one organism strong enough to ride the current.",
            "Form a hardened multibot tie and hold your colony together for 40 ticks inside the jet stream."),
        ("divided_fen", "The Divided Fen", "Two colonies share a single lamp. Establish the source, guide a daughter through the shallows, and support both banks.",
            "Bring the two settlements into production and ship two energy samples from each bank."),
    ];

    public static IReadOnlyList<CampaignMission> Read(string directory) =>
        Missions.Select(mission => ReadMission(directory, mission)).ToArray();

    private static CampaignMission ReadMission(
        string directory, (string Id, string Title, string Brief, string Objective) mission)
    {
        // A release package includes this manifest only after the fixture has
        // passed the independent evaluator. Merely finding a DB3S does not unlock it.
        var missionDirectory = Path.Combine(directory, mission.Id);
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(missionDirectory, "mission.json")));
            var manifest = document.RootElement;
            if (manifest.GetProperty("version").GetInt32() != 1
                || manifest.GetProperty("id").GetString() != mission.Id)
                return Unavailable("This mission package is incompatible.");
            if (!manifest.TryGetProperty("qualification", out var qualification)
                || qualification.GetString() != "qualified")
                return Unavailable("Awaiting scenario qualification.");
            var sha256 = manifest.GetProperty("sha256").GetString();
            var checkpointName = manifest.GetProperty("checkpoint").GetString();
            var objective = manifest.GetProperty("objective").GetString();
            var restrictions = manifest.GetProperty("restrictions").GetString();
            var rules = manifest.TryGetProperty("rules", out var rulesValue) ? rulesValue.GetString() : null;
            var expectedRules = mission.Id switch
            {
                "nursery" => "nursery_culture",
                "pandemic" => "pandemic",
                "symbiosis" => "symbiosis",
                "divided_fen" => "divided_fen",
                _ => mission.Id + "_fieldwork",
            };
            if (rules is not null && rules != expectedRules)
                return Unavailable("This mission package uses unsupported rules.");
            if (sha256 is not { Length: 64 } || !sha256.All(Uri.IsHexDigit)
                || string.IsNullOrWhiteSpace(checkpointName)
                || checkpointName.IndexOfAny(['/', '\\', ':']) >= 0
                || !checkpointName.EndsWith(".db3s", StringComparison.OrdinalIgnoreCase)
                || string.IsNullOrWhiteSpace(objective) || string.IsNullOrWhiteSpace(restrictions))
                return Unavailable("This mission package is incomplete.");

            var checkpoint = Path.Combine(missionDirectory, checkpointName);
            return File.Exists(checkpoint)
                ? new(mission.Id, mission.Title, mission.Brief, objective, restrictions, checkpoint, sha256, null, rules)
                : Unavailable("The verified checkpoint is missing.");
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            return Unavailable("Awaiting scenario qualification.");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException
            or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return Unavailable("This mission package could not be read.");
        }

        CampaignMission Unavailable(string reason) =>
            new(mission.Id, mission.Title, mission.Brief, mission.Objective, null, null, null, reason);
    }
}
