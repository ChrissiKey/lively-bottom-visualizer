using System.Globalization;

namespace BottomVisualizer.Desktop.Visualizer;

/// <summary>Farbe als HSL (Farbton 0–360, Sättigung und Helligkeit 0–100), wie in main.js.</summary>
public readonly record struct Hsl(double H, double S, double L);

/// <summary>Farbberechnung, direkte Übertragung von barColor() aus main.js.</summary>
public static class Colors
{
    private static readonly Dictionary<string, Hsl> Cache = new();

    public static Hsl FromHex(string hex)
    {
        lock (Cache)
        {
            if (Cache.TryGetValue(hex, out var c)) return c;
            if (Cache.Count > 256) Cache.Clear();
            c = RgbToHsl(ParseHex(hex));
            Cache[hex] = c;
            return c;
        }
    }

    public static (double R, double G, double B) ParseHex(string hex)
    {
        if (hex.Length == 7 && hex[0] == '#' &&
            int.TryParse(hex.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int v))
            return (((v >> 16) & 255) / 255.0, ((v >> 8) & 255) / 255.0, (v & 255) / 255.0);
        return (1, 1, 1);
    }

    private static Hsl RgbToHsl((double R, double G, double B) c)
    {
        double r = c.R, g = c.G, b = c.B;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
        double h = 0, s = 0, l = (max + min) / 2;
        if (max != min)
        {
            double d = max - min;
            s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
            if (max == r) h = (g - b) / d + (g < b ? 6 : 0);
            else if (max == g) h = (b - r) / d + 2;
            else h = (r - g) / d + 4;
            h *= 60;
        }
        return new Hsl(h, s * 100, l * 100);
    }

    public static Hsl Mix(Hsl a, Hsl b, double t)
    {
        double dh = b.H - a.H;
        if (dh > 180) dh -= 360;
        if (dh < -180) dh += 360;
        return new Hsl(a.H + dh * t, a.S + (b.S - a.S) * t, a.L + (b.L - a.L) * t);
    }

    /// <summary>HSL → RGB (0–1). Gleiche Formel wie CSS hsl().</summary>
    public static (float R, float G, float B) ToRgb(Hsl c)
    {
        double h = ((c.H % 360) + 360) % 360 / 360;
        double s = Math.Clamp(c.S, 0, 100) / 100;
        double l = Math.Clamp(c.L, 0, 100) / 100;
        if (s == 0) return ((float)l, (float)l, (float)l);
        double q = l < 0.5 ? l * (1 + s) : l + s - l * s;
        double p = 2 * l - q;
        return ((float)Hue(p, q, h + 1.0 / 3), (float)Hue(p, q, h), (float)Hue(p, q, h - 1.0 / 3));
    }

    private static double Hue(double p, double q, double t)
    {
        if (t < 0) t += 1;
        if (t > 1) t -= 1;
        if (t < 1.0 / 6) return p + (q - p) * 6 * t;
        if (t < 0.5) return q;
        if (t < 2.0 / 3) return p + (q - p) * (2.0 / 3 - t) * 6;
        return p;
    }

    /// <summary>Farbe eines Balkens. i = Bildschirm-Index, si = Spektrum-Index, tHeight 0 (unten) – 1 (oben).</summary>
    public static Hsl BarColor(VSettings S, double hueShift, int i, int si, double tHeight, double lightOffset = 0)
    {
        double tw = S.BarCount > 1 ? (double)i / (S.BarCount - 1) : 0;
        int ns = S.SpectrumBarCount;
        double ts = ns > 1 ? (double)si / (ns - 1) : 0;
        Hsl c;
        switch (S.ColorMode)
        {
            case 1:
                c = Mix(FromHex(S.ColorA), FromHex(S.ColorB), tw);
                break;
            case 2:
                c = FromHex(S.ColorA);
                break;
            case 3:
            {
                double bassEnd = S.BandBassEnd / 100;
                double midEnd = Math.Max(S.BandMidEnd / 100, bassEnd);
                double blend = Math.Max(0.001, S.BandBlend / 100 * 0.5);
                var bass = FromHex(S.BandColorBass);
                var mid = FromHex(S.BandColorMid);
                var high = FromHex(S.BandColorHigh);
                if (ts < bassEnd - blend) c = bass;
                else if (ts < bassEnd + blend) c = Mix(bass, mid, (ts - (bassEnd - blend)) / (2 * blend));
                else if (ts < midEnd - blend) c = mid;
                else if (ts < midEnd + blend) c = Mix(mid, high, (ts - (midEnd - blend)) / (2 * blend));
                else c = high;
                break;
            }
            case 4:
            {
                var lo = FromHex(S.LevelColorLow);
                var mi = FromHex(S.LevelColorMid);
                var hi = FromHex(S.LevelColorHigh);
                c = tHeight < 0.5 ? Mix(lo, mi, tHeight * 2) : Mix(mi, hi, (tHeight - 0.5) * 2);
                break;
            }
            case 5:
                c = new Hsl(S.HueStart + S.HueRange * tHeight + hueShift, S.Saturation, S.Lightness);
                break;
            default:
                c = new Hsl(S.HueStart + S.HueRange * tw + hueShift, S.Saturation, S.Lightness);
                break;
        }
        return lightOffset != 0 ? c with { L = c.L + lightOffset } : c;
    }

    /// <summary>Helligkeit eines Blocks je nach Höhe (Schattierung unten dunkel, oben hell).</summary>
    public static Hsl Shade(Hsl c, double fade, double t) =>
        c with { L = c.L * (1 - fade * 0.7) + (c.L + fade * 12 - c.L * (1 - fade * 0.7)) * t };
}
