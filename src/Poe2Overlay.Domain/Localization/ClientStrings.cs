using System.Text.RegularExpressions;

namespace Poe2Overlay.Domain.Localization;

/// <summary>
/// Header strings the game writes into the copied item text (e.g. "Raridade: ").
/// Loaded from Exiled Exchange 2's client_strings.js, so pt and en share the same keys.
/// </summary>
public sealed partial class ClientStrings
{
    private readonly Dictionary<string, string> _values;

    public string Language { get; }

    private ClientStrings(string language, Dictionary<string, string> values)
    {
        Language = language;
        _values = values;
    }

    public string this[string key] => _values.TryGetValue(key, out var v) ? v : string.Empty;

    public bool TryGet(string key, out string value) => _values.TryGetValue(key, out value!);

    public string ItemClass => this["ITEM_CLASS"];
    public string Rarity => this["RARITY"];
    public string ItemLevel => this["ITEM_LEVEL"];
    public string StackSize => this["STACK_SIZE"];
    public string GemLevel => this["GEM_LEVEL"];
    public string Quality => this["QUALITY"];
    public string Corrupted => this["CORRUPTED"];

    [GeneratedRegex(@"^\s*([A-Z0-9_]+):\s*'((?:[^'\\]|\\.)*)',?\s*$")]
    private static partial Regex LineRegex();

    /// <summary>Parses the simple "KEY: 'value'," lines; arrays and regex values are skipped.</summary>
    public static ClientStrings Parse(string language, string jsSource)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var raw in jsSource.Split('\n'))
        {
            var m = LineRegex().Match(raw.TrimEnd('\r'));
            if (!m.Success) continue;
            values[m.Groups[1].Value] = Regex.Unescape(m.Groups[2].Value);
        }
        return new ClientStrings(language, values);
    }

    public static ClientStrings Load(string language, string path) => Parse(language, File.ReadAllText(path));
}
