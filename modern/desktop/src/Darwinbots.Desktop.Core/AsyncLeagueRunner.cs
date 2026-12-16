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
    int Draws = 0)
{
    public bool IsVegetable { get; init; }
}

public sealed record LeagueGameOutcome(
    int GameNumber,
    ulong Seed,
    string? WinnerId,
    ulong Cycles,
    int LeftPopulation,
    int RightPopulation,
    long LeftReserves = 0,
    long RightReserves = 0);

public sealed record LeagueFrame(
    int GameNumber, EngineSnapshot Snapshot, int LeftPopulation, int RightPopulation,
    long LeftReserves, long RightReserves);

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
    public const uint ChallengerColor = 0xff68e4ff;
    public const uint DefenderColor = 0xffffa562;
    public const int StartingCells = 6;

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
        CancellationToken cancellationToken = default,
        IProgress<LeagueFrame>? frames = null,
        TimeSpan frameInterval = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(bestOf);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxCyclesPerGame);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(stepBatch);
        if (left.Id == right.Id) throw new ArgumentException("Choose two different entrants.");
        if ((ValidateEntrant(division, left) ?? ValidateEntrant(division, right)) is { } error)
            throw new ArgumentException(error);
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
            progress?.Report($"Game {gameIndex} of {bestOf}   ·   {left.Name}  {leftWins} – {rightWins}  {right.Name}");

            var outcome = await Task.Run(() => RunSingleGameAsync(
                engineFactory, division, left, right, plantDna, gameIndex, seed, maxCyclesPerGame, stepBatch, cancellationToken, frames, frameInterval),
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

    private static async Task<LeagueGameOutcome> RunSingleGameAsync(
        IEngineClientFactory factory,
        LeagueDivision division,
        LeagueEntrant left,
        LeagueEntrant right,
        string plantDna,
        int gameNumber,
        ulong seed,
        int maxCycles,
        int stepBatch,
        CancellationToken cancellationToken,
        IProgress<LeagueFrame>? frames,
        TimeSpan frameInterval)
    {
        // Switch starting positions and execution order between games. Entrant colours
        // and the scoreboard always follow the player, independent of spawn order.
        var challenger = new SpeciesImport(left.Name, left.Dna, left.IsVegetable, ChallengerColor, StartingCells, 4_500, 0, false, 0f);
        var defender = new SpeciesImport(right.Name, right.Dna, right.IsVegetable, DefenderColor, StartingCells, 4_500, 0, false, 0f);
        var swapped = gameNumber % 2 == 0;
        var setup = new WorldSetupOptions
        {
            Backend = "Cpu",
            Seed = seed,
            WorldWidth = 4_200f,
            WorldHeight = 2_500f,
            PopulationCapacity = 64,
            // Allow each photosynthetic entrant to start and split alongside the neutral algae.
            VegetablePopulationCap = 12 + 2 * StartingCells * ((left.IsVegetable ? 1 : 0) + (right.IsVegetable ? 1 : 0)),
            Vegetation = Db2VegetationOptions.Default with
            {
                MinimumChloroplastEquivalents = 8, RepopulationAmount = 2, RepopulationCooldown = 30,
            },
            TiesEnabled = division != LeagueDivision.F2,
            Species =
            [
                new("Alga", plantDna, true, 0xff6bab65, 10, 2_500, 6, true, 0f),
                swapped ? defender : challenger,
                swapped ? challenger : defender,
            ],
        };

        using var engine = factory.Create(setup);
        // Factory creation configures the world only. Species 0 is reserved by
        // the native engine, so resolve the IDs against the actual import offset.
        var firstId = (uint)engine.Snapshot().Species.Count;
        engine.ImportSpeciesBatch(setup.Species);
        var leftId = firstId + (swapped ? 2u : 1u);
        var rightId = firstId + (swapped ? 1u : 2u);
        var snapshot = engine.Snapshot();
        var counts = CountEntrants(snapshot, leftId, rightId);
        if (counts.LeftCount != StartingCells || counts.RightCount != StartingCells)
            throw new InvalidOperationException("Both entrants must start at full strength. The match was discarded.");
        frames?.Report(new(gameNumber, snapshot, counts.LeftCount, counts.RightCount, counts.LeftEnergy, counts.RightEnergy));
        ulong cycles = 0;

        while (cycles < (ulong)maxCycles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var started = System.Diagnostics.Stopwatch.GetTimestamp();
            var step = (uint)Math.Min(stepBatch, maxCycles - (int)cycles);
            engine.Tick(step);
            snapshot = engine.Snapshot();
            if (snapshot.Tick <= cycles)
                throw new InvalidOperationException("The match clock stopped. The match was discarded.");
            cycles = snapshot.Tick;
            counts = CountEntrants(snapshot, leftId, rightId);
            if (frames is not null && frameInterval > TimeSpan.Zero)
            {
                var remaining = frameInterval - System.Diagnostics.Stopwatch.GetElapsedTime(started);
                if (remaining > TimeSpan.Zero) await Task.Delay(remaining, cancellationToken).ConfigureAwait(false);
            }
            frames?.Report(new(gameNumber, snapshot, counts.LeftCount, counts.RightCount, counts.LeftEnergy, counts.RightEnergy));
            if (counts.LeftCount == 0 || counts.RightCount == 0) break;
        }

        var (finalLeft, finalRight, leftEnergy, rightEnergy) = counts;
        string? winnerId = null;
        if (finalLeft > 0 && finalRight == 0) winnerId = left.Id;
        else if (finalRight > 0 && finalLeft == 0) winnerId = right.Id;
        else if (finalLeft != finalRight) winnerId = finalLeft > finalRight ? left.Id : right.Id;
        else if (leftEnergy != rightEnergy) winnerId = leftEnergy > rightEnergy ? left.Id : right.Id;

        return new LeagueGameOutcome(gameNumber, seed, winnerId, cycles, finalLeft, finalRight, leftEnergy, rightEnergy);
    }

    private static (int LeftCount, int RightCount, long LeftEnergy, long RightEnergy) CountEntrants(EngineSnapshot snapshot, uint leftId, uint rightId)
    {
        int leftCount = 0, rightCount = 0;
        long leftEnergy = 0, rightEnergy = 0;
        foreach (var bot in snapshot.Organisms)
        {
            if (!bot.Exists || bot.IsCorpse || bot.IsHidden) continue;
            if (bot.Species == leftId)
            {
                leftCount++;
                leftEnergy += bot.Energy + bot.Body * 10L;
            }
            else if (bot.Species == rightId)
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
