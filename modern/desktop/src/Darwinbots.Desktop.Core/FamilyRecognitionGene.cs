namespace Darwinbots.Desktop.Core;

/// <summary>Recognizes a focused neighbor by eye usage or a shared visual signal.</summary>
public sealed record FamilyRecognitionGene(int? SignalCode = null)
{
    public string CompileClassicRpn()
    {
        if (SignalCode is not { } signal) return string.Empty;
        ValidateSignal(signal);
        return FormattableString.Invariant($"""
            ' Broadcast the family signal to nearby cells.
            start
              {signal} .out1 store
            stop
            """);
    }

    internal string FocusedTargetCondition(bool lookingForFamily)
    {
        var comparison = lookingForFamily ? "=" : "!=";
        if (SignalCode is not { } signal) return $"*.refeye *.myeye {comparison}";
        ValidateSignal(signal);
        return FormattableString.Invariant($"*.in1 {signal} {comparison}");
    }

    private static void ValidateSignal(int signal)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(signal, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(signal, 32_000);
    }
}
