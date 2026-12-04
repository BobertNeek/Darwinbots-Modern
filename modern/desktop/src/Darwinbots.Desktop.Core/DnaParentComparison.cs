using System.Text.Json;

namespace Darwinbots.Desktop.Core;

public readonly record struct DnaCellIdentity(OrganismKey Key, ulong AbsoluteId, ulong SimulationId)
{
    public static DnaCellIdentity? From(OrganismSnapshot? cell) =>
        cell is { Exists: true, IsCorpse: false, IsHidden: false, UniqueId: > 0 }
            ? new DnaCellIdentity(new OrganismKey(cell.Slot, cell.Generation), cell.UniqueId, cell.SimulationId)
            : null;
}

public enum DnaParentComparisonStatus { Unavailable, CellUnavailable, NoParent, ParentUnavailable, Compared }
public enum DnaDifferenceKind { Same, Aligned, TooLarge }
public enum DnaChangeOperation { Added, Removed, Changed }

public sealed record DnaWordAt(int Block, string Class, int Value, string Label);
public sealed record DnaChange(DnaChangeOperation Operation, DnaWordAt? Parent, DnaWordAt? Child);
public sealed record DnaDifference(DnaDifferenceKind Kind, int TotalChanges = 0, int? FirstDifferentBlock = null,
    IReadOnlyList<DnaChange>? Rows = null);
public sealed record LiveDnaParentPair(int Cycle, DnaCellIdentity Child, DnaCellIdentity Parent, int ChildBlocks,
    int ParentBlocks, DnaDifference Difference);
public sealed record DnaParentComparison(DnaParentComparisonStatus Status, LiveDnaParentPair? Pair = null)
{
    internal static DnaParentComparison Read(JsonElement result) =>
        result.GetProperty("status").GetString() switch
        {
            "unavailable" => new(DnaParentComparisonStatus.Unavailable),
            "cell_unavailable" => new(DnaParentComparisonStatus.CellUnavailable),
            "no_parent" => new(DnaParentComparisonStatus.NoParent),
            "parent_unavailable" => new(DnaParentComparisonStatus.ParentUnavailable),
            "compared" => new(DnaParentComparisonStatus.Compared, new(
                result.GetProperty("cycle").GetInt32(),
                ReadIdentity(result.GetProperty("child")), ReadIdentity(result.GetProperty("parent")),
                result.GetProperty("child_blocks").GetInt32(), result.GetProperty("parent_blocks").GetInt32(),
                ReadDifference(result.GetProperty("difference")))),
            _ => throw new InvalidDataException("The engine returned an unknown parent DNA comparison status."),
        };

    private static DnaCellIdentity ReadIdentity(JsonElement value) => new(
        new OrganismKey(value.GetProperty("slot").GetUInt32(), value.GetProperty("generation").GetUInt32()),
        value.GetProperty("absolute_id").GetUInt64(), value.GetProperty("simulation_id").GetUInt64());

    private static DnaDifference ReadDifference(JsonElement value) => value.GetProperty("kind").GetString() switch
    {
        "same" => new(DnaDifferenceKind.Same),
        "too_large" => new(DnaDifferenceKind.TooLarge, FirstDifferentBlock: value.GetProperty("first_different_block").GetInt32()),
        "aligned" => new(DnaDifferenceKind.Aligned, TotalChanges: value.GetProperty("total_changes").GetInt32(),
            Rows: value.GetProperty("shown").EnumerateArray().Select(ReadChange).ToArray()),
        _ => throw new InvalidDataException("The engine returned an unknown DNA difference."),
    };

    private static DnaChange ReadChange(JsonElement value) => value.GetProperty("operation").GetString() switch
    {
        "added" => new(DnaChangeOperation.Added, null, ReadWord(value.GetProperty("child"))),
        "removed" => new(DnaChangeOperation.Removed, ReadWord(value.GetProperty("parent")), null),
        "changed" => new(DnaChangeOperation.Changed, ReadWord(value.GetProperty("parent")), ReadWord(value.GetProperty("child"))),
        _ => throw new InvalidDataException("The engine returned an unknown DNA change."),
    };

    private static DnaWordAt ReadWord(JsonElement value)
    {
        var word = value.GetProperty("word");
        return new(value.GetProperty("block").GetInt32(), word.GetProperty("class").GetString()!,
            word.GetProperty("value").GetInt32(), value.GetProperty("label").GetString()!);
    }
}
