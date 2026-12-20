using System.Diagnostics;

namespace BottomVisualizer.Desktop.Visualizer;

/// <summary>
/// Audio-Aufbereitung und Bewegung der Balken. Direkte Übertragung von
/// livelyAudioListener() und renderFrame() aus wallpaper/main.js.
/// Wird einmal für alle Bildschirme berechnet; jeder Bildschirm zeichnet nur.
/// </summary>
public sealed class VisualizerCore
{
    private readonly object _gate = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    public VSettings S { get; private set; } = new();

    // Zustand (wie in main.js)
    private double[] _prevTarget = Array.Empty<double>();
    private double[] _curTarget = Array.Empty<double>();
    private double[] _barPeak = Array.Empty<double>();
    private double[] _raw = Array.Empty<double>();
    private double[] _norm = Array.Empty<double>();
    public double[] Display { get; private set; } = Array.Empty<double>();
    public double[] Peaks { get; private set; } = Array.Empty<double>();
    private double[] _peakHold = Array.Empty<double>();

    private double _lastAudioTime;
    private double _audioInterval = 33;
    private double _runningPeak;
    private double _maxEverPeak;
    private double _lastFrame;

    public double HueShift { get; private set; }

    // Musik-Kennzahlen für die Szene
    /// <summary>Gesamtpegel 0–1 (geglättet).</summary>
    public double Level { get; private set; }
    /// <summary>Bass-Pegel 0–1 (geglättet).</summary>
    public double Bass { get; private set; }
    /// <summary>Zählt harte Kicks hoch (Bass springt deutlich über seinen Durchschnitt).</summary>
    public int KickCount { get; private set; }
    /// <summary>Stärke des letzten Kicks (Verhältnis zum Durchschnitt).</summary>
    public double KickStrength { get; private set; }
    private double _bassAvg;
    private double _lastKick;
    public int IdleFrames { get; private set; }

    // Diagnose
    public double DebugRawMax { get; private set; }
    public double[] DebugRaw { get; private set; } = Array.Empty<double>();
    public double AudioInterval => _audioInterval;
    public double RunningPeak => _runningPeak;

    public double Now => _clock.Elapsed.TotalMilliseconds;

    public void SetSettings(VSettings s)
    {
        lock (_gate)
        {
            bool reset = s.AutoGain != S.AutoGain;
            S = s;
            EnsureArrays();
            if (reset)
            {
                _runningPeak = 0;
                _maxEverPeak = 0;
                Array.Clear(_barPeak);
            }
            IdleFrames = 0;
        }
    }

    private void EnsureArrays()
    {
        int n = S.SpectrumBarCount;
        if (_curTarget.Length == n) return;
        _prevTarget = new double[n];
        _curTarget = new double[n];
        Display = new double[n];
        Peaks = new double[n];
        _peakHold = new double[n];
        _barPeak = new double[n];
        _raw = new double[n];
        _norm = new double[n];
    }

    /// <summary>Neue Frequenzwerte (128 Bänder, Index 0 = tiefste). Entspricht livelyAudioListener.</summary>
    public void OnAudio(double[] src)
    {
        if (src.Length < 4) return;
        lock (_gate)
        {
            var S = this.S;
            EnsureArrays();
            double now = Now;
            if (_lastAudioTime > 0)
            {
                double dtA = now - _lastAudioTime;
                if (dtA > 5 && dtA < 1000) _audioInterval = _audioInterval * 0.8 + dtA * 0.2;
            }
            _lastAudioTime = now;

            int n = S.SpectrumBarCount;
            int first = S.IncludeLowestBin ? 0 : 1;
            int usable = Math.Max(4, (int)Math.Floor((src.Length - first) * (S.FreqRange / 100)));
            double k = 1 + S.FreqCurve / 100 * 2;
            double comp = S.BassCompensation / 100 * 4;
            double gamma = 0.4 + S.Contrast / 100 * 1.2;

            double frameMax = 0;
            for (int i = 0; i < n; i++)
            {
                double a = usable * Math.Pow((double)i / n, k);
                double b = usable * Math.Pow((double)(i + 1) / n, k);
                double v;
                if (b - a < 1)
                {
                    double pos = first + (a + b) / 2;
                    int lo = Math.Min((int)Math.Floor(pos), src.Length - 1);
                    int hi = Math.Min(lo + 1, src.Length - 1);
                    double f = pos - lo;
                    v = Math.Abs(src[lo]) * (1 - f) + Math.Abs(src[hi]) * f;
                }
                else
                {
                    v = 0;
                    int lo = first + (int)Math.Floor(a);
                    int hi = Math.Min(first + (int)Math.Ceiling(b), src.Length);
                    for (int j = lo; j < hi; j++)
                    {
                        double m = Math.Abs(src[j]);
                        if (m > v) v = m;
                    }
                }
                double t = n > 1 ? (double)i / (n - 1) : 0;
                v *= 1 + comp * t;
                if (!double.IsFinite(v)) v = 0;
                _raw[i] = v;
                if (v > frameMax) frameMax = v;
            }

            double scale;
            if (S.AutoGain)
            {
                _maxEverPeak = Math.Max(frameMax, _maxEverPeak * Math.Pow(0.5, _audioInterval / 90000));
                double decay = Math.Pow(0.5, _audioInterval / 4000);
                _runningPeak = Math.Max(frameMax, Math.Max(_runningPeak * decay, _maxEverPeak * 0.08));
                scale = _runningPeak > 0 ? 1 / _runningPeak : 0;
            }
            else scale = 1;
            scale *= S.Sensitivity / 100;

            double perMix = S.PerBarGain / 100;
            double barDecay = Math.Pow(0.5, _audioInterval / 3000);
            double noiseFloor = S.AutoGain ? _runningPeak * 0.03 : 0.02;
            for (int i = 0; i < n; i++)
            {
                double g = Math.Clamp(_raw[i] * scale, 0, 1);
                double v = g;
                if (perMix > 0)
                {
                    _barPeak[i] = Math.Max(_raw[i], Math.Max(_barPeak[i] * barDecay, noiseFloor));
                    double p = _barPeak[i] > 0 ? Math.Clamp(_raw[i] / _barPeak[i] * (S.Sensitivity / 100), 0, 1) : 0;
                    v = g * (1 - perMix) + p * perMix;
                }
                _norm[i] = v;
            }

            double sharp = S.Sharpen / 100 * 1.5;
            for (int i = 0; i < n; i++)
            {
                double v = _norm[i];
                if (sharp > 0 && n > 2)
                {
                    double l = _norm[i > 0 ? i - 1 : i + 1];
                    double r = _norm[i < n - 1 ? i + 1 : i - 1];
                    double blur = (l + 2 * v + r) / 4;
                    v = Math.Clamp(v + sharp * (v - blur), 0, 1);
                }
                _prevTarget[i] = _curTarget[i];
                _curTarget[i] = Math.Pow(v, gamma);
            }

            // Kick-Erkennung auf den rohen Bändern ≈ 40–130 Hz
            double bassRaw = 0;
            int bassEnd = Math.Min(src.Length, 10);
            for (int j = 1; j < bassEnd; j++) bassRaw = Math.Max(bassRaw, Math.Abs(src[j]));
            if (_bassAvg <= 0) _bassAvg = bassRaw;
            double ratio = _bassAvg > 1e-6 ? bassRaw / _bassAvg : 0;
            if (ratio > 1.7 && bassRaw > _runningPeak * 0.3 && now - _lastKick > 220)
            {
                _lastKick = now;
                KickStrength = ratio;
                KickCount++;
            }
            _bassAvg = _bassAvg * 0.93 + bassRaw * 0.07;

            if (S.Debug)
            {
                DebugRawMax = frameMax;
                DebugRaw = src.Select(Math.Abs).ToArray();
            }
            if (frameMax > 0) IdleFrames = 0;
        }
    }

    /// <summary>Einen Frame weiterrechnen (Interpolation, Glättung, Spitzen). Entspricht dem Anfang von renderFrame.</summary>
    public void Update()
    {
        lock (_gate)
        {
            var S = this.S;
            EnsureArrays();
            double now = Now;
            double dt = _lastFrame > 0 ? Math.Min(100, now - _lastFrame) : 16;
            _lastFrame = now;
            double dts = dt / 1000;

            bool audioStale = _lastAudioTime == 0 || now - _lastAudioTime > 1500;
            double lerpT = Math.Clamp((now - _lastAudioTime) / Math.Max(1, _audioInterval), 0, 1);
            double tauRise = 5 + Math.Pow(S.SmoothRise / 100, 2) * 400;
            double tauFall = 5 + Math.Pow(S.SmoothFall / 100, 2) * 400;
            double kRise = 1 - Math.Exp(-dt / tauRise);
            double kFall = 1 - Math.Exp(-dt / tauFall);
            double peakSpeed = 0.15 + Math.Pow(S.PeakFall / 100, 2) * 3;

            double motion = 0;
            for (int i = 0; i < Display.Length; i++)
            {
                double target = audioStale ? 0 : _prevTarget[i] + (_curTarget[i] - _prevTarget[i]) * lerpT;
                double d = Display[i];
                double v = d + (target - d) * (target > d ? kRise : kFall);
                if (v < 1e-4) v = 0;
                Display[i] = v;
                if (v >= Peaks[i])
                {
                    Peaks[i] = v;
                    _peakHold[i] = now + 250;
                }
                else if (now > _peakHold[i])
                {
                    Peaks[i] = Math.Max(v, Peaks[i] - peakSpeed * dts);
                }
                motion += Math.Abs(v - d) + (S.ShowPeaks ? Peaks[i] - v : 0);
            }

            HueShift = (HueShift + S.RainbowSpeed * 1.5 * dts) % 360;

            // Pegel für die Szene (weich, damit Regen und Wind nicht zappeln)
            double lvl = 0, bass = 0;
            int nb = Math.Max(1, Display.Length / 8);
            for (int i = 0; i < Display.Length; i++) { lvl += Display[i]; if (i < nb) bass += Display[i]; }
            lvl = Display.Length > 0 ? lvl / Display.Length : 0;
            bass /= nb;
            double ks = 1 - Math.Exp(-dt / 600);
            Level += (lvl - Level) * ks;
            Bass += (bass - Bass) * ks;
            bool rainbowMoving = S.RainbowSpeed > 0 && (S.ColorMode == 0 || S.ColorMode == 5);
            if (motion < 0.0005 && !rainbowMoving && !S.Debug) IdleFrames++;
            else IdleFrames = 0;
        }
    }

    /// <summary>Kopie der aktuellen Werte für einen Zeichen-Durchgang.</summary>
    public void Snapshot(ref double[] display, ref double[] peaks)
    {
        lock (_gate)
        {
            if (display.Length != Display.Length) display = new double[Display.Length];
            if (peaks.Length != Peaks.Length) peaks = new double[Peaks.Length];
            Array.Copy(Display, display, Display.Length);
            Array.Copy(Peaks, peaks, Peaks.Length);
        }
    }

    public void WakeUp()
    {
        IdleFrames = 0;
    }
}
