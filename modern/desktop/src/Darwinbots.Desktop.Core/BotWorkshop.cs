using System.Globalization;

namespace Darwinbots.Desktop.Core;

public enum FounderStyle { Grazer, Roamer, SunCell }

/// <summary>A small set of executable starter behaviors, not a separate simulation.</summary>
public static class BotWorkshop
{
    public static int SplitThreshold(FounderStyle style) => style == FounderStyle.SunCell ? 6_000 : 12_000;

    public static SpeciesImport Build(string name, FounderStyle style, int thrust, int startingEnergy, int splitThreshold)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (name.Length > 36 || name.Any(char.IsControl))
            throw new ArgumentException("Use a name up to 36 characters.", nameof(name));
        ArgumentOutOfRangeException.ThrowIfNegative(thrust);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(thrust, 60);
        ArgumentOutOfRangeException.ThrowIfLessThan(startingEnergy, 1_000);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(startingEnergy, 12_000);
        ArgumentOutOfRangeException.ThrowIfLessThan(splitThreshold, 4_000);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(splitThreshold, 24_000);

        var move = thrust.ToString(CultureInfo.InvariantCulture);
        var behavior = style switch
        {
            FounderStyle.Grazer => $"""
                ' Follow the cell ahead; eat when close.
                cond
                  *.eye5 0 >
                  *.refeye *.myeye !=
                start
                  *.refveldx .dx store
                  *.refvelup {move} add .up store
                stop
                cond
                  *.eye5 50 >
                  *.refeye *.myeye !=
                start
                  -1 .shoot store
                  *.refvelup .up store
                stop
                cond
                  *.eye5 0 =
                  *.refeye *.myeye = or
                start
                  314 rnd .aimdx store
                stop
                """,
            FounderStyle.Roamer => $"""
                ' Swim forward while looking for food.
                cond
                  *.eye5 0 =
                  *.refeye *.myeye = or
                start
                  {move} .up store
                  100 rnd 50 sub .aimdx store
                stop
                cond
                  *.eye5 0 >
                  *.refeye *.myeye !=
                start
                  *.refvelup {move} add .up store
                stop
                cond
                  *.eye5 50 >
                  *.refeye *.myeye !=
                start
                  -1 .shoot store
                  *.refvelup .up store
                stop
                """,
            FounderStyle.SunCell => """
                ' Build light-harvesting machinery when light is available.
                cond
                  *.chlr *.light <
                start
                  160 .mkchlr store
                stop
                """,
            _ => throw new ArgumentOutOfRangeException(nameof(style)),
        };

        var split = splitThreshold.ToString(CultureInfo.InvariantCulture);
        var dna = $"""
            {behavior}

            ' Share stored energy and body with an offspring.
            cond
              *.nrg {split} >
            start
              35 .repro store
            stop
            end
            """;
        var plant = style == FounderStyle.SunCell;
        var color = style switch
        {
            FounderStyle.Grazer => 0xff57b6dfu,
            FounderStyle.Roamer => 0xffdaa768u,
            _ => 0xff81bf7bu,
        };
        return new(name.Trim(), dna, plant, color, 1, startingEnergy, 0, false, 1f)
        {
            MutationProfile = MutationProfileUpdate.Default,
        };
    }
}
