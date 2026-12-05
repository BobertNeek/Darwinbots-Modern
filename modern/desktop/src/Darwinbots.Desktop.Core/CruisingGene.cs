namespace Darwinbots.Desktop.Core;

public sealed record CruisingGene(int Thrust, int TurnStrength)
{
    public string CompileClassicRpn() => CompileClassicRpn(null, hunting: true);

    internal string CompileClassicRpn(FamilyRecognitionGene? family, bool hunting)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(Thrust, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(Thrust, 60);
        ArgumentOutOfRangeException.ThrowIfLessThan(TurnStrength, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(TurnStrength, 140);

        var steer = family is null ? "*.eye5 0 =" :
            "*.eye5 0 =" + "\n  " + family.FocusedTargetCondition(lookingForFamily: true) + " or";
        var movement = FormattableString.Invariant($"{Thrust} .up store");
        var cruise = hunting ? string.Empty : $"start\n  {movement}\nstop\n\n";
        var idleMovement = hunting ? movement + "\n  " : string.Empty;
        return FormattableString.Invariant($"""
            {cruise}' Turn toward the stronger side while no prey is centered.
            cond
              {steer}
            start
              {idleMovement}*.eye9 4 div *.eye8 4 div add *.eye7 4 div add *.eye6 4 div add
              *.eye1 4 div *.eye2 4 div add *.eye3 4 div add *.eye4 4 div add
              sub sgn {TurnStrength} mult .aimdx store
            stop
            """);
    }
}
