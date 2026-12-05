using System.Globalization;
using Avalonia.Data.Converters;

namespace Darwinbots.Desktop.Controls;

// The narrow lab dashboard shows magnitudes. Tooltips and automation names retain
// the full integer; history, reports and simulation state never use this notation.
public sealed class CompactCountConverter : IValueConverter
{
    private static readonly string[] Suffixes = ["", "k", "M", "B", "T", "Q", "Qi"];

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        decimal n = value switch { int v => v, long v => v, ulong v => v, _ => 0 };
        var scale = 0;
        while (Math.Abs(n) >= 1000 && scale < Suffixes.Length - 1)
        {
            n /= 1000;
            scale++;
        }
        var decimals = scale > 0 && Math.Abs(n) < 10 ? 1 : 0;
        n = decimal.Round(n, decimals, MidpointRounding.AwayFromZero);
        if (Math.Abs(n) == 1000 && scale < Suffixes.Length - 1)
        {
            n /= 1000;
            scale++;
        }
        var number = n.ToString("0.#", culture) + Suffixes[scale];
        return parameter switch
        {
            "organisms" => number + (value is 1 ? " organism" : " organisms"),
            "total" => number + " total",
            _ => number
        };
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
