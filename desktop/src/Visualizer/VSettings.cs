using System.Globalization;
using System.Text.Json.Nodes;

namespace BottomVisualizer.Desktop.Visualizer;

/// <summary>
/// Unveränderlicher Schnappschuss aller Visualizer-Einstellungen mit festen Typen.
/// Entspricht dem Objekt S in wallpaper/main.js. Wird bei jeder Änderung neu
/// erzeugt, damit der Zeichen-Thread nie halb geänderte Werte sieht.
/// </summary>
public sealed class VSettings
{
    // Balken
    public int BarCount = 64;
    public int BarStyle = 1;
    public double SegmentHeight = 0, SegmentGap = 25, BarGap = 20, BarHeight = 55;
    public bool ZeroLine = true, RoundedBars = true, MirrorBars = false;
    public double BottomOffset = 0, SideMargin = 2, Glow = 6, BarOpacity = 100;
    // Farben
    public int ColorMode = 0;
    public double HueStart = 55, HueRange = 290, RainbowSpeed = 0, Saturation = 90, Lightness = 55;
    public string ColorA = "#ff3c78", ColorB = "#38b6ff";
    public string BandColorBass = "#ffd400", BandColorMid = "#22e06a", BandColorHigh = "#ff2fd6";
    public double BandBassEnd = 25, BandMidEnd = 65, BandBlend = 10;
    public string LevelColorLow = "#19e65a", LevelColorMid = "#ffe020", LevelColorHigh = "#ff2a2a";
    public double VerticalFade = 25;
    public bool ShowPeaks = false;
    public double PeakFall = 40;
    // Spiegelung
    public bool Reflection = false;
    public double ReflectionOpacity = 30, ReflectionHeight = 50;
    // Audio
    public double FreqRange = 100, FreqCurve = 0;
    public bool IncludeLowestBin = false;
    public double BassCompensation = 40, Sensitivity = 100;
    public bool AutoGain = true;
    public double PerBarGain = 40, Sharpen = 50, Contrast = 55, SmoothRise = 15, SmoothFall = 40;
    // Hintergrund
    public string BgColor = "#000000";
    // Szene (nur Desktop-Version)
    public int VisualStyle = 0; // 0 = Equalizer, 1 = Regen-Szene
    public bool Splashes = true, Clouds = true, Lightning = true;
    public string SceneImage = "";
    /// <summary>Vollständiger Pfad zum Szenenbild (vom Programm aufgelöst), null = keine Szene.</summary>
    public string? SceneImagePath;
    public bool SceneActive => VisualStyle == 1 && SceneImagePath != null;
    public double SceneDim = 15, RainAmount = 55, RainMusic = 60, Wind = 25, WindMusic = 40, CloudSpeed = 30;
    public double LampGlow = 60, LampFlicker = 25, LightningAmount = 45, LightningIdle = 10;
    // Leistung / Diagnose
    public double MaxFps = 60;
    public bool Debug = false;

    /// <summary>Erhöht sich bei jeder Änderung (für Farb-Caches).</summary>
    public long Version;

    public int SpectrumBarCount => MirrorBars ? (BarCount - 1) / 2 + 1 : BarCount;

    public int SpectrumIndex(int i) => MirrorBars ? (int)Math.Floor(Math.Abs(i - (BarCount - 1) / 2.0)) : i;

    public bool HeightDependentColor => ColorMode == 4 || ColorMode == 5;

    public static VSettings From(IReadOnlyDictionary<string, JsonNode?> v, long version)
    {
        var s = new VSettings { Version = version };
        double N(string k, double d) => Num(v, k, d);
        bool B(string k, bool d) => Bool(v, k, d);
        string C(string k, string d) => Color(v, k, d);

        s.BarCount = (int)Math.Clamp(Math.Round(N("barCount", 64)), 8, 128);
        s.BarStyle = (int)Math.Clamp(Math.Round(N("barStyle", 1)), 0, 1);
        s.SegmentHeight = Math.Clamp(N("segmentHeight", 0), 0, 120);
        s.SegmentGap = Math.Clamp(N("segmentGap", 25), 0, 80);
        s.BarGap = Math.Clamp(N("barGap", 20), 0, 80);
        s.BarHeight = Math.Clamp(N("barHeight", 55), 5, 100);
        s.ZeroLine = B("zeroLine", true);
        s.RoundedBars = B("roundedBars", true);
        s.MirrorBars = B("mirrorBars", false);
        s.BottomOffset = Math.Clamp(N("bottomOffset", 0), 0, 50);
        s.SideMargin = Math.Clamp(N("sideMargin", 2), 0, 25);
        s.Glow = Math.Clamp(N("glow", 6), 0, 40);
        s.BarOpacity = Math.Clamp(N("barOpacity", 100), 10, 100);

        s.ColorMode = (int)Math.Clamp(Math.Round(N("colorMode", 0)), 0, 5);
        s.HueStart = Math.Clamp(N("hueStart", 55), 0, 360);
        s.HueRange = Math.Clamp(N("hueRange", 290), 0, 720);
        s.RainbowSpeed = Math.Clamp(N("rainbowSpeed", 0), 0, 100);
        s.Saturation = Math.Clamp(N("saturation", 90), 0, 100);
        s.Lightness = Math.Clamp(N("lightness", 55), 10, 90);
        s.ColorA = C("colorA", s.ColorA);
        s.ColorB = C("colorB", s.ColorB);
        s.BandColorBass = C("bandColorBass", s.BandColorBass);
        s.BandColorMid = C("bandColorMid", s.BandColorMid);
        s.BandColorHigh = C("bandColorHigh", s.BandColorHigh);
        s.BandBassEnd = Math.Clamp(N("bandBassEnd", 25), 0, 100);
        s.BandMidEnd = Math.Clamp(N("bandMidEnd", 65), 0, 100);
        s.BandBlend = Math.Clamp(N("bandBlend", 10), 0, 100);
        s.LevelColorLow = C("levelColorLow", s.LevelColorLow);
        s.LevelColorMid = C("levelColorMid", s.LevelColorMid);
        s.LevelColorHigh = C("levelColorHigh", s.LevelColorHigh);
        s.VerticalFade = Math.Clamp(N("verticalFade", 25), 0, 100);
        s.ShowPeaks = B("showPeaks", false);
        s.PeakFall = Math.Clamp(N("peakFall", 40), 1, 100);

        s.Reflection = B("reflection", false);
        s.ReflectionOpacity = Math.Clamp(N("reflectionOpacity", 30), 0, 100);
        s.ReflectionHeight = Math.Clamp(N("reflectionHeight", 50), 10, 100);

        s.FreqRange = Math.Clamp(N("freqRange", 100), 10, 100);
        s.FreqCurve = Math.Clamp(N("freqCurve", 0), 0, 100);
        s.IncludeLowestBin = B("includeLowestBin", false);
        s.BassCompensation = Math.Clamp(N("bassCompensation", 40), 0, 100);
        s.AutoGain = B("autoGain", true);
        s.Sensitivity = Math.Clamp(N("sensitivity", 100), 10, 300);
        s.PerBarGain = Math.Clamp(N("perBarGain", 40), 0, 100);
        s.Sharpen = Math.Clamp(N("sharpen", 50), 0, 100);
        s.Contrast = Math.Clamp(N("contrast", 55), 0, 100);
        s.SmoothRise = Math.Clamp(N("smoothRise", 15), 0, 100);
        s.SmoothFall = Math.Clamp(N("smoothFall", 40), 0, 100);

        s.BgColor = C("bgColor", "#000000");

        s.VisualStyle = (int)Math.Clamp(Math.Round(N("visualStyle", 0)), 0, 1);
        s.SceneImage = v.TryGetValue("sceneImage", out var si) && si is JsonValue sv && sv.TryGetValue(out string? img) ? img : "";
        s.SceneDim = Math.Clamp(N("sceneDim", 15), 0, 90);
        s.RainAmount = Math.Clamp(N("rainAmount", 55), 0, 100);
        s.RainMusic = Math.Clamp(N("rainMusic", 60), 0, 100);
        s.Wind = Math.Clamp(N("wind", 25), 0, 100);
        s.WindMusic = Math.Clamp(N("windMusic", 40), 0, 100);
        s.Splashes = B("splashes", true);
        s.Clouds = B("clouds", true);
        s.CloudSpeed = Math.Clamp(N("cloudSpeed", 30), 0, 100);
        s.LampGlow = Math.Clamp(N("lampGlow", 60), 0, 100);
        s.LampFlicker = Math.Clamp(N("lampFlicker", 25), 0, 100);
        s.Lightning = B("lightning", true);
        s.LightningAmount = Math.Clamp(N("lightningAmount", 45), 0, 100);
        s.LightningIdle = Math.Clamp(N("lightningIdle", 10), 0, 100);
        s.MaxFps = Math.Clamp(N("maxFps", 60), 15, 60);
        s.Debug = B("debug", false);
        return s;
    }

    private static double Num(IReadOnlyDictionary<string, JsonNode?> v, string k, double d)
    {
        if (!v.TryGetValue(k, out var n) || n is not JsonValue jv) return d;
        if (jv.TryGetValue(out double x) && double.IsFinite(x)) return x;
        if (jv.TryGetValue(out string? str) &&
            double.TryParse(str, NumberStyles.Float, CultureInfo.InvariantCulture, out x) && double.IsFinite(x)) return x;
        if (jv.TryGetValue(out bool b)) return b ? 1 : 0;
        return d;
    }

    private static bool Bool(IReadOnlyDictionary<string, JsonNode?> v, string k, bool d)
    {
        if (!v.TryGetValue(k, out var n) || n is not JsonValue jv) return d;
        if (jv.TryGetValue(out bool b)) return b;
        if (jv.TryGetValue(out string? s)) return s == "true";
        if (jv.TryGetValue(out double x)) return x != 0;
        return d;
    }

    private static string Color(IReadOnlyDictionary<string, JsonNode?> v, string k, string d)
    {
        if (v.TryGetValue(k, out var n) && n is JsonValue jv && jv.TryGetValue(out string? s) &&
            s.Length == 7 && s[0] == '#' && s.Skip(1).All(Uri.IsHexDigit))
            return s.ToLowerInvariant();
        return d;
    }
}
