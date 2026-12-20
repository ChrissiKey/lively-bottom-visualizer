using System.Runtime.InteropServices;
using Vortice.Direct2D1;
using Vortice.DirectWrite;

namespace BottomVisualizer.Desktop.Visualizer;

/// <summary>
/// Eigener Zeichen-Thread: rechnet die Balken einmal pro Frame und zeichnet sie
/// auf alle Bildschirme. Takt über DwmFlush (Bildwiederholrate des Monitors),
/// begrenzt durch „Maximale Bildrate“. Leerlauf bei Stille: 5 Frames pro Sekunde.
/// </summary>
public sealed class RenderLoop : IDisposable
{
    private readonly VisualizerCore _core;
    private readonly Notice _notice;
    private readonly Thread _thread;
    private readonly object _gate = new();
    private List<DesktopWindow> _windows = new();
    private volatile bool _running = true;
    private volatile bool _redraw = true;
    private long _lastBeat = Environment.TickCount64;

    /// <summary>Zeitpunkt des letzten Durchgangs (für den Wächter).</summary>
    public long LastBeat => Interlocked.Read(ref _lastBeat);

    /// <summary>Beim nächsten Durchgang sicher zeichnen (auch im Leerlauf), z. B. nach Einstellungsänderung.</summary>
    public void Invalidate() => _redraw = true;

    [DllImport("dwmapi.dll")]
    private static extern int DwmFlush();

    public RenderLoop(VisualizerCore core, Notice notice)
    {
        _core = core;
        _notice = notice;
        _thread = new Thread(Run) { IsBackground = true, Name = "Render", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
    }

    public void SetWindows(IEnumerable<DesktopWindow> windows)
    {
        lock (_gate) _windows = windows.ToList();
        _redraw = true;
    }

    private void Run()
    {
        GpuContext? gpu = null;
        var canvases = new Dictionary<DesktopWindow, D2DCanvas>();
        var painters = new Dictionary<DesktopWindow, Painter>();
        double[] display = Array.Empty<double>(), peaks = Array.Empty<double>();
        double lastFrame = 0;
        try
        {
            gpu = new GpuContext();
        }
        catch (Exception ex)
        {
            Log.Error("Direct2D init", ex);
            return;
        }


        while (_running)
        {
            Interlocked.Exchange(ref _lastBeat, Environment.TickCount64);
            try
            {
                List<DesktopWindow> windows;
                lock (_gate) windows = _windows;

                // Zeichenflächen entfernter Fenster freigeben
                foreach (var gone in canvases.Keys.Where(w => !windows.Contains(w)).ToList())
                {
                    canvases[gone].Dispose();
                    canvases.Remove(gone);
                    painters.Remove(gone);
                }

                var active = windows.Where(w => w.Attached && !w.IsPaused && !w.IsDisposed).ToList();
                var notice = _notice.Get();
                double now = _core.Now;
                bool noticeActive = notice.Until > now;

                bool mustDraw = _redraw || active.Any(w => !canvases.ContainsKey(w));
                bool sceneRunning = _core.S.SceneActive; // Regen bewegt sich immer
                if (active.Count == 0 || (_core.IdleFrames > 30 && !noticeActive && !mustDraw && !sceneRunning))
                {
                    // Nichts zu tun oder Stille: selten prüfen
                    if (active.Count > 0) _core.Update();
                    Thread.Sleep(200);
                    if (active.Count == 0 || (_core.IdleFrames > 30 && !_redraw && !sceneRunning)) continue;
                }
                _redraw = false;

                // Takt: auf das nächste Bild des Monitors warten
                if (DwmFlush() != 0) Thread.Sleep(8);
                now = _core.Now;
                var S = _core.S;
                if (!mustDraw && S.MaxFps < 60 && lastFrame > 0 && now - lastFrame < 1000 / S.MaxFps - 1) continue;
                lastFrame = now;

                _core.Update();
                _core.Snapshot(ref display, ref peaks);
                double hue = _core.HueShift;
                var sceneInput = new SceneInput(_core.Level, _core.Bass, _core.KickCount, _core.KickStrength);

                foreach (var w in active)
                {
                    if (!canvases.TryGetValue(w, out var canvas))
                    {
                        canvas = new D2DCanvas(gpu);
                        canvases[w] = canvas;
                        painters[w] = new Painter();
                    }
                    if (!canvas.Prepare(w.Hwnd, w.PixelWidth, w.PixelHeight, w.Dpi)) continue;
                    float scale = w.Dpi / 96f;
                    canvas.Begin();
                    painters[w].Draw(canvas, w.PixelWidth / scale, w.PixelHeight / scale, S, hue, display, peaks,
                        notice, now, S.Debug ? _core : null, sceneInput);
                    canvas.End();
                }
            }
            catch (Exception ex)
            {
                Log.Error("RenderLoop", ex);
                foreach (var c in canvases.Values) c.Dispose();
                canvases.Clear();
                painters.Clear();
                // Grafikgerät komplett neu anlegen (z. B. nach Treiber-Update)
                try { gpu?.Dispose(); gpu = new GpuContext(); }
                catch (Exception ex2) { Log.Error("GpuContext", ex2); }
                Thread.Sleep(1000);
            }
        }

        foreach (var c in canvases.Values) c.Dispose();
        gpu?.Dispose();
    }

    public void Dispose()
    {
        _running = false;
        _thread.Join(2000);
    }
}
