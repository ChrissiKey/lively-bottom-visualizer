using System.Diagnostics;

namespace BottomVisualizer.Desktop;

/// <summary>
/// Wächter: prüft alle 5 Sekunden, ob Zeichen-Thread und Oberfläche noch
/// arbeiten. Hängt einer davon zu lange, startet sich das Programm neu.
/// Nach einem Absturz startet es sich ebenfalls neu (höchstens einmal pro Minute).
/// </summary>
internal sealed class Watchdog : IDisposable
{
    private static readonly long StartedAt = Environment.TickCount64;
    private static int _restarting;
    private readonly Func<long> _renderBeat;
    private readonly SynchronizationContext _ui;
    private readonly System.Threading.Timer _timer;
    private long _uiBeat = Environment.TickCount64;

    public Watchdog(Func<long> renderBeat, SynchronizationContext ui)
    {
        _renderBeat = renderBeat;
        _ui = ui;
        _timer = new System.Threading.Timer(_ => Check(), null, 5000, 5000);
    }

    private void Check()
    {
        long now = Environment.TickCount64;
        // Oberfläche anstoßen: kommt die Antwort nicht an, hängt sie
        _ui.Post(_ => Interlocked.Exchange(ref _uiBeat, Environment.TickCount64), null);
        long render = now - _renderBeat();
        long ui = now - Interlocked.Read(ref _uiBeat);
        if (render > 20000) Restart($"render thread stalled for {render / 1000} s");
        else if (ui > 30000) Restart($"UI thread stalled for {ui / 1000} s");
    }

    /// <summary>Neu starten: neue Instanz starten, diese beenden.</summary>
    public static void Restart(string reason)
    {
        if (Interlocked.Exchange(ref _restarting, 1) == 1) return;
        Log.Info($"Watchdog restart: {reason}");
        try
        {
            if (Environment.TickCount64 - StartedAt < 60000)
            {
                // Gerade erst gestartet: kein Neustart, sonst droht eine Endlosschleife
                Log.Info("Watchdog: started less than a minute ago, not restarting");
                return;
            }
            var exe = Environment.ProcessPath;
            if (exe != null) Process.Start(new ProcessStartInfo(exe, "--restarted") { UseShellExecute = false });
        }
        catch (Exception ex)
        {
            Log.Error("Watchdog", ex);
        }
        finally
        {
            Environment.Exit(3);
        }
    }

    public void Dispose() => _timer.Dispose();
}
