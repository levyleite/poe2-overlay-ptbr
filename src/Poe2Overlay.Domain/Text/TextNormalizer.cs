using System.Globalization;
using System.Text;

namespace Poe2Overlay.Domain.Text;

/// <summary>Normalizes item names for dictionary lookup: lower case, no diacritics, single spaces.</summary>
public static class TextNormalizer
{
    public static string Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;

        var decomposed = value.Trim().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        var lastWasSpace = false;
        foreach (var ch in decomposed)
        {
            var cat = CharUnicodeInfo.GetUnicodeCategory(ch);
            if (cat == UnicodeCategory.NonSpacingMark) continue;
            if (char.IsWhiteSpace(ch))
            {
                if (!lastWasSpace) sb.Append(' ');
                lastWasSpace = true;
                continue;
            }
            // Treat curly apostrophes like straight ones ("Aldur’s" == "Aldur's").
            sb.Append(ch is '\u2019' or '\u2018' ? '\'' : char.ToLowerInvariant(ch));
            lastWasSpace = false;
        }
        return sb.ToString().Trim();
    }
}
