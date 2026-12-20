using System.Text.Json.Nodes;

namespace BottomVisualizer.Desktop.Visualizer;

/// <summary>Musik-Kennzahlen für die Szene, einmal pro Frame aus dem Kern.</summary>
public readonly record struct SceneInput(double Level, double Bass, int KickCount, double KickStrength);

/// <summary>
/// Beschreibung eines Szenenbildes, aus der gleichnamigen .json-Datei.
/// Alle Angaben relativ zum Bild (0–1).
/// </summary>
public sealed class SceneConfig
{
    public record Lamp(float X, float Y, float R, Rgb Color);
    public record Reflection(float X, float Y0, float Y1, float W, Rgb Color);

    public List<Lamp> Lamps { get; } = new();
    public List<Reflection> Reflections { get; } = new();
    public float SkyX0 = 0, SkyY0 = 0, SkyX1 = 1, SkyY1 = 0.3f;
    public float Ground = 0.75f;

    public static SceneConfig Load(string imagePath)
    {
        var cfg = new SceneConfig();
        try
        {
            var json = Path.ChangeExtension(imagePath, ".json");
            if (!File.Exists(json) || new FileInfo(json).Length > 65536) return cfg;
            if (JsonNode.Parse(File.ReadAllText(json)) is not JsonObject o) return cfg;
            float F(JsonNode? n, float d) => n is JsonValue v && v.TryGetValue(out double x) && double.IsFinite(x) ? (float)Math.Clamp(x, -1, 2) : d;
            Rgb C(JsonNode? n) => Rgb.FromHex(n is JsonValue v && v.TryGetValue(out string? s) ? s : "#ffb347");
            if (o["lamps"] is JsonArray lamps)
                foreach (var l in lamps.Take(32))
                    cfg.Lamps.Add(new Lamp(F(l?["x"], 0.5f), F(l?["y"], 0.3f), F(l?["r"], 0.08f), C(l?["color"])));
            if (o["reflections"] is JsonArray refl)
                foreach (var r in refl.Take(16))
                    cfg.Reflections.Add(new Reflection(F(r?["x"], 0.5f), F(r?["y0"], 0.75f), F(r?["y1"], 1f), F(r?["w"], 0.03f), C(r?["color"])));
            if (o["sky"] is JsonObject sky)
            {
                cfg.SkyX0 = F(sky["x0"], 0); cfg.SkyY0 = F(sky["y0"], 0);
                cfg.SkyX1 = F(sky["x1"], 1); cfg.SkyY1 = F(sky["y1"], 0.3f);
            }
            cfg.Ground = F(o["ground"], 0.75f);
        }
        catch (Exception ex)
        {
            Log.Error("SceneConfig", ex);
        }
        return cfg;
    }
}

/// <summary>
/// Regennacht über einem eigenen Bild: Regen in zwei Ebenen mit Wind, Spritzer,
/// ziehende Wolken, Laternenschein, schimmernde Spiegelungen und Blitze bei
/// harten Kicks. Ein Objekt pro Bildschirm (Tropfen hängen von der Größe ab).
/// Koordinaten in geräteunabhängigen Pixeln.
/// </summary>
public sealed class Scene
{
    private struct Drop { public float X, Y, Len, Speed; public bool Near; }
    private struct Splash { public float X, Y, Age, Size; }
    private struct Cloud { public float X, Y, Size, Speed, Shade; }

    private readonly Random _rnd = new();
    private readonly List<Drop> _drops = new();
    private readonly List<Splash> _splashes = new();
    private readonly List<Cloud> _clouds = new();
    private readonly List<(float X, float Y)> _bolt = new();
    private readonly List<(float X1, float Y1, float X2, float Y2)> _branches = new();
    private SceneConfig _cfg = new();
    private string _cfgFor = "";
    private double _lastNow;
    private int _lastKick;
    private double _flash;          // 0–1, Helligkeit des Blitzes
    private double _boltAge = 9;    // Sekunden seit dem Blitz
    private double _lastLightning = -99;
    private double _time;
    private float _windNow;
    private float _imgX, _imgY, _imgW = 1, _imgH = 1; // Bildfläche vom letzten Zeichnen

    private static readonly Rgb RainColor = new(0.78f, 0.84f, 0.95f);
    private static readonly Rgb CloudColor = new(0.10f, 0.12f, 0.17f);
    private static readonly Rgb FlashColor = new(0.80f, 0.85f, 1f);

    /// <summary>Szene weiterrechnen.</summary>
    public void Update(VSettings S, SceneInput input, float W, float H, double now)
    {
        double dt = _lastNow > 0 ? Math.Clamp((now - _lastNow) / 1000, 0, 0.1) : 0.016;
        _lastNow = now;
        _time += dt;
        float u = Math.Max(0.5f, H / 1080f);

        // Wind: Grundwert + Musik + leichte Böen
        float gust = (float)(Math.Sin(_time * 0.37) * 0.5 + Math.Sin(_time * 0.11 + 1.3) * 0.5) * 0.15f;
        float windTarget = (float)(S.Wind / 100 + S.WindMusic / 100 * input.Level * 1.4) + gust * (float)(S.Wind / 100 + 0.2);
        _windNow += (windTarget - _windNow) * (float)(1 - Math.Exp(-dt / 1.2));

        // Regenmenge: Grundwert, mit Musik stärker
        double intensity = S.RainAmount / 100 * (1 + S.RainMusic / 100 * input.Level * 2.5);
        int target = (int)Math.Min(4000, W * H / (1920.0 * 1080.0 / (u * u)) * 700 * intensity);
        while (_drops.Count < target) _drops.Add(NewDrop(W, H, u, true));
        if (_drops.Count > target) _drops.RemoveRange(target, Math.Min(_drops.Count - target, 40)); // sanft weniger

        float groundY = _imgY + _imgH * Math.Clamp(_cfg.Ground, 0.3f, 1f);
        for (int i = 0; i < _drops.Count; i++)
        {
            var d = _drops[i];
            float vx = _windNow * d.Speed * 0.45f;
            d.X += vx * (float)dt;
            d.Y += d.Speed * (float)dt;
            bool landed = d.Near && S.Splashes && d.Y > groundY && _rnd.NextDouble() < 0.06 + (d.Y - groundY) / (H - groundY + 1) * 0.5;
            if (landed && _splashes.Count < 400)
                _splashes.Add(new Splash { X = d.X, Y = d.Y, Age = 0, Size = (float)(2 + _rnd.NextDouble() * 4) * u });
            if (landed || d.Y - d.Len > H || d.X < -200 * u || d.X > W + 200 * u)
                d = NewDrop(W, H, u, false);
            _drops[i] = d;
        }
        for (int i = _splashes.Count - 1; i >= 0; i--)
        {
            var s = _splashes[i];
            s.Age += (float)dt;
            if (s.Age > 0.25f) _splashes.RemoveAt(i);
            else _splashes[i] = s;
        }

        // Wolken
        if (_clouds.Count == 0)
            for (int i = 0; i < 9; i++)
                _clouds.Add(new Cloud
                {
                    X = (float)_rnd.NextDouble(), Y = (float)_rnd.NextDouble(),
                    Size = (float)(0.18 + _rnd.NextDouble() * 0.25), Speed = (float)(0.6 + _rnd.NextDouble() * 0.8),
                    Shade = (float)(0.35 + _rnd.NextDouble() * 0.35),
                });
        for (int i = 0; i < _clouds.Count; i++)
        {
            var c = _clouds[i];
            c.X += (float)(dt * c.Speed * (0.004 + S.CloudSpeed / 100 * 0.03) * (1 + _windNow));
            if (c.X > 1.25f) { c.X = -0.25f; c.Y = (float)_rnd.NextDouble(); }
            _clouds[i] = c;
        }

        // Blitze: bei harten Kicks, manchmal auch ohne Musik
        bool kick = input.KickCount != _lastKick;
        _lastKick = input.KickCount;
        double cooldown = 2.8 - S.LightningAmount / 100 * 2.2;
        if (S.Lightning && _time - _lastLightning > cooldown)
        {
            bool strike = kick && _rnd.NextDouble() < S.LightningAmount / 100 * Math.Clamp((input.KickStrength - 1.4) * 0.8, 0.15, 1) ;
            if (!strike && input.Level < 0.02)
                strike = _rnd.NextDouble() < S.LightningIdle / 100 * 0.06 * dt * 10;
            if (strike) Strike(W, H);
        }
        _boltAge += dt;
        // Blitz flackert zweimal und klingt ab
        double a = _boltAge;
        _flash = a < 0.06 ? 1 : a < 0.12 ? 0.35 : a < 0.2 ? 0.85 : Math.Max(0, 0.85 * Math.Exp(-(a - 0.2) / 0.18));
    }

    private Drop NewDrop(float W, float H, float u, bool anywhere)
    {
        bool near = _rnd.NextDouble() < 0.35;
        float speed = (float)((near ? 1300 : 800) + _rnd.NextDouble() * 400) * u;
        float spanX = W + 400 * u;
        return new Drop
        {
            X = (float)(_rnd.NextDouble() * spanX - 200 * u - _windNow * 150 * u),
            Y = anywhere ? (float)(_rnd.NextDouble() * H) : (float)(-_rnd.NextDouble() * H * 0.3),
            Len = (float)((near ? 26 : 14) + _rnd.NextDouble() * 10) * u,
            Speed = speed,
            Near = near,
        };
    }

    private void Strike(float W, float H)
    {
        _lastLightning = _time;
        _boltAge = 0;
        _bolt.Clear();
        _branches.Clear();
        // Zickzack-Linie von oben durch den Himmelsbereich
        float x = _imgX + (float)(_cfg.SkyX0 + (_cfg.SkyX1 - _cfg.SkyX0) * (0.2 + _rnd.NextDouble() * 0.6)) * _imgW;
        float y = Math.Max(0, _imgY + _cfg.SkyY0 * _imgH);
        float end = _imgY + (_cfg.SkyY1 + (float)_rnd.NextDouble() * 0.1f) * _imgH;
        float step = Math.Max(8, (end - y) / 14);
        _bolt.Add((x, y));
        while (y < end)
        {
            x += (float)((_rnd.NextDouble() - 0.5) * step * 1.6);
            y += step * (float)(0.6 + _rnd.NextDouble() * 0.8);
            _bolt.Add((x, y));
            if (_rnd.NextDouble() < 0.25)
            {
                float bx = x, by = y;
                for (int k = 0; k < 3; k++)
                {
                    float nx = bx + (float)((_rnd.NextDouble() - 0.3) * step * 1.5), ny = by + step * 0.7f;
                    _branches.Add((bx, by, nx, ny));
                    bx = nx; by = ny;
                }
            }
        }
    }

    /// <summary>Hintergrund: Bild, Abdunkeln, Wolken, Lichtschein, Spiegelungen, ferner Regen, Blitz.</summary>
    public void DrawBack(ICanvas c, VSettings S, string imagePath, float W, float H)
    {
        if (_cfgFor != imagePath)
        {
            _cfg = SceneConfig.Load(imagePath);
            _cfgFor = imagePath;
        }
        float u = Math.Max(0.5f, H / 1080f);
        var img = c.DrawImageCover(imagePath, W, H);
        if (img.W <= 0) return;
        (_imgX, _imgY, _imgW, _imgH) = img;
        if (S.SceneDim > 0) c.FillRect(0, 0, W, H, 0, new Rgb(0, 0, 0), (float)(S.SceneDim / 100));

        float IX(float x) => img.X + x * img.W;
        float IY(float y) => img.Y + y * img.H;
        float skyX0 = IX(_cfg.SkyX0), skyX1 = IX(_cfg.SkyX1), skyY0 = IY(_cfg.SkyY0), skyY1 = IY(_cfg.SkyY1);
        float skyW = skyX1 - skyX0, skyH = skyY1 - skyY0;

        // Wolken (dunkel, im Blitz von innen beleuchtet)
        if (S.Clouds && skyW > 0 && skyH > 0)
        {
            foreach (var cl in _clouds)
            {
                float cx = skyX0 + cl.X * skyW, cy = skyY0 + cl.Y * skyH * 0.9f;
                float r = cl.Size * skyW * 0.5f;
                // nur im Himmelsbereich zeichnen (weich ausblenden am Rand)
                float edge = Math.Clamp(Math.Min(cx - skyX0, skyX1 - cx) / (r * 0.8f + 1), 0, 1);
                float alpha = cl.Shade * edge;
                c.FillGlow(cx, cy, r, r * 0.45f, CloudColor, alpha);
                c.FillGlow(cx + r * 0.35f, cy - r * 0.08f, r * 0.7f, r * 0.35f, CloudColor, alpha * 0.8f);
                if (_flash > 0.01)
                    c.FillGlow(cx, cy, r * 0.9f, r * 0.4f, FlashColor, (float)(_flash * 0.35 * edge));
            }
        }

        // Laternen: warmer Schein, leicht flackernd, pulsiert etwas mit dem Bass
        foreach (var l in _cfg.Lamps)
        {
            double flicker = 1 - S.LampFlicker / 100 * 0.3 * (0.5 + 0.5 * Math.Sin(_time * 13.7 + l.X * 50) * Math.Sin(_time * 7.3));
            float a = (float)(S.LampGlow / 100 * 0.55 * flicker);
            float r = l.R * img.W;
            c.FillGlow(IX(l.X), IY(l.Y), r, r, l.Color, a);
            c.FillGlow(IX(l.X), IY(l.Y), r * 0.45f, r * 0.45f, l.Color, a * 0.8f);
        }

        // Spiegelungen auf dem nassen Boden: schimmernde Lichtstreifen
        foreach (var rf in _cfg.Reflections)
        {
            float y0 = IY(rf.Y0), y1 = IY(rf.Y1), x = IX(rf.X), w = rf.W * img.W;
            int n = 10;
            for (int k = 0; k < n; k++)
            {
                float t = (k + 0.5f) / n;
                float y = y0 + (y1 - y0) * t;
                double shimmer = 0.5 + 0.5 * Math.Sin(_time * 3.1 + k * 1.7) * Math.Sin(_time * 1.3 + k);
                float wobble = (float)Math.Sin(_time * 2.3 + k * 0.9) * w * 0.25f;
                c.FillGlow(x + wobble, y, w * (0.6f + t * 0.6f), (y1 - y0) / n * 0.9f, rf.Color,
                    (float)(S.LampGlow / 100 * 0.22 * shimmer * (1 - t * 0.5)));
            }
        }

        // Ferner Regen (hinter den Balken)
        DrawDrops(c, u, false);

        // Blitz: Linie im Himmel und Aufhellung
        if (_flash > 0.01)
        {
            if (_boltAge < 0.3 && _bolt.Count > 1)
            {
                float boltA = (float)(_flash);
                for (int k = 1; k < _bolt.Count; k++)
                {
                    var p0 = _bolt[k - 1]; var p1 = _bolt[k];
                    c.DrawLine(p0.X, p0.Y, p1.X, p1.Y, 7 * u, FlashColor, boltA * 0.25f);
                    c.DrawLine(p0.X, p0.Y, p1.X, p1.Y, 2.2f * u, new Rgb(1, 1, 1), boltA);
                }
                foreach (var b in _branches)
                    c.DrawLine(b.X1, b.Y1, b.X2, b.Y2, 1.2f * u, new Rgb(0.95f, 0.95f, 1), boltA * 0.7f);
            }
            if (skyW > 0) c.FillGlow((skyX0 + skyX1) / 2, skyY0 + skyH * 0.4f, skyW * 0.7f, skyH * 1.2f, FlashColor, (float)(_flash * 0.45));
            c.FillRect(0, 0, W, H, 0, FlashColor, (float)(_flash * 0.10));
        }
    }

    /// <summary>Vordergrund: naher Regen und Spritzer (über den Balken).</summary>
    public void DrawFront(ICanvas c, float W, float H)
    {
        float u = Math.Max(0.5f, H / 1080f);
        DrawDrops(c, u, true);
        foreach (var s in _splashes)
        {
            float t = s.Age / 0.25f;
            c.FillEllipse(s.X, s.Y, s.Size * (0.6f + t * 1.6f), s.Size * (0.25f + t * 0.4f), RainColor, 0.35f * (1 - t));
        }
    }

    private void DrawDrops(ICanvas c, float u, bool near)
    {
        float width = near ? 1.4f * u : 0.9f * u;
        float alpha = near ? 0.32f : 0.17f;
        foreach (var d in _drops)
        {
            if (d.Near != near) continue;
            float dx = _windNow * 0.45f * d.Len;
            c.DrawLine(d.X, d.Y, d.X - dx, d.Y - d.Len, width, RainColor, alpha);
        }
    }
}
