using System.Text.Json;
using Darwinbots.Desktop.Services;

namespace Darwinbots.Desktop.Survival;

internal sealed class SurvivalJournal
{
    private readonly string? _path;
    private readonly Dictionary<string, int> _best = [];
    public string? Error { get; private set; }

    public SurvivalJournal(IDesktopStorageService storage)
        : this((storage as AvaloniaDesktopStorageService)?.SurvivalJournalPath) { }

    internal SurvivalJournal(string? path)
    {
        if (path == null) return;
        try
        {
            if (File.Exists(path))
                _best = JsonSerializer.Deserialize<Dictionary<string, int>>(File.ReadAllText(path))
                    ?? throw new JsonException();
            _path = path;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Error = "Couldn’t read personal bests. Records will stay in this session.";
        }
    }

    // Preserve meal-based bests without mixing in times from the old fasting rule.
    public static string Key(Strategy strategy, Method method) =>
        method == Method.Build ? $"build/{strategy}/Meals" : $"evolve/{strategy}";

    public int Best(string key) => Math.Max(0, _best.GetValueOrDefault(key));

    public void Finish(string key, int score)
    {
        var best = Best(key);
        if (score <= 0 || best > 0 && score >= best) return;
        _best[key] = score;
        if (_path == null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(_path + ".new", JsonSerializer.Serialize(_best));
            File.Move(_path + ".new", _path, true);
            Error = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Error = "Couldn’t save personal bests. Records will stay in this session.";
        }
    }
}
