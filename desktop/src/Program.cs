namespace BottomVisualizer.Desktop;

internal static class Program
{
    public const string AppName = "Bottom Visualizer";

    [STAThread]
    private static void Main()
    {
        // Nur eine Instanz gleichzeitig
        using var mutex = new Mutex(true, @"Local\BottomVisualizer.Desktop", out bool first);
        if (!first && Environment.GetCommandLineArgs().Contains("--restarted"))
        {
            // Neustart durch den Wächter: warten, bis die alte Instanz beendet ist
            try { first = mutex.WaitOne(15000); }
            catch (AbandonedMutexException) { first = true; }
        }
        if (!first)
        {
            MessageBox.Show(L.T("Bottom Visualizer läuft bereits. Das Symbol findest du im Infobereich der Taskleiste.",
                                "Bottom Visualizer is already running. Look for its icon in the notification area."),
                AppName, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.ThreadException += (_, e) => Log.Error("UI", e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            Log.Error("Unhandled", e.ExceptionObject as Exception);
            if (e.IsTerminating) Watchdog.Restart("crash");
        };

        try
        {
            Application.Run(new TrayApp());
        }
        catch (Exception ex)
        {
            Log.Error("Main", ex);
            MessageBox.Show(ex.Message, AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}

/// <summary>Einfache Zweisprachigkeit: Deutsch, wenn Windows auf Deutsch läuft, sonst Englisch.</summary>
internal static class L
{
    public static readonly bool German =
        System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "de";

    public static string T(string de, string en) => German ? de : en;
}

/// <summary>Kleines Logbuch in %LOCALAPPDATA%\BottomVisualizer\log.txt (max. 512 KB).</summary>
internal static class Log
{
    private static readonly object Gate = new();

    public static string Dir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BottomVisualizer");

    public static void Info(string msg) => Write("INFO", msg);

    public static void Error(string where, Exception? ex) => Write("ERROR", $"{where}: {ex}");

    private static void Write(string level, string msg)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Dir);
                var file = Path.Combine(Dir, "log.txt");
                if (File.Exists(file) && new FileInfo(file).Length > 512 * 1024)
                    File.Move(file, Path.Combine(Dir, "log.old.txt"), true);
                File.AppendAllText(file, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {level} {msg}{Environment.NewLine}");
            }
        }
        catch
        {
            // Logging darf das Programm nie stören
        }
    }
}
