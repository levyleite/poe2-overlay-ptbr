using System.Globalization;

namespace Poe2Overlay.Pricing;

public static class PriceFormatter
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    /// <summary>Shows Divine when the value is at least 1 div, otherwise Exalted ("6,27 Ex", "1,45 Div").</summary>
    public static string Format(double divineValue, double exaltedPerDivine)
    {
        if (divineValue >= 1 || exaltedPerDivine <= 0) return $"{Round(divineValue)} Div";
        return $"{Round(divineValue * exaltedPerDivine)} Ex";
    }

    /// <summary>Same rule as <see cref="Format"/>, split: ("6,27", "Ex") so the UI can draw the currency icon.</summary>
    public static (string Number, string Currency) Split(double divineValue, double exaltedPerDivine)
    {
        if (divineValue >= 1 || exaltedPerDivine <= 0) return (Round(divineValue), "Div");
        return (Round(divineValue * exaltedPerDivine), "Ex");
    }

    private static string Round(double v) => v switch
    {
        >= 100 => v.ToString("N0", PtBr),
        >= 10 => v.ToString("0.#", PtBr),
        >= 0.1 => v.ToString("0.##", PtBr),
        _ => v.ToString("0.###", PtBr),
    };
}
