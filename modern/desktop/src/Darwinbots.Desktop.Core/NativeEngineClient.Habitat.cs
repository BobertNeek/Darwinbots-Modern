namespace Darwinbots.Desktop.Core;

/// <summary>One living cell's sensory input and optional change in reserves or inherited program.</summary>
public readonly record struct HabitatInput(OrganismKey Cell, int Bearing, int? Energy = null, string? Dna = null);

public sealed partial class NativeEngineClient
{
    // Commit the whole feeding interval against the same slot generations. A stale
    // handle must not leave half a family fed or overwrite a newborn's memory.
    public void ApplyHabitatInputs(ushort address, IReadOnlyList<HabitatInput> inputs, IReadOnlyList<OrganismKey> removed)
    {
        var commands = new List<object>(2 * inputs.Count + 1);
        if (removed.Count != 0)
            commands.Add(new { type = "remove_many", organisms = removed.Select(o => new { slot = o.Slot, generation = o.Generation }).ToArray() });
        foreach (var input in inputs)
        {
            var (slot, generation) = input.Cell;
            if (input.Dna is { } dna)
                commands.Add(new { type = "replace_dna", slot, generation, dna });
            if (input.Energy is { } energy)
                commands.Add(new { type = "set_organism_energy", slot, generation, energy });
            commands.Add(new { type = "set_organism_memory", slot, generation, address, value = input.Bearing });
        }
        if (commands.Count > 0)
            ExecuteBatch(new { version = 1, commands }, "apply habitat inputs");
    }
}
