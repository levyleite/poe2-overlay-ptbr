using Poe2Overlay.Domain.Items;
using Poe2Overlay.Domain.Localization;
using Poe2Overlay.Domain.Translation;

namespace Poe2Overlay.Features;

/// <summary>Loads the bundled Exiled Exchange 2 data (data/ee2/{pt,en}) used for parsing and pt→en translation.</summary>
public sealed class OverlayData
{
    public static readonly string[] Languages = ["pt", "en"];

    public required ItemTextParser Parser { get; init; }
    public required IReadOnlyList<ItemNameIndex> Indexes { get; init; }

    public static string DefaultDirectory => Path.Combine(AppContext.BaseDirectory, "data", "ee2");

    public static OverlayData Load(string? directory = null)
    {
        directory ??= DefaultDirectory;
        var strings = new List<ClientStrings>();
        var indexes = new List<ItemNameIndex>();
        foreach (var lang in Languages)
        {
            var dir = Path.Combine(directory, lang);
            if (!Directory.Exists(dir)) continue;
            strings.Add(ClientStrings.Load(lang, Path.Combine(dir, "client_strings.js")));
            indexes.Add(ItemNameIndex.Load(lang, Path.Combine(dir, "items.ndjson")));
        }
        if (strings.Count == 0) throw new DirectoryNotFoundException($"Dados do EE2 não encontrados em {directory}. Rode tools/sync-ee2-data.ps1.");
        return new OverlayData { Parser = new ItemTextParser(strings), Indexes = indexes };
    }
}
