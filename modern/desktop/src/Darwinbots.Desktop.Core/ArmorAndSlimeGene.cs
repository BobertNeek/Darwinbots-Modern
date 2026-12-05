namespace Darwinbots.Desktop.Core;

public sealed record ArmorAndSlimeGene(int ShellTarget, int SlimeTarget, int EnergyReserve)
{
    public string CompileClassicRpn()
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(ShellTarget, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(ShellTarget, 3_000);
        ArgumentOutOfRangeException.ThrowIfLessThan(SlimeTarget, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(SlimeTarget, 3_000);
        ArgumentOutOfRangeException.ThrowIfLessThan(EnergyReserve, 100);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(EnergyReserve, 24_000);

        return FormattableString.Invariant($"""
            ' Maintain armor and the outer membrane when energy is available.
            cond
              *.nrg {EnergyReserve} >
              *.shell {ShellTarget} <
            start
              10 .mkshell store
            stop

            cond
              *.nrg {EnergyReserve} >
              *.slime {SlimeTarget} <
            start
              10 .mkslime store
            stop
            """);
    }
}
