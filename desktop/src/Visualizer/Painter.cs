namespace BottomVisualizer.Desktop.Visualizer;

/// <summary>Farbe als RGB 0–1.</summary>
public readonly record struct Rgb(float R, float G, float B)
{
    public static Rgb From(Hsl c)
    {
        var (r, g, b) = Colors.ToRgb(c);
        return new Rgb(r, g, b);
    }

    public static Rgb FromHex(string hex)
    {
        var (r, g, b) = Colors.ParseHex(hex);
        return new Rgb((float)r, (float)g, (float)b);
    }
}

/// <summary>Zeichenfläche. Umgesetzt mit Direct2D (Windows) und SVG (Tests).</summary>
public interface ICanvas
{
    void Clear(Rgb color);
    void FillRect(float x, float y, float w, float h, float radius, Rgb color, float alpha);
    /// <summary>Senkrechter Verlauf: bottom an der Unterkante y+h, top an der Oberkante y.</summary>
    void FillGradientRect(float x, float y, float w, float h, Rgb bottom, Rgb top, float alphaBottom, float alphaTop);
    float MeasureText(string text, float size);
    void DrawText(string text, float x, float y, float size, Rgb color, float alpha);
    /// <summary>Alles danach Gezeichnete an der waagerechten Linie y spiegeln, bis ResetMirror.</summary>
    void SetMirror(float y);
    void ResetMirror();
    /// <summary>Bild so zeichnen, dass es die Fläche füllt (wie CSS "cover"). Gibt die Bildfläche zurück (x, y, w, h).</summary>
    (float X, float Y, float W, float H) DrawImageCover(string path, float W, float H);
    /// <summary>Bildteil (area, relativ zum Bild) gedreht um (pivotX, pivotY) und seitlich verschoben neu zeichnen, mit weichem Rand.</summary>
    void DrawImagePiece(string path, (float X, float Y, float W, float H) img, RelRect area, float pivotX, float pivotY, float angleDeg, float shift);
    void DrawLine(float x1, float y1, float x2, float y2, float width, Rgb color, float alpha);
    void FillEllipse(float cx, float cy, float rx, float ry, Rgb color, float alpha);
    /// <summary>Weicher runder Lichtschein: innen alpha, nach außen auf 0.</summary>
    void FillGlow(float cx, float cy, float rx, float ry, Rgb color, float alpha);
}

/// <summary>Kurze Meldung oben auf dem Bildschirm (z. B. „Einstellungen gesichert“).</summary>
public sealed class Notice
{
    private string _text = "";
    private double _until;

    public void Show(string text, double now)
    {
        lock (this)
        {
            _text = text;
            _until = now + 3500;
        }
    }

    public (string Text, double Until) Get()
    {
        lock (this) return (_text, _until);
    }
}

/// <summary>
/// Zeichnet einen Frame. Direkte Übertragung von drawSegmentedBars(),
/// drawSolidBars(), der Spiegelung, drawNotice() und drawDebug() aus main.js.
/// Koordinaten in geräteunabhängigen Pixeln (wie CSS-Pixel im Browser).
/// </summary>
public sealed class Painter
{
    private Rgb[][] _segColors = Array.Empty<Rgb[]>();
    private Rgb[] _glow = Array.Empty<Rgb>();
    private Rgb[] _peak = Array.Empty<Rgb>();
    private string _cacheKey = "";
    private readonly Scene _scene = new();

    public void Draw(ICanvas c, float W, float H, VSettings S, double hueShift, double[] display, double[] peaks,
        (string Text, double Until) notice, double now, VisualizerCore? debugCore, SceneInput scene = default)
    {
        c.Clear(Rgb.FromHex(S.BgColor));
        bool sceneOn = S.SceneActive;
        if (sceneOn)
        {
            _scene.Update(S, scene, W, H, now);
            _scene.DrawBack(c, S, S.SceneImagePath!, W, H);
        }
        else DrawAllBars(c, W, H, S, hueShift, display, peaks); // eigener Stil: Balken ODER Szene
        if (sceneOn) _scene.DrawFront(c, S, W, H);

        DrawNotice(c, W, H, notice, now);
        if (S.Debug && debugCore != null) DrawDebug(c, H, S, debugCore);
    }

    private void DrawAllBars(ICanvas c, float W, float H, VSettings S, double hueShift, double[] display, double[] peaks)
    {
        float baseY = H - H * (float)S.BottomOffset / 100;
        float maxH = H * (float)S.BarHeight / 100;

        if (S.Reflection && S.BottomOffset > 0)
        {
            c.SetMirror(baseY);
            DrawBars(c, W, H, S, hueShift, display, peaks, baseY, maxH * (float)S.ReflectionHeight / 100,
                (float)S.ReflectionOpacity / 100, false, false);
            c.ResetMirror();
            float reflH = Math.Min(H - baseY, maxH * (float)S.ReflectionHeight / 100);
            var bg = Rgb.FromHex(S.BgColor);
            // Spiegelung nach unten mit der Hintergrundfarbe ausblenden
            c.FillGradientRect(0, baseY, W, reflH + 1, bg, bg, 1f, 0.15f);
        }

        DrawBars(c, W, H, S, hueShift, display, peaks, baseY, maxH, (float)S.BarOpacity / 100, S.Glow > 0, true);
    }

    private void DrawBars(ICanvas c, float W, float H, VSettings S, double hueShift, double[] display, double[] peaks,
        float baseY, float maxH, float alpha, bool withGlow, bool withPeaks)
    {
        if (S.BarStyle == 1) DrawSegmented(c, W, S, hueShift, display, peaks, baseY, maxH, alpha, withGlow, withPeaks);
        else DrawSolid(c, W, S, hueShift, display, peaks, baseY, maxH, alpha, withGlow, withPeaks);
    }

    private void EnsureColorCache(VSettings S, double hueShift, int maxSegs)
    {
        double fade = S.VerticalFade / 100;
        string key = $"{S.Version}|{Math.Round(hueShift)}|{maxSegs}";
        if (key == _cacheKey && _segColors.Length == S.BarCount) return;
        _cacheKey = key;
        bool byHeight = S.HeightDependentColor;
        _segColors = new Rgb[S.BarCount][];
        _glow = new Rgb[S.BarCount];
        _peak = new Rgb[S.BarCount];
        for (int i = 0; i < S.BarCount; i++)
        {
            int si = S.SpectrumIndex(i);
            var segs = new Rgb[maxSegs];
            var baseC = Colors.BarColor(S, hueShift, i, si, 0.5);
            for (int k = 0; k < maxSegs; k++)
            {
                double t = maxSegs > 1 ? (double)k / (maxSegs - 1) : 1;
                var col = byHeight ? Colors.BarColor(S, hueShift, i, si, t) : baseC;
                segs[k] = Rgb.From(Colors.Shade(col, fade, t));
            }
            _segColors[i] = segs;
            _glow[i] = Rgb.From(baseC);
            _peak[i] = Rgb.From(Colors.BarColor(S, hueShift, i, si, 1, 22));
        }
    }

    private void DrawSegmented(ICanvas c, float W, VSettings S, double hueShift, double[] display, double[] peaks,
        float baseY, float maxH, float alpha, bool withGlow, bool withPeaks)
    {
        float marginX = W * (float)S.SideMargin / 100;
        float slot = (W - 2 * marginX) / S.BarCount;
        float barW = Math.Max(1, slot * (1 - (float)S.BarGap / 100));
        float segH = S.SegmentHeight > 0 ? Math.Max(2, (float)S.SegmentHeight) : Math.Max(2, barW);
        float gap = segH * (float)S.SegmentGap / 100;
        float pitch = segH + gap;
        int maxSegs = Math.Clamp((int)Math.Floor((maxH + gap) / pitch), 1, 1000);
        int minSegs = S.ZeroLine ? 1 : 0;
        float radius = S.RoundedBars ? Math.Min(barW, segH) * 0.18f : 0;
        EnsureColorCache(S, hueShift, maxSegs);

        for (int i = 0; i < S.BarCount; i++)
        {
            int si = S.SpectrumIndex(i);
            double v = si < display.Length ? display[si] : 0;
            int segs = Math.Max(minSegs, (int)Math.Round(v * maxSegs));
            if (segs <= 0) continue;
            float x = marginX + i * slot + (slot - barW) / 2;
            if (withGlow)
            {
                // Leuchten: weiche Fläche hinter der ganzen Säule (zwei Stufen)
                float top = baseY - segs * segH - (segs - 1) * gap;
                float g = (float)S.Glow;
                c.FillRect(x - g * 0.6f, top - g * 0.6f, barW + g * 1.2f, baseY - top + g * 0.6f, g * 0.6f, _glow[i], alpha * 0.12f);
                c.FillRect(x - g * 0.3f, top - g * 0.3f, barW + g * 0.6f, baseY - top + g * 0.3f, g * 0.3f, _glow[i], alpha * 0.18f);
            }
            var colors = _segColors[i];
            for (int k = 0; k < segs && k < maxSegs; k++)
                c.FillRect(x, baseY - (k + 1) * segH - k * gap, barW, segH, radius, colors[k], alpha);
        }

        if (withPeaks && S.ShowPeaks)
        {
            for (int i = 0; i < S.BarCount; i++)
            {
                int si = S.SpectrumIndex(i);
                double p = si < peaks.Length ? peaks[si] : 0;
                int k = (int)Math.Round(p * maxSegs);
                if (k <= minSegs) continue;
                float x = marginX + i * slot + (slot - barW) / 2;
                c.FillRect(x, baseY - (k + 1) * segH - k * gap, barW, segH, radius, _peak[i], alpha);
            }
        }
    }

    private void DrawSolid(ICanvas c, float W, VSettings S, double hueShift, double[] display, double[] peaks,
        float baseY, float maxH, float alpha, bool withGlow, bool withPeaks)
    {
        float marginX = W * (float)S.SideMargin / 100;
        float slot = (W - 2 * marginX) / S.BarCount;
        float barW = Math.Max(1, slot * (1 - (float)S.BarGap / 100));
        float minH = S.ZeroLine ? Math.Max(3, barW * 0.3f) : 0;
        float radius = S.RoundedBars ? barW / 2 : 0;
        double fade = S.VerticalFade / 100;
        bool byHeight = S.HeightDependentColor;

        for (int i = 0; i < S.BarCount; i++)
        {
            int si = S.SpectrumIndex(i);
            double v = si < display.Length ? display[si] : 0;
            float h = Math.Max(minH, (float)(v * maxH));
            if (h <= 0) continue;
            float x = marginX + i * slot + (slot - barW) / 2;
            float y = baseY - h;

            Rgb bottom, top, glow;
            if (byHeight)
            {
                // Verlauf über die volle Höhe, der Balken zeigt nur den unteren Teil
                bottom = Rgb.From(Colors.BarColor(S, hueShift, i, si, 0));
                top = Rgb.From(Colors.BarColor(S, hueShift, i, si, Math.Clamp(v, 0, 1)));
                glow = top;
            }
            else
            {
                var col = Colors.BarColor(S, hueShift, i, si, 0.5);
                bottom = Rgb.From(fade > 0 ? col with { L = col.L * (1 - fade * 0.7) } : col);
                top = Rgb.From(fade > 0 ? col with { L = col.L + fade * 12 } : col);
                glow = Rgb.From(col);
            }
            if (withGlow)
            {
                float g = (float)S.Glow;
                c.FillRect(x - g * 0.6f, y - g * 0.6f, barW + g * 1.2f, h + g * 0.6f, g * 0.6f + radius, glow, alpha * 0.12f);
                c.FillRect(x - g * 0.3f, y - g * 0.3f, barW + g * 0.6f, h + g * 0.3f, g * 0.3f + radius, glow, alpha * 0.18f);
            }
            if (radius > 0 && h > radius)
            {
                // Nur oben abgerundet: runde Kappe + gerader Körper
                c.FillRect(x, y, barW, Math.Min(h, radius * 2), radius, top, alpha);
                c.FillGradientRect(x, y + radius, barW, h - radius, bottom, top, alpha, alpha);
            }
            else
            {
                c.FillGradientRect(x, y, barW, h, bottom, top, alpha, alpha);
            }
        }

        if (withPeaks && S.ShowPeaks)
        {
            float capH = Math.Max(2, Math.Min(5, barW * 0.35f));
            for (int i = 0; i < S.BarCount; i++)
            {
                int si = S.SpectrumIndex(i);
                double p = si < peaks.Length ? peaks[si] : 0;
                if (p * maxH <= minH + capH) continue;
                float x = marginX + i * slot + (slot - barW) / 2;
                float y = baseY - (float)(p * maxH) - capH * 2;
                c.FillRect(x, y, barW, capH, S.RoundedBars ? capH / 2 : 0,
                    Rgb.From(Colors.BarColor(S, hueShift, i, si, 1, 22)), alpha);
            }
        }
    }

    private static void DrawNotice(ICanvas c, float W, float H, (string Text, double Until) notice, double now)
    {
        if (string.IsNullOrEmpty(notice.Text) || now > notice.Until) return;
        float alpha = (float)Math.Min(1, (notice.Until - now) / 500);
        float u = Math.Max(1, H / 1080);
        float size = 18 * u;
        float tw = c.MeasureText(notice.Text, size);
        float pad = size * 0.8f;
        float bw = tw + pad * 2, bh = size + pad * 1.2f;
        float x = (W - bw) / 2, y = H * 0.08f;
        c.FillRect(x, y, bw, bh, pad * 0.5f, new Rgb(0, 0, 0), 0.7f * alpha);
        c.DrawText(notice.Text, x + pad, y + (bh - size * 1.33f) / 2, size, new Rgb(1, 1, 1), alpha);
    }

    private static void DrawDebug(ICanvas c, float H, VSettings S, VisualizerCore core)
    {
        float u = Math.Max(1, H / 1080);
        float size = 14 * u;
        var mem = GC.GetTotalMemory(false) / 1048576.0;
        string[] lines =
        {
            $"Audio-Update: {core.AudioInterval:0} ms  |  Roh-Max: {core.DebugRawMax:0.00}  |  Referenzpegel: {core.RunningPeak:0.00}",
            $"Balken: {S.BarCount}  |  Frequenzbereich: {S.FreqRange}%  |  FPS-Limit: {S.MaxFps}  |  .NET-Speicher: {mem:0.0} MB",
            $"Bottom Visualizer Desktop {typeof(Painter).Assembly.GetName().Version?.ToString(3)} (Direct2D)",
        };
        c.FillRect(8 * u, 8 * u, 640 * u, 152 * u, 0, new Rgb(0, 0, 0), 0.6f);
        for (int i = 0; i < lines.Length; i++)
            c.DrawText(lines[i], 16 * u, (14 + i * 18) * u, size, new Rgb(1, 1, 1), 1);
        var raw = core.DebugRaw;
        if (raw.Length > 0)
        {
            double m = Math.Max(1e-9, raw.Max());
            float bw = 620 * u / raw.Length;
            for (int i = 0; i < raw.Length; i++)
            {
                float h = (float)(raw[i] / m * 80 * u);
                c.FillRect(16 * u + i * bw, 156 * u - h, Math.Max(1, bw - 1), h, 0,
                    i % 8 == 0 ? new Rgb(1, 1, 0.53f) : new Rgb(0.53f, 0.8f, 1), 1);
            }
        }
    }
}
