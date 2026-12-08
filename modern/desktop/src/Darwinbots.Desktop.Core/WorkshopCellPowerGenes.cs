namespace Darwinbots.Desktop.Core;

public enum WorkshopScentKind
{
    None = 0,
    Food = 1,
    Danger = 2,
    Home = 3,
}

/// <summary>1. Tiny Swim Hairs &amp; Food Puller (Cilia).</summary>
public sealed record SwimHairsGene(int Density, bool PullFood)
{
    public string CompileClassicRpn()
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(Density, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(Density, 3);
        var pullVal = PullFood ? 1 : 0;
        return FormattableString.Invariant($"""
            ' Grow tiny swim hairs around the edge for nimble turning and food pulling.
            cond
              *.hairs {Density} !=
              *.hairpull {pullVal} != or
            start
              {Density} .hairs store
              {pullVal} .hairpull store
            stop
            """);
    }
}

/// <summary>2. Smell &amp; Scent Trails (Pheromones).</summary>
public sealed record SmellTrailsGene(WorkshopScentKind DropKind, bool FollowFoodScents, bool AvoidDangerScents)
{
    public string CompileClassicRpn()
    {
        var parts = new List<string>(3);
        var kindCode = (int)DropKind;
        if (kindCode > 0)
        {
            parts.Add(FormattableString.Invariant($"""
                ' Leave a fading scent trail behind as you swim.
                cond
                  *.dropscent {kindCode} !=
                start
                  {kindCode} .dropscent store
                stop
                """));
        }
        if (FollowFoodScents)
        {
            parts.Add("""
                ' Sniff out nearby food trails and turn toward them.
                cond
                  *.smellfood 20 >
                  *.eye5 0 =
                start
                  *.smellturn .aimdx store
                  18 .up store
                stop
                """);
        }
        if (AvoidDangerScents)
        {
            parts.Add("""
                ' Smell danger trails and steer away quickly.
                cond
                  *.smelldanger 30 >
                start
                  *.smellturn .aimdx store
                  28 .up store
                stop
                """);
        }
        return parts.Count > 0 ? string.Join("\n\n", parts) : "' Smell trails enabled.";
    }
}

/// <summary>3. Solar Thief (Steal Plant Power).</summary>
public sealed record SolarThiefGene(bool Enabled = true)
{
    public string CompileClassicRpn() => """
        ' Steal green solar blobs from plants you bite to make bonus sunlight energy.
        cond
          *.stealsun 1 !=
        start
          1 .stealsun store
        stop
        """;
}

/// <summary>4. Hibernation Shell (Sleep Pod).</summary>
public sealed record HibernationShellGene(int SleepBelowEnergy, int WakeAboveEnergy)
{
    public string CompileClassicRpn()
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(SleepBelowEnergy, 100);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(SleepBelowEnergy, 15_000);
        ArgumentOutOfRangeException.ThrowIfLessThan(WakeAboveEnergy, 200);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(WakeAboveEnergy, 24_000);
        return FormattableString.Invariant($"""
            ' Curl up in a tough Hibernation Shell to save energy when hungry.
            cond
              *.nrg {SleepBelowEnergy} <
              *.sleep 0 =
            start
              1 .sleep store
            stop

            ' Wake back up once energy recovers above the safe level.
            cond
              *.nrg {WakeAboveEnergy} >
              *.sleep 0 !=
            start
              0 .sleep store
            stop
            """);
    }
}

/// <summary>5. Sticky Harpoon (Hook &amp; Pull Dart).</summary>
public sealed record StickyHarpoonGene(int Power, int AimOffset, int FireDistance)
{
    public string CompileClassicRpn(FamilyRecognitionGene? familyRecognition = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(Power, 10);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(Power, 100);
        ArgumentOutOfRangeException.ThrowIfLessThan(AimOffset, -628);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(AimOffset, 628);
        ArgumentOutOfRangeException.ThrowIfLessThan(FireDistance, 5);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(FireDistance, 200);
        var guard = familyRecognition is null ? string.Empty : "\n  " + familyRecognition.FocusedTargetCondition(lookingForFamily: false);
        return FormattableString.Invariant($"""
            ' Fire a sticky harpoon to hook and yank nearby prey closer.
            cond
              *.eye5 {FireDistance} >={guard}
            start
              {AimOffset} .harpoondir store
              {Power} .harpoon store
            stop
            """);
    }
}

/// <summary>6. Stretchy Arm (Grab &amp; Crawl).</summary>
public sealed record StretchyArmGene(int ReachAngle)
{
    public string CompileClassicRpn()
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(ReachAngle, -628);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(ReachAngle, 628);
        return FormattableString.Invariant($"""
            ' Stretch out a soft arm to grab close prey and creep along walls.
            cond
              *.arm 1 !=
              *.armdir {ReachAngle} != or
            start
              1 .arm store
              {ReachAngle} .armdir store
            stop
            """);
    }
}

/// <summary>7. Pack Sense &amp; Sticky Nest (Crowd Power).</summary>
public sealed record PackNestGene(int MinFriendsToLock)
{
    public string CompileClassicRpn()
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(MinFriendsToLock, 2);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(MinFriendsToLock, 12);
        return FormattableString.Invariant($"""
            ' Lock into a tough sticky nest whenever enough family friends huddle nearby.
            cond
              *.packcount {MinFriendsToLock} >=
            start
              1 .nestglue store
            stop

            ' Release the sticky nest if friends swim away.
            cond
              *.packcount {MinFriendsToLock} <
              *.nestglue 0 !=
            start
              0 .nestglue store
            stop
            """);
    }
}

/// <summary>8. Air Bubbles (Float &amp; Dive).</summary>
public sealed record AirBubblesGene(int FloatLevel, bool OnlyFloatWhenHungry)
{
    public string CompileClassicRpn()
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(FloatLevel, 5);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(FloatLevel, 100);
        if (!OnlyFloatWhenHungry)
        {
            return FormattableString.Invariant($"""
                ' Inflate shiny air bubbles inside your cell to float upward toward sunlight.
                cond
                  *.bubbles {FloatLevel} !=
                start
                  {FloatLevel} .bubbles store
                stop
                """);
        }
        return FormattableString.Invariant($"""
            ' Inflate air bubbles to float up toward surface light when hungry.
            cond
              *.nrg 4000 <
            start
              {FloatLevel} .bubbles store
            stop

            ' Deflate air bubbles when full so you can dive back down.
            cond
              *.nrg 6000 >
              *.bubbles 0 !=
            start
              0 .bubbles store
            stop
            """);
    }
}

/// <summary>9. Gene Buddy (Share Best Gene With Friends).</summary>
public sealed record GeneBuddyGene(int GeneSlot)
{
    public string CompileClassicRpn()
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(GeneSlot, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(GeneSlot, 12);
        return FormattableString.Invariant($"""
            ' Kindly share gene {GeneSlot} with touching family friends without hurting them.
            cond
              *.sharegene {GeneSlot} !=
            start
              {GeneSlot} .sharegene store
            stop
            """);
    }
}

/// <summary>10. Glow Flash &amp; Color Disguise (Flash &amp; Camo).</summary>
public sealed record GlowAndDisguiseGene(int FlashPower, bool FlashOnlyWhenHurt, bool CopyNeighborColor)
{
    public string CompileClassicRpn()
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(FlashPower, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(FlashPower, 100);
        var parts = new List<string>(2);
        if (FlashPower > 0)
        {
            var cond = FlashOnlyWhenHurt ? "*.shflav 0 !=" : "*.eye5 40 >=";
            parts.Add(FormattableString.Invariant($"""
                ' Flash a bright startle light to spook and push back nearby predators.
                cond
                  {cond}
                start
                  {FlashPower} .glow store
                stop

                cond
                  *.shflav 0 =
                  *.eye5 40 <
                  *.glow 0 !=
                start
                  0 .glow store
                stop
                """));
        }
        if (CopyNeighborColor)
        {
            parts.Add("""
                ' Blend in by copying the color of the closest cell.
                cond
                  *.disguise 1 !=
                start
                  1 .disguise store
                stop
                """);
        }
        return parts.Count > 0 ? string.Join("\n\n", parts) : "' Glow & disguise enabled.";
    }
}
