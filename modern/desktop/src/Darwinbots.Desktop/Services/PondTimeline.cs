using System.Globalization;
using Darwinbots.Desktop.Core;

namespace Darwinbots.Desktop.Services;

internal readonly record struct PondSample(
    ulong Cycle, int Animals, int Plants, ulong Births, ulong Deaths, long Energy, ulong Mutations);

// Keep only numbers from frames the player has visited. An edit at the same
// cycle replaces that point. A rewind drops the abandoned future.
internal sealed class PondTimeline
{
    private readonly PondSample[] _samples = new PondSample[360];
    private int _first;
    internal int Count { get; private set; }
    internal PondSample this[int index] => index >= 0 && index < Count
        ? _samples[(_first + index) % _samples.Length] : throw new ArgumentOutOfRangeException(nameof(index));

    internal void Record(EngineSnapshot snapshot)
    {
        var animals = 0;
        var plants = 0;
        long energy = 0;
        foreach (var cell in snapshot.Organisms)
        {
            if (!cell.Exists || cell.IsCorpse || cell.IsHidden) continue;
            if (cell.Vegetable) plants++;
            else animals++;
            energy += cell.Energy;
        }
        while (Count > 0 && snapshot.Tick <= this[Count - 1].Cycle) Count--;
        if (Count == _samples.Length)
        {
            _first = (_first + 1) % _samples.Length;
            Count--;
        }
        _samples[(_first + Count) % _samples.Length] = new(snapshot.Tick, animals, plants,
            snapshot.Stats.Births, snapshot.Stats.Deaths, energy, snapshot.Stats.Mutations);
        Count++;
    }

    internal string Export()
    {
        var csv = new System.Text.StringBuilder("cycle,animals,plants,births,deaths,energy,mutations\n");
        for (var i = 0; i < Count; i++)
        {
            var p = this[i];
            csv.AppendLine(string.Create(CultureInfo.InvariantCulture, $"{p.Cycle},{p.Animals},{p.Plants},{p.Births},{p.Deaths},{p.Energy},{p.Mutations}"));
        }
        return csv.ToString();
    }
}
