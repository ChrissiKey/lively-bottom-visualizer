using System.Text.Json.Nodes;

namespace BottomVisualizer.Desktop.Visualizer;

/// <summary>Musik-Kennzahlen für die Szene, einmal pro Frame aus dem Kern.</summary>
public readonly record struct SceneInput(double Level, double Bass, int KickCount, double KickStrength);

/// <summary>Rechteck relativ zum Bild (0–1).</summary>
public readonly record struct RelRect(float X0, float Y0, float X1, float Y1)
{
    public float W => X1 - X0;
    public float H => Y1 - Y0;
    public float CX => (X0 + X1) / 2;
    public float CY => (Y0 + Y1) / 2;
}

/// <summary>
/// Beschreibung eines Szenenbildes, aus der gleichnamigen .json-Datei.
/// Alle Angaben relativ zum Bild (0–1).
/// </summary>
public sealed class SceneConfig
{
    public record Lamp(float X, float Y, float R, Rgb Color);
    public record Reflection(float X, float Y0, float Y1, float W, Rgb Color);
    /// <summary>Bildteil, der sich im Wind bewegt: Drehung um (Px, Py) und/oder seitliches Schwanken.</summary>
    public record Sway(RelRect Area, float Px, float Py, float Angle, float Shift, float Speed);

    public List<Lamp> Lamps { get; } = new();
    public List<Reflection> Reflections { get; } = new();
    public List<Sway> Sways { get; } = new();
    public RelRect Sky = new(0, 0, 1, 0.3f);
    /// <summary>Hinterer Bereich (Wald und Himmel), in dem Blitze einschlagen und leuchten.</summary>
    public RelRect Back = new(0, 0, 1, 0.45f);
    public float Ground = 0.75f;

    public static SceneConfig Load(string imagePath)
    {
        var cfg = new SceneConfig();
        try
        {
            var json = Path.ChangeExtension(imagePath, ".json");
            if (!File.Exists(json) || new FileInfo(json).Length > 65536) return cfg;
            if (JsonNode.Parse(File.ReadAllText(json)) is not JsonObject o) return cfg;
            float F(JsonNode? n, float d) => JsonNum.TryGet(n, out double x) ? (float)Math.Clamp(x, -2, 2) : d;
            Rgb C(JsonNode? n) => Rgb.FromHex(n is JsonValue v && v.TryGetValue(out string? s) ? s : "#ffb347");
            RelRect R(JsonNode? n, RelRect d) => n is JsonObject r
                ? new RelRect(F(r["x0"], d.X0), F(r["y0"], d.Y0), F(r["x1"], d.X1), F(r["y1"], d.Y1)) : d;

            if (o["lamps"] is JsonArray lamps)
                foreach (var l in lamps.Take(32))
                    cfg.Lamps.Add(new Lamp(F(l?["x"], 0.5f), F(l?["y"], 0.3f), F(l?["r"], 0.08f), C(l?["color"])));
            if (o["reflections"] is JsonArray refl)
                foreach (var r in refl.Take(16))
                    cfg.Reflections.Add(new Reflection(F(r?["x"], 0.5f), F(r?["y0"], 0.75f), F(r?["y1"], 1f), F(r?["w"], 0.03f), C(r?["color"])));
            if (o["sway"] is JsonArray sway)
                foreach (var s in sway.Take(16))
                {
                    var area = R(s, new RelRect(0.4f, 0.4f, 0.6f, 0.6f));
                    cfg.Sways.Add(new Sway(area, F(s?["px"], area.CX), F(s?["py"], area.Y0),
                        F(s?["angle"], 0), F(s?["shift"], 0), F(s?["speed"], 1)));
                }
            cfg.Sky = R(o["sky"], cfg.Sky);
            cfg.Back = R(o["back"], new RelRect(cfg.Sky.X0, cfg.Sky.Y0, cfg.Sky.X1, Math.Min(1, cfg.Sky.Y1 + 0.2f)));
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
/// Regennacht über einem eigenen Bild: Regen in zwei Ebenen mit Wind, der auf dem
/// Boden aufschlägt, Tropfen auf der „Scheibe“, ziehende Wolken, Laternenschein,
/// Laterne und Bäume im Wind, schimmernde Spiegelungen und Blitze bei harten
/// Kicks hinten über Wald und Himmel. Ein Objekt pro Bildschirm.
/// Koordinaten in geräteunabhängigen Pixeln.
/// </summary>
public sealed class Scene
{
    private struct Drop { public float X, Y, Len, Speed, LandY; public bool Near; }
    private struct Splash { public float X, Y, Age, Size; }
    private struct Cloud { public float X, Y, Size, Speed, Shade; public bool Light; }
    private struct GlassDrop { public float X, Y, R, StartY, Wait, Vy, Age; }

    private readonly Random _rnd = new();
    private readonly List<Drop> _drops = new();
    private readonly List<Splash> _splashes = new();
    private readonly List<Cloud> _clouds = new();
    private readonly List<GlassDrop> _glass = new();
    private readonly List<(float X, float Y)> _bolt = new();
    private readonly List<(float X1, float Y1, float X2, float Y2)> _branches = new();
    private SceneConfig _cfg = new();
    private string _cfgFor = "";
    private double _lastNow;
    private int _lastKick;
    private double _flash;
    private double _boltAge = 9;
    private double _lastLightning = -99;
    private double _time;
    private float _windNow;
    private double _glassSpawn;
    private float _imgX, _imgY, _imgW = 1, _imgH = 1;

    private static readonly Rgb RainColor = new(0.78f, 0.84f, 0.95f);
    private static readonly Rgb CloudDark = new(0.08f, 0.10f, 0.15f);
    private static readonly Rgb CloudLight = new(0.30f, 0.34f, 0.44f);
    private static readonly Rgb FlashColor = new(0.80f, 0.85f, 1f);

    private float IX(float x) => _imgX + x * _imgW;
    private float IY(float y) => _imgY + y * _imgH;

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

        // Regen: Menge mit der Musik
        double intensity = S.RainAmount / 100 * (1 + S.RainMusic / 100 * input.Level * 2.5);
        int target = (int)Math.Min(4000, W * H / (1920.0 * 1080.0 / (u * u)) * 700 * intensity);
        while (_drops.Count < target) _drops.Add(NewDrop(W, H, u, true));
        if (_drops.Count > target) _drops.RemoveRange(target, Math.Min(_drops.Count - target, 40));

        for (int i = 0; i < _drops.Count; i++)
        {
            var d = _drops[i];
            d.X += _windNow * d.Speed * 0.45f * (float)dt;
            d.Y += d.Speed * (float)dt;
            if (d.Y >= d.LandY)
            {
                // Aufschlag am Boden: Spritzer, dann oben neu starten
                if (S.Splashes && _splashes.Count < 500 && d.LandY < H)
                {
                    float depth = Math.Clamp((d.LandY - IY(_cfg.Ground)) / Math.Max(1, H - IY(_cfg.Ground)), 0, 1);
                    _splashes.Add(new Splash
                    {
                        X = d.X, Y = d.LandY, Age = 0,
                        Size = (float)(1.2 + depth * 4 + _rnd.NextDouble() * 1.5) * u,
                    });
                }
                d = NewDrop(W, H, u, false);
            }
            else if (d.X < -200 * u || d.X > W + 200 * u)
            {
                d = NewDrop(W, H, u, false);
            }
            _drops[i] = d;
        }
        for (int i = _splashes.Count - 1; i >= 0; i--)
        {
            var s = _splashes[i];
            s.Age += (float)dt;
            if (s.Age > 0.28f) _splashes.RemoveAt(i);
            else _splashes[i] = s;
        }

        // Tropfen auf der Scheibe: bleiben kurz hängen, laufen dann herunter
        if (S.ScreenDrops && S.ScreenDropAmount > 0)
        {
            _glassSpawn += dt * S.ScreenDropAmount / 100 * 2.5 * (0.6 + intensity);
            while (_glassSpawn > 1 && _glass.Count < 120)
            {
                _glassSpawn -= 1;
                float r = (float)(4 + Math.Pow(_rnd.NextDouble(), 2) * 10) * u;
                float y = (float)(_rnd.NextDouble() * H * 0.85);
                _glass.Add(new GlassDrop
                {
                    X = (float)(_rnd.NextDouble() * W), Y = y, StartY = y, R = r,
                    Wait = (float)(0.5 + _rnd.NextDouble() * 4), Vy = 0, Age = 0,
                });
            }
            if (_glassSpawn > 1) _glassSpawn = 1;
        }
        for (int i = _glass.Count - 1; i >= 0; i--)
        {
            var g = _glass[i];
            g.Age += (float)dt;
            if (g.Age > g.Wait)
            {
                // größere Tropfen laufen schneller, ruckeln leicht
                g.Vy = Math.Min(g.Vy + (float)dt * g.R * 40, g.R * 60);
                g.Y += g.Vy * (float)dt * (float)(0.6 + 0.4 * Math.Abs(Math.Sin(_time * 3 + g.X)));
                g.X += (float)(Math.Sin(_time * 2 + g.StartY) * 4 * dt) * u;
            }
            if (g.Y - g.R > H || g.Age > 30) _glass.RemoveAt(i);
            else _glass[i] = g;
        }

        // Wolken
        if (_clouds.Count == 0)
            for (int i = 0; i < 11; i++)
                _clouds.Add(new Cloud
                {
                    X = (float)(_rnd.NextDouble() * 1.4 - 0.2), Y = (float)(_rnd.NextDouble() * 0.85),
                    Size = (float)(0.22 + _rnd.NextDouble() * 0.3), Speed = (float)(0.6 + _rnd.NextDouble() * 0.8),
                    Shade = (float)(0.35 + _rnd.NextDouble() * 0.35), Light = i % 3 == 0,
                });
        for (int i = 0; i < _clouds.Count; i++)
        {
            var c = _clouds[i];
            c.X += (float)(dt * c.Speed * (0.008 + S.CloudSpeed / 100 * 0.06) * (1 + _windNow));
            if (c.X > 1.35f) { c.X = -0.35f; c.Y = (float)(_rnd.NextDouble() * 0.85); }
            _clouds[i] = c;
        }

        // Blitze: bei harten Kicks, manchmal auch ohne Musik
        bool kick = input.KickCount != _lastKick;
        _lastKick = input.KickCount;
        double cooldown = 2.8 - S.LightningAmount / 100 * 2.2;
        if (S.Lightning && _time - _lastLightning > cooldown)
        {
            bool strike = kick && _rnd.NextDouble() < S.LightningAmount / 100 * Math.Clamp((input.KickStrength - 1.4) * 0.8, 0.15, 1);
            if (!strike && input.Level < 0.02)
                strike = _rnd.NextDouble() < S.LightningIdle / 100 * 0.06 * dt * 10;
            if (strike) Strike();
        }
        _boltAge += dt;
        double a = _boltAge;
        _flash = a < 0.06 ? 1 : a < 0.12 ? 0.35 : a < 0.2 ? 0.85 : Math.Max(0, 0.85 * Math.Exp(-(a - 0.2) / 0.18));
    }

    private Drop NewDrop(float W, float H, float u, bool anywhere)
    {
        bool near = _rnd.NextDouble() < 0.35;
        float speed = (float)((near ? 1300 : 800) + _rnd.NextDouble() * 400) * u;
        float groundY = Math.Min(H, IY(_cfg.Ground));
        // Perspektive: ferne Tropfen landen weiter oben (hinten), nahe weiter unten (vorne)
        float t = (float)_rnd.NextDouble();
        float landY = near
            ? groundY + (H - groundY) * (0.35f + 0.65f * t)
            : groundY + (H - groundY) * (0.45f * t);
        float startY = anywhere ? (float)(_rnd.NextDouble() * landY) : (float)(-_rnd.NextDouble() * H * 0.3);
        return new Drop
        {
            X = (float)(_rnd.NextDouble() * (W + 400 * u) - 200 * u - _windNow * 150 * u),
            Y = startY,
            Len = (float)((near ? 26 : 14) + _rnd.NextDouble() * 10) * u,
            Speed = speed,
            LandY = landY,
            Near = near,
        };
    }

    private void Strike()
    {
        _lastLightning = _time;
        _boltAge = 0;
        _bolt.Clear();
        _branches.Clear();
        // Blitz nur im hinteren Bereich: aus dem Himmel bis zur Waldkante
        var b = _cfg.Back;
        float x = IX(b.X0 + b.W * (0.15f + (float)_rnd.NextDouble() * 0.7f));
        float y = Math.Max(0, IY(_cfg.Sky.Y0));
        float end = IY(Math.Min(b.Y1, _cfg.Sky.Y1 + 0.08f + (float)_rnd.NextDouble() * 0.06f));
        float step = Math.Max(8, (end - y) / 14);
        float minX = IX(b.X0), maxX = IX(b.X1);
        _bolt.Add((x, y));
        while (y < end)
        {
            x = Math.Clamp(x + (float)((_rnd.NextDouble() - 0.5) * step * 1.6), minX, maxX);
            y += step * (float)(0.6 + _rnd.NextDouble() * 0.8);
            _bolt.Add((x, Math.Min(y, end)));
            if (_rnd.NextDouble() < 0.25)
            {
                float bx = x, by = y;
                for (int k = 0; k < 3; k++)
                {
                    float nx = Math.Clamp(bx + (float)((_rnd.NextDouble() - 0.3) * step * 1.5), minX, maxX);
                    float ny = Math.Min(by + step * 0.7f, end);
                    _branches.Add((bx, by, nx, ny));
                    bx = nx; by = ny;
                }
            }
        }
    }

    /// <summary>Hintergrund: Bild, Wind-Bewegung, Wolken, Blitz hinten, Licht, ferner Regen.</summary>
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

        // Laterne und Bäume bewegen sich im Wind
        if (S.SwayAmount > 0)
        {
            float strength = (float)(S.SwayAmount / 100) * (0.4f + Math.Min(1.6f, _windNow * 1.6f));
            foreach (var s in _cfg.Sways)
            {
                double ph = _time * s.Speed;
                float wave = (float)(Math.Sin(ph * 1.3) * 0.7 + Math.Sin(ph * 2.9 + 0.7) * 0.3);
                float angle = s.Angle * strength * wave;
                float shift = s.Shift * img.W * strength * wave;
                if (Math.Abs(angle) < 0.01f && Math.Abs(shift) < 0.2f) continue;
                c.DrawImagePiece(imagePath, img, s.Area, IX(s.Px), IY(s.Py), angle, shift);
            }
        }

        if (S.SceneDim > 0) c.FillRect(0, 0, W, H, 0, new Rgb(0, 0, 0), (float)(S.SceneDim / 100));

        float skyX0 = IX(_cfg.Sky.X0), skyX1 = IX(_cfg.Sky.X1), skyY0 = IY(_cfg.Sky.Y0), skyY1 = IY(_cfg.Sky.Y1);
        float skyW = skyX1 - skyX0, skyH = skyY1 - skyY0;

        // Blitz-Aufhellung nur hinten (Himmel und Wald), vor den Wolken
        if (_flash > 0.01)
        {
            var b = _cfg.Back;
            c.FillGlow(IX(b.CX), IY(b.Y0 + b.H * 0.35f), b.W * img.W * 0.6f, b.H * img.H * 0.8f, FlashColor, (float)(_flash * 0.30));
        }

        // Wolken: dunkle und hellere Schwaden, ziehen mit dem Wind
        if (S.Clouds && skyW > 0 && skyH > 0)
        {
            foreach (var cl in _clouds)
            {
                float cx = skyX0 + cl.X * skyW, cy = skyY0 + cl.Y * skyH * 0.85f;
                float r = cl.Size * skyW * 0.5f;
                float edge = Math.Clamp(Math.Min(cx - skyX0, skyX1 - cx) / (r * 0.6f + 1) + 0.3f, 0, 1);
                var col = cl.Light ? CloudLight : CloudDark;
                float alpha = cl.Shade * edge * (cl.Light ? 0.55f : 1f);
                c.FillGlow(cx, cy, r, r * 0.42f, col, alpha);
                c.FillGlow(cx + r * 0.4f, cy - r * 0.1f, r * 0.65f, r * 0.32f, col, alpha * 0.85f);
                c.FillGlow(cx - r * 0.45f, cy + r * 0.05f, r * 0.55f, r * 0.28f, col, alpha * 0.7f);
                if (_flash > 0.01)
                    c.FillGlow(cx, cy, r * 0.9f, r * 0.4f, FlashColor, (float)(_flash * 0.4 * edge));
            }
        }

        // Blitz selbst
        if (_flash > 0.01 && _boltAge < 0.3 && _bolt.Count > 1)
        {
            float boltA = (float)_flash;
            for (int k = 1; k < _bolt.Count; k++)
            {
                var p0 = _bolt[k - 1]; var p1 = _bolt[k];
                c.DrawLine(p0.X, p0.Y, p1.X, p1.Y, 7 * u, FlashColor, boltA * 0.25f);
                c.DrawLine(p0.X, p0.Y, p1.X, p1.Y, 2.2f * u, new Rgb(1, 1, 1), boltA);
            }
            foreach (var br in _branches)
                c.DrawLine(br.X1, br.Y1, br.X2, br.Y2, 1.2f * u, new Rgb(0.95f, 0.95f, 1), boltA * 0.7f);
        }

        // Laternen: warmer Schein, leicht flackernd
        foreach (var l in _cfg.Lamps)
        {
            double flicker = 1 - S.LampFlicker / 100 * 0.3 * (0.5 + 0.5 * Math.Sin(_time * 13.7 + l.X * 50) * Math.Sin(_time * 7.3));
            float a = (float)(S.LampGlow / 100 * 0.55 * flicker);
            float r = l.R * img.W;
            c.FillGlow(IX(l.X), IY(l.Y), r, r, l.Color, a);
            c.FillGlow(IX(l.X), IY(l.Y), r * 0.45f, r * 0.45f, l.Color, a * 0.8f);
        }

        // Spiegelungen auf dem nassen Boden
        foreach (var rf in _cfg.Reflections)
        {
            float y0 = IY(rf.Y0), y1 = IY(rf.Y1), x = IX(rf.X), w = rf.W * img.W;
            const int n = 10;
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

        DrawDrops(c, u, false);
    }

    /// <summary>Vordergrund: naher Regen, Spritzer, Tropfen auf der Scheibe.</summary>
    public void DrawFront(ICanvas c, VSettings S, float W, float H)
    {
        float u = Math.Max(0.5f, H / 1080f);
        DrawDrops(c, u, true);
        foreach (var s in _splashes)
        {
            float t = s.Age / 0.28f;
            c.FillEllipse(s.X, s.Y, s.Size * (0.6f + t * 1.6f), s.Size * (0.25f + t * 0.4f), RainColor, 0.4f * (1 - t));
            if (s.Size > 3 * u && t < 0.5f)
            {
                // kleine hochspringende Tröpfchen
                float h = s.Size * 2.2f * (float)Math.Sin(t * Math.PI * 2);
                c.FillEllipse(s.X - s.Size * 0.8f, s.Y - h, s.Size * 0.18f, s.Size * 0.18f, RainColor, 0.5f * (1 - t * 2));
                c.FillEllipse(s.X + s.Size * 0.7f, s.Y - h * 0.8f, s.Size * 0.15f, s.Size * 0.15f, RainColor, 0.5f * (1 - t * 2));
            }
        }
        if (!S.ScreenDrops) return;
        foreach (var g in _glass)
        {
            float fadeIn = Math.Min(1, g.Age * 4);
            // Spur des herunterlaufenden Tropfens
            if (g.Y - g.StartY > g.R)
                c.DrawLine(g.X, g.StartY, g.X, g.Y - g.R * 0.5f, g.R * 0.5f, RainColor, 0.10f * fadeIn);
            // Tropfen: dunkler Rand unten, heller Körper, heller Saum unten, Glanzpunkt oben links
            c.FillEllipse(g.X, g.Y + g.R * 0.2f, g.R * 1.1f, g.R * 1.2f, new Rgb(0, 0, 0), 0.30f * fadeIn);
            c.FillEllipse(g.X, g.Y, g.R, g.R * 1.1f, new Rgb(0.70f, 0.78f, 0.92f), 0.22f * fadeIn);
            c.FillEllipse(g.X, g.Y + g.R * 0.55f, g.R * 0.6f, g.R * 0.3f, new Rgb(0.9f, 0.93f, 1f), 0.25f * fadeIn);
            c.FillEllipse(g.X - g.R * 0.35f, g.Y - g.R * 0.45f, g.R * 0.3f, g.R * 0.24f, new Rgb(1, 1, 1), 0.8f * fadeIn);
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
            float y = Math.Min(d.Y, d.LandY);
            c.DrawLine(d.X, y, d.X - dx, y - d.Len, width, RainColor, alpha);
        }
    }
}
