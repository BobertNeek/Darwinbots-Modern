namespace Darwinbots.Desktop.Core;

public enum WorkshopTieMode
{
    Drain,
    Share,
}

public sealed record TieLeechGene(int EnergyPerTick, WorkshopTieMode Mode)
{
    // Birth ties and incoming ties use engine-assigned ports. Use a fixed,
    // separate port so this card only transfers through a tie it created.
    private const int WorkshopPort = 73;

    public string CompileClassicRpn(FamilyRecognitionGene? familyRecognition = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(EnergyPerTick, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(EnergyPerTick, 1_000);
        var (amount, reserve) = Mode switch
        {
            WorkshopTieMode.Drain => (-EnergyPerTick, ""),
            WorkshopTieMode.Share => (EnergyPerTick, FormattableString.Invariant($"\n  *.nrg {2 * EnergyPerTick} >")),
            _ => throw new ArgumentOutOfRangeException(nameof(Mode)),
        };
        var guard = familyRecognition ?? new FamilyRecognitionGene();

        return FormattableString.Invariant($"""
            ' Make one tie and wait for the native bond to harden.
            cond
              *.numties 0 =
              *.eye5 0 >
              {guard.FocusedTargetCondition(lookingForFamily: Mode == WorkshopTieMode.Share)}
            start
              {WorkshopPort} .tie store
            stop

            ' Transfer energy through the hardened bond.
            cond
              *.tiepres {WorkshopPort} =
              *.multi 0 >{reserve}
            start
              {WorkshopPort} .tienum store
              -1 .tieloc store
              {amount} .tieval store
            stop
            """);
    }
}
