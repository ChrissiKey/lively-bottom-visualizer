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

        // Standardwerte der Desktop-Version: presets\meine-einstellungen.json
        // (die Einstellungen der Projekt-Besitzerin). Fehlt die Datei, gelten
        // freqRange 100 / freqCurve 0, weil die Desktop-Version bereits
        // logarithmisch verteilte Bänder (30 Hz – 16 kHz) liefert.
        Defaults["freqRange"] = JsonValue.Create(100);
        Defaults["freqCurve"] = JsonValue.Create(0);
        try
        {
            var preset = Path.Combine(webDir, "presets", "meine-einstellungen.json");
            if (File.Exists(preset) && JsonNode.Parse(File.ReadAllText(preset)) is JsonObject obj)
                foreach (var (key, value) in obj)
                    if (Defaults.ContainsKey(key)) Defaults[key] = value?.DeepClone();
        }
        catch (Exception ex)
        {
            Log.Error("DesktopDefaults", ex);
        }
    }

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
