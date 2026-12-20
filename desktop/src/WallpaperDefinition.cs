using System.Text.Json.Nodes;

namespace BottomVisualizer.Desktop;

/// <summary>
/// Liest die Regler-Definitionen aus web\LivelyProperties.json, dieselbe Datei,
/// die Lively benutzt. So bleiben Desktop-Version und Lively-Version gleich.
/// </summary>
public sealed class WallpaperDefinition
{
    public string WebDir { get; }
    public JsonObject Properties { get; }

    /// <summary>Standardwerte aller Regler (ohne Überschriften und Knöpfe).</summary>
    public Dictionary<string, JsonNode?> Defaults { get; } = new();

    /// <summary>Knöpfe (saveSlot, loadSlot, …): werden nicht gespeichert, nur weitergereicht.</summary>
    public HashSet<string> Buttons { get; } = new();

    public WallpaperDefinition(string webDir)
    {
        WebDir = webDir;
        var file = Path.Combine(webDir, "LivelyProperties.json");
        Properties = JsonNode.Parse(File.ReadAllText(file))!.AsObject();
        foreach (var (key, node) in Properties)
        {
            var type = node?["type"]?.GetValue<string>() ?? "";
            switch (type)
            {
                case "label":
                    break;
                case "button":
                    Buttons.Add(key);
                    break;
                case "folderDropdown":
                    // Lively übergibt "ordner\datei"
                    var folder = node!["folder"]?.GetValue<string>() ?? "";
                    var value = node["value"]?.GetValue<string>() ?? "";
                    Defaults[key] = JsonValue.Create(value == "" ? "" : folder + "\\" + value);
                    break;
                default:
                    Defaults[key] = node!["value"]?.DeepClone();
                    break;
            }
        }

        // Die Desktop-Version liefert bereits logarithmisch verteilte Bänder
        // (30 Hz bis 16 kHz). Die Lively-Standardwerte sind auf Livelys grobe,
        // lineare Daten abgestimmt, deshalb hier eigene Standardwerte.
        foreach (var (key, value) in DesktopDefaults)
            if (Defaults.ContainsKey(key)) Defaults[key] = JsonValue.Create(value);
    }

    private static readonly Dictionary<string, int> DesktopDefaults = new()
    {
        ["freqRange"] = 100, // ganzes Spektrum 30 Hz – 16 kHz
        ["freqCurve"] = 0,   // Bänder sind schon logarithmisch
    };

    public bool IsSetting(string key) => Defaults.ContainsKey(key);

    public bool IsButton(string key) => Buttons.Contains(key);

    /// <summary>Dateien für ein folderDropdown (z. B. presets\*.json), relativ zum web-Ordner.</summary>
    public List<string> ListFolder(string key)
    {
        var node = Properties[key];
        var folder = node?["folder"]?.GetValue<string>() ?? "";
        var filter = node?["filter"]?.GetValue<string>() ?? "*.*";
        var dir = Path.Combine(WebDir, folder);
        if (folder.Contains("..") || !Directory.Exists(dir)) return new();
        return filter.Split('|')
            .SelectMany(f => Directory.GetFiles(dir, f, SearchOption.TopDirectoryOnly))
            .Select(Path.GetFileName)
            .Where(n => n != null)
            .Select(n => folder + "\\" + n)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToList()!;
    }
}
