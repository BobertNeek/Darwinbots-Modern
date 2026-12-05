namespace Darwinbots.Desktop.Core;

public sealed record CruisingGene(int Thrust, int TurnStrength)
{
    public string CompileClassicRpn()
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(Thrust, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(Thrust, 60);
        ArgumentOutOfRangeException.ThrowIfLessThan(TurnStrength, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(TurnStrength, 140);

        return FormattableString.Invariant($"""
            ' Cruise when the center eye is free and turn toward the stronger side.
            cond
              *.eye5 0 =
            start
              {Thrust} .up store
              *.eye9 4 div *.eye8 4 div add *.eye7 4 div add *.eye6 4 div add
              *.eye1 4 div *.eye2 4 div add *.eye3 4 div add *.eye4 4 div add
              sub sgn {TurnStrength} mult .aimdx store
            stop
            """);
    }
}
