using System.Text.Json;
using Darwinbots.Desktop.Core;

namespace Darwinbots.Desktop.Services;

/// <summary>Local clear marks belong to the particular mission package that earned them.</summary>
internal sealed class MissionJournal
{
    private readonly string? _path;
    private sealed record Founder(string Name, string Dna, uint Color, bool Vegetable, int Energy);
    private sealed record Mark(string Revision, Founder? Winner = null);
    private readonly Dictionary<string, Mark> _cleared = [];

    public MissionJournal(IDesktopStorageService storage)
    {
        if (storage is not AvaloniaDesktopStorageService disk) return;
        _path = disk.MissionJournalPath;
        if (!File.Exists(_path)) return;
        try
        {
            _cleared = JsonSerializer.Deserialize<Dictionary<string, Mark>>(File.ReadAllText(_path)) ?? [];
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            _path = null;
            Error = "Mission marks couldn’t be read. You can still play every mission.";
        }
    }

    public string? Error { get; private set; }
    private const string BloomId = "first-bloom";
    public bool HasBloomed => _cleared.GetValueOrDefault(BloomId)?.Revision == "1";

    // Only expose exact winning programs from installed, matching mission packages.
    public IReadOnlyList<HallOfFameSpecimen> Winners(IEnumerable<CampaignMission> missions)
    {
        var entries = new List<HallOfFameSpecimen>();
        foreach (var mission in missions)
        {
            if (!HasCleared(mission) || _cleared[mission.Id].Winner is not { } winner
                || string.IsNullOrWhiteSpace(winner.Name) || string.IsNullOrWhiteSpace(winner.Dna)) continue;
            entries.Add(new HallOfFameSpecimen("winner-" + mission.Id, winner.Name, "you", "Mission winner",
                mission.Title, winner.Color, winner.Vegetable,
                $"Your winning founder from {mission.Title}. Release a copy to see how it fares in open water.",
                "This is the DNA you took into the winning round. After release, select Edit DNA to try a variation.",
                null, winner.Dna) { FounderEnergy = Math.Clamp(winner.Energy, 1, 32_000) });
        }
        return entries;
    }

    public void MarkBloomed()
    {
        if (HasBloomed) return;
        _cleared[BloomId] = new("1");
        Write();
    }

    public bool HasCleared(CampaignMission mission) =>
        mission.ExpectedSha256 is { } hash && _cleared.TryGetValue(mission.Id, out var saved)
        && string.Equals(hash, saved?.Revision, StringComparison.OrdinalIgnoreCase);

    public void MarkCleared(CampaignMission mission, SpeciesImport? draft = null)
    {
        if (mission.ExpectedSha256 is not { } hash) return;
        if (draft is null && HasCleared(mission)) return;
        var mark = new Mark(hash, draft is null ? null
            : new Founder(draft.Name, draft.Dna, draft.Color, draft.Vegetable, draft.InitialEnergy));
        if (_cleared.GetValueOrDefault(mission.Id) == mark) return;
        _cleared[mission.Id] = mark;
        Write();
    }

    private void Write()
    {
        if (_path is null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(_path + ".new", JsonSerializer.Serialize(_cleared));
            File.Move(_path + ".new", _path, overwrite: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Error = "Challenge cleared. The mark couldn’t be saved to this profile.";
        }
    }
}
