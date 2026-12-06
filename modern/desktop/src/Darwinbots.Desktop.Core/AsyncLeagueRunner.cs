namespace Darwinbots.Desktop.Core;

public enum LeagueDivision
{
    F1,
    F2,
    Shortbot,
    Multibot,
}

public sealed record LeagueEntrant(
    string Id,
    string Name,
    string Dna,
    uint ColorArgb = 0xff38bdf8,
    double Elo = 1200.0,
    int Wins = 0,
    int Losses = 0,
    int Draws = 0);

public sealed record LeagueGameOutcome(
    int GameNumber,
    ulong Seed,
    string? WinnerId,
    ulong Cycles,
    int LeftPopulation,
    int RightPopulation);

public sealed record LeagueMatchSummary(
    LeagueDivision Division,
    string LeftId,
    string LeftName,
    string RightId,
    string RightName,
    string? WinnerId,
    int LeftWins,
    int RightWins,
    int Draws,
    double LeftEloDelta,
    double RightEloDelta,
    IReadOnlyList<LeagueGameOutcome> Games);

public static class EloCalculator
{
    public const double DefaultKFactor = 32.0;

    public static (double NewRatingA, double NewRatingB, double DeltaA, double DeltaB) Update(
        double ratingA,
        double ratingB,
        double scoreA,
        double kFactor = DefaultKFactor)
    {
        var expectedA = 1.0 / (1.0 + Math.Pow(10.0, (ratingB - ratingA) / 400.0));
        var expectedB = 1.0 - expectedA;
        var scoreB = 1.0 - scoreA;
        var deltaA = Math.Round(kFactor * (scoreA - expectedA), 1);
        var deltaB = Math.Round(kFactor * (scoreB - expectedB), 1);
        return (Math.Round(ratingA + deltaA, 1), Math.Round(ratingB + deltaB, 1), deltaA, deltaB);
    }
}

/// <summary>
/// Deterministic headless Best-of-5 auto-battler and King-of-the-Hill / Tournament ELO league runner
/// backed directly by the native Rust simulation engine.
/// </summary>
public sealed class AsyncLeagueRunner
{
    public static string? ValidateEntrant(LeagueDivision division, LeagueEntrant entrant)
    {
        if (string.IsNullOrWhiteSpace(entrant.Dna))
            return $"{entrant.Name}: DNA is empty.";
        var report = DnaStaticAnalyzer.Analyze(entrant.Dna);
        return division switch
        {
            LeagueDivision.F2 when report.UsesTies => $"{entrant.Name}: F2 prohibits tie sysvars.",
            LeagueDivision.F2 when report.UsesViruses => $"{entrant.Name}: F2 prohibits virus sysvars.",
            LeagueDivision.Shortbot when report.BasePairs > 60 =>
                $"{entrant.Name}: Shortbot limit is 60 bp (found {report.BasePairs} bp).",
            LeagueDivision.Multibot when !report.UsesTies =>
                $"{entrant.Name}: Multibot division requires tie instructions (.tie / .tieloc).",
            _ => null,
        };
    }

    public static async Task<LeagueMatchSummary> RunBestOfFiveAsync(
        LeagueDivision division,
        LeagueEntrant left,
        LeagueEntrant right,
        IEngineClientFactory? factory = null,
        int bestOf = 5,
        int maxCyclesPerGame = 1_500,
        int stepBatch = 100,
        ulong baseSeed = 77_001,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var engineFactory = factory ?? NativeEngineClientFactory.Instance;
        var winsNeeded = (bestOf / 2) + 1;
        var leftWins = 0;
        var rightWins = 0;
        var draws = 0;
        var games = new List<LeagueGameOutcome>(bestOf);

        var plantSpecimen = HallOfFameCatalog.Specimens.First(s => s.Id == "alga_minimalis");
        var plantDna = HallOfFameCatalog.ResolveDna(plantSpecimen);

        for (var gameIndex = 1; gameIndex <= bestOf; gameIndex++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (leftWins >= winsNeeded || rightWins >= winsNeeded) break;

            var seed = baseSeed + (ulong)(gameIndex * 1_009);
            progress?.Report($"{left.Name} vs {right.Name} · Game {gameIndex}/{bestOf} (seed {seed})");

            var outcome = await Task.Run(() => RunSingleGame(
                engineFactory, division, left, right, plantDna, gameIndex, seed, maxCyclesPerGame, stepBatch, cancellationToken),
                cancellationToken);
            games.Add(outcome);

            if (outcome.WinnerId == left.Id) leftWins++;
            else if (outcome.WinnerId == right.Id) rightWins++;
            else draws++;
        }

        string? winnerId = leftWins > rightWins ? left.Id : rightWins > leftWins ? right.Id : null;
        var scoreLeft = winnerId == left.Id ? 1.0 : winnerId == right.Id ? 0.0 : 0.5;
        var (_, _, deltaLeft, deltaRight) = EloCalculator.Update(left.Elo, right.Elo, scoreLeft);

        return new LeagueMatchSummary(
            division,
            left.Id,
            left.Name,
            right.Id,
            right.Name,
            winnerId,
            leftWins,
            rightWins,
            draws,
            deltaLeft,
            deltaRight,
            games);
    }

    private static LeagueGameOutcome RunSingleGame(
        IEngineClientFactory factory,
        LeagueDivision division,
        LeagueEntrant left,
        LeagueEntrant right,
        string plantDna,
        int gameNumber,
        ulong seed,
        int maxCycles,
        int stepBatch,
        CancellationToken cancellationToken)
    {
        var setup = new WorldSetupOptions
        {
            Backend = "Cpu",
            Seed = seed,
            WorldWidth = 6_000f,
            WorldHeight = 4_500f,
            PopulationCapacity = 512,
            TiesEnabled = division != LeagueDivision.F2,
            Species =
            [
                new("Alga", plantDna, true, 0xff3cb371, 14, 6_000, 10, true, 0f),
                new(left.Name, left.Dna, false, left.ColorArgb, 6, 4_500, 0, false, 0f),
                new(right.Name, right.Dna, false, right.ColorArgb, 6, 4_500, 0, false, 0f),
            ],
        };

        using var engine = factory.Create(setup);
        var snapshot = engine.Snapshot();
        ulong cycles = 0;

        while (cycles < (ulong)maxCycles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var step = (uint)Math.Min(stepBatch, maxCycles - (int)cycles);
            engine.Tick(step);
            snapshot = engine.Snapshot();
            cycles = snapshot.Tick;

            var (leftAlive, rightAlive, _, _) = CountEntrants(snapshot);
            if (leftAlive == 0 || rightAlive == 0) break;
        }

        var (finalLeft, finalRight, leftEnergy, rightEnergy) = CountEntrants(snapshot);
        string? winnerId = null;
        if (finalLeft > 0 && finalRight == 0) winnerId = left.Id;
        else if (finalRight > 0 && finalLeft == 0) winnerId = right.Id;
        else if (finalLeft != finalRight) winnerId = finalLeft > finalRight ? left.Id : right.Id;
        else if (leftEnergy != rightEnergy) winnerId = leftEnergy > rightEnergy ? left.Id : right.Id;

        return new LeagueGameOutcome(gameNumber, seed, winnerId, cycles, finalLeft, finalRight);
    }

    private static (int LeftCount, int RightCount, long LeftEnergy, long RightEnergy) CountEntrants(EngineSnapshot snapshot)
    {
        int leftCount = 0, rightCount = 0;
        long leftEnergy = 0, rightEnergy = 0;
        foreach (var bot in snapshot.Organisms)
        {
            if (!bot.Exists || bot.IsCorpse || bot.IsHidden || bot.Vegetable) continue;
            if (bot.Species == 1)
            {
                leftCount++;
                leftEnergy += bot.Energy + bot.Body * 10L;
            }
            else if (bot.Species == 2)
            {
                rightCount++;
                rightEnergy += bot.Energy + bot.Body * 10L;
            }
        }
        return (leftCount, rightCount, leftEnergy, rightEnergy);
    }

    public static IReadOnlyList<LeagueEntrant> RunKingOfTheHillUpdate(
        IReadOnlyList<LeagueEntrant> ladder,
        LeagueMatchSummary match)
    {
        var list = ladder.ToList();
        var leftIdx = list.FindIndex(e => e.Id == match.LeftId);
        var rightIdx = list.FindIndex(e => e.Id == match.RightId);
        if (leftIdx < 0 || rightIdx < 0) return list;

        var left = list[leftIdx];
        var right = list[rightIdx];
        list[leftIdx] = left with
        {
            Elo = Math.Round(left.Elo + match.LeftEloDelta, 1),
            Wins = left.Wins + (match.WinnerId == left.Id ? 1 : 0),
            Losses = left.Losses + (match.WinnerId == right.Id ? 1 : 0),
            Draws = left.Draws + (match.WinnerId is null ? 1 : 0),
        };
        list[rightIdx] = right with
        {
            Elo = Math.Round(right.Elo + match.RightEloDelta, 1),
            Wins = right.Wins + (match.WinnerId == right.Id ? 1 : 0),
            Losses = right.Losses + (match.WinnerId == left.Id ? 1 : 0),
            Draws = right.Draws + (match.WinnerId is null ? 1 : 0),
        };

        return list.OrderByDescending(e => e.Elo).ThenByDescending(e => e.Wins).ToList();
    }
}
