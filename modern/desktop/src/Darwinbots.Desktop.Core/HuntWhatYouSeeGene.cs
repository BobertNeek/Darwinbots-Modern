namespace Darwinbots.Desktop.Core;

public enum WorkshopShot
{
    Energy,
    Body,
}

public sealed record HuntWhatYouSeeGene(int ShotProximity, int ApproachThrust, WorkshopShot Shot)
{
    public string CompileClassicRpn(FamilyRecognitionGene? familyRecognition = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(ShotProximity, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(ShotProximity, 32_000);
        ArgumentOutOfRangeException.ThrowIfLessThan(ApproachThrust, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(ApproachThrust, 60);
        int shotCommand = Shot switch
        {
            WorkshopShot.Energy => -1,
            WorkshopShot.Body => -6,
            _ => throw new ArgumentOutOfRangeException(nameof(Shot)),
        };
        var guard = familyRecognition is null ? "" : "\n  " + familyRecognition.FocusedTargetCondition(lookingForFamily: false);

        return FormattableString.Invariant($"""
            ' Match the focused cell's motion and approach.
            cond
              *.eye5 0 >{guard}
            start
              *.refveldx .dx store
              *.refvelup {ApproachThrust} add .up store
            stop

            ' Fire in range and stop closing.
            cond
              *.eye5 {ShotProximity} >={guard}
            start
              {shotCommand} .shoot store
              *.refvelup .up store
            stop
            """);
    }
}
