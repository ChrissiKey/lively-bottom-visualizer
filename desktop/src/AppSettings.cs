using System.Text.Json;
using System.Text.Json.Nodes;

namespace BottomVisualizer.Desktop;

public enum DisplayMode { Primary, All, Selected }

public enum FullscreenPolicy { KeepRunning, PauseAffected, PauseAll }

/// <summary>
/// Alle Einstellungen des Programms. Gespeichert als JSON in
/// %APPDATA%\BottomVisualizer\settings.json, bei jedem Speichern mit
/// automatischer Sicherung (die letzten 20 Stände) im Unterordner backups.
/// </summary>
public sealed class AppSettings
{
    public int FormatVersion { get; set; } = 1;

    /// <summary>Werte der Visualizer-Regler (Name aus LivelyProperties.json → Wert).</summary>
    public Dictionary<string, JsonNode?> Values { get; set; } = new();

    public DisplayMode DisplayMode { get; set; } = DisplayMode.All;

    /// <summary>Gerätenamen der Bildschirme für DisplayMode.Selected, z. B. \\.\DISPLAY1.</summary>
    public List<string> SelectedScreens { get; set; } = new();

    public FullscreenPolicy Fullscreen { get; set; } = FullscreenPolicy.PauseAffected;

    /// <summary>Audiogerät (ID), leer = Windows-Standardgerät.</summary>
    public string AudioDeviceId { get; set; } = "";

    /// <summary>Speicherplätze 1–3: komplette Sicherungen aller Regler.</summary>
    public Dictionary<string, SettingsSlot> Slots { get; set; } = new();

    public static string Dir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BottomVisualizer");

    public static string FilePath => Path.Combine(Dir, "settings.json");

    public static string BackupDir => Path.Combine(Dir, "backups");

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
    };

    public static AppSettings Load(IReadOnlyDictionary<string, JsonNode?> defaults)
    {
        AppSettings s;
        try
        {
            s = File.Exists(FilePath)
                ? JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), Json) ?? new AppSettings()
                : new AppSettings();
        }
        catch (Exception ex)
        {
            // Kaputte Datei: zur Seite legen, mit Standardwerten starten
            Log.Error("Settings.Load", ex);
            try { File.Copy(FilePath, FilePath + ".broken", true); } catch { }
            s = new AppSettings();
        }
        s.FillDefaults(defaults);
        return s;
    }

    /// <summary>Fehlende Regler (z. B. nach einem Update neu hinzugekommen) mit Standardwerten auffüllen.</summary>
    public void FillDefaults(IReadOnlyDictionary<string, JsonNode?> defaults)
    {
        foreach (var (key, value) in defaults)
            if (!Values.ContainsKey(key))
                Values[key] = value?.DeepClone();
    }

    public void Save(bool backup)
    {
        try
        {
            Directory.CreateDirectory(Dir);
            var text = JsonSerializer.Serialize(this, Json);
            // Erst in eine Temp-Datei schreiben, dann ersetzen: keine halbe Datei bei Absturz
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, text);
            File.Move(tmp, FilePath, true);
            if (backup) WriteBackup(text);
        }
        catch (Exception ex)
        {
            Log.Error("Settings.Save", ex);
        }
    }

    private static void WriteBackup(string text)
    {
        Directory.CreateDirectory(BackupDir);
        File.WriteAllText(Path.Combine(BackupDir, $"settings-{DateTime.Now:yyyyMMdd-HHmmss}.json"), text);
        // Nur die letzten 20 Sicherungen behalten
        foreach (var old in new DirectoryInfo(BackupDir).GetFiles("settings-*.json")
                     .OrderByDescending(f => f.Name).Skip(20))
        {
            try { old.Delete(); } catch { }
        }
    }

    public void ExportTo(string path) => File.WriteAllText(path, JsonSerializer.Serialize(this, Json));

    /// <summary>Liest eine exportierte Datei. Unbekannte Regler werden ignoriert.</summary>
    public static AppSettings ImportFrom(string path, IReadOnlyDictionary<string, JsonNode?> defaults)
    {
        var info = new FileInfo(path);
        if (info.Length > 1024 * 1024) throw new InvalidDataException("File too large");
        var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), Json)
                ?? throw new InvalidDataException("Empty file");
        foreach (var key in s.Values.Keys.ToList())
            if (!defaults.ContainsKey(key)) s.Values.Remove(key);
        s.FillDefaults(defaults);
        return s;
    }
}

/// <summary>Ein Speicherplatz: alle Reglerwerte zu einem Zeitpunkt.</summary>
public sealed class SettingsSlot
{
    public DateTime SavedAt { get; set; }
    public Dictionary<string, JsonNode?> Values { get; set; } = new();
}
