using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;

namespace BottomVisualizer.Desktop;

/// <summary>
/// Herzstück: Tray-Symbol mit Menü, verwaltet die Visualizer-Fenster pro
/// Bildschirm, die Audio-Erfassung, die Vollbild-Erkennung und die Einstellungen.
/// </summary>
public sealed class TrayApp : ApplicationContext
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunName = "BottomVisualizer";

    public WallpaperDefinition Definition { get; }
    public AppSettings Settings { get; private set; }

    private readonly string _appDir = AppContext.BaseDirectory;
    private readonly NotifyIcon _tray;
    private readonly AudioEngine _audio = new();
    private readonly List<WallpaperWindow> _windows = new();
    private readonly System.Windows.Forms.Timer _fullscreenTimer = new() { Interval = 1000 };
    private readonly System.Windows.Forms.Timer _saveTimer = new() { Interval = 800 };
    private readonly SynchronizationContext _ui;
    private readonly ShellWatcher _shellWatcher;
    private readonly string _originalWallpaper;
    private CoreWebView2Environment? _env;
    private SettingsWindow? _settingsWindow;
    private bool _manualPause;
    private bool _saveBackupPending;
    private bool _exiting;

    public TrayApp()
    {
        _ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        Definition = new WallpaperDefinition(Path.Combine(_appDir, "web"));
        Settings = AppSettings.Load(Definition.Defaults);
        _originalWallpaper = Native.GetCurrentWallpaper();

        _tray = new NotifyIcon
        {
            Icon = CreateIcon(),
            Text = Program.AppName,
            Visible = true,
            ContextMenuStrip = new ContextMenuStrip(),
        };
        _tray.ContextMenuStrip.Opening += (_, _) => BuildMenu();
        _tray.DoubleClick += (_, _) => OpenSettings();
        BuildMenu();

        _audio.Spectrum += OnSpectrum;
        _fullscreenTimer.Tick += (_, _) => ApplyPauseState();
        _saveTimer.Tick += (_, _) => { _saveTimer.Stop(); Settings.Save(_saveBackupPending); _saveBackupPending = false; };

        SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        _shellWatcher = new ShellWatcher(() => _ui.Post(_ => RebuildWindows(), null)); // Explorer neu gestartet

        _ = InitAsync();
    }

    private async Task InitAsync()
    {
        try
        {
            var dataDir = Path.Combine(Log.Dir, "WebView2");
            // Hintergrund-Drosselung aus: der Visualizer liegt hinter den Symbolen
            // und würde sonst von Chromium als "verdeckt" verlangsamt.
            var options = new CoreWebView2EnvironmentOptions(
                "--disable-background-timer-throttling --disable-renderer-backgrounding --disable-features=CalculateNativeWinOcclusion");
            _env = await CoreWebView2Environment.CreateAsync(null, dataDir, options);
        }
        catch (WebView2RuntimeNotFoundException)
        {
            MessageBox.Show(L.T(
                    "Die Microsoft Edge WebView2 Runtime fehlt. Sie ist unter Windows 10 und 11 normalerweise vorinstalliert und kann kostenlos bei Microsoft heruntergeladen werden (\"WebView2 Runtime\").",
                    "The Microsoft Edge WebView2 Runtime is missing. It normally ships with Windows 10 and 11 and can be downloaded for free from Microsoft (\"WebView2 Runtime\")."),
                Program.AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
            ExitApp();
            return;
        }
        RebuildWindows();
        _audio.Start(Settings.AudioDeviceId);
        _fullscreenTimer.Start();
        Log.Info($"Started {Application.ProductVersion}, screens: {Screen.AllScreens.Length}");
    }

    // ---------------------------------------------------------------- Fenster

    private IEnumerable<Screen> TargetScreens() => Settings.DisplayMode switch
    {
        DisplayMode.Primary => Screen.AllScreens.Where(s => s.Primary),
        DisplayMode.Selected => Screen.AllScreens.Where(s => Settings.SelectedScreens.Contains(s.DeviceName)),
        _ => Screen.AllScreens,
    };

    private void RebuildWindows()
    {
        if (_env == null || _exiting) return;
        foreach (var w in _windows) { w.Close(); w.Dispose(); }
        _windows.Clear();
        foreach (var screen in TargetScreens())
        {
            var w = new WallpaperWindow(screen, _env, _appDir, () => Settings.Values);
            _windows.Add(w);
            w.Show();
        }
        if (_windows.Count == 0) Native.RefreshWallpaper(_originalWallpaper);
        ApplyPauseState();
    }

    private void OnDisplayChanged(object? sender, EventArgs e) =>
        _ui.Post(_ => RebuildWindows(), null);

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume) _ui.Post(_ => RebuildWindows(), null);
    }

    private void OnSpectrum(double[] bands)
    {
        // JSON einmal bauen, an alle Fenster verteilen
        var sb = new System.Text.StringBuilder(bands.Length * 8 + 8);
        sb.Append("{\"a\":[");
        for (int i = 0; i < bands.Length; i++)
        {
            if (i > 0) sb.Append(',');
            sb.Append(bands[i].ToString("0.####", System.Globalization.CultureInfo.InvariantCulture));
        }
        sb.Append("]}");
        var json = sb.ToString();
        _ui.Post(_ => { foreach (var w in _windows) w.SendAudio(json); }, null);
    }

    // ---------------------------------------------------------------- Pause / Vollbild

    private void ApplyPauseState()
    {
        var fullscreenScreen = FindFullscreenScreen();
        foreach (var w in _windows)
        {
            bool pause = _manualPause || Settings.Fullscreen switch
            {
                FullscreenPolicy.PauseAll => fullscreenScreen != null,
                FullscreenPolicy.PauseAffected => fullscreenScreen != null && fullscreenScreen == w.Screen.DeviceName,
                _ => false,
            };
            w.SetPaused(pause);
        }
    }

    /// <summary>Gerätename des Bildschirms, auf dem gerade ein Vollbild-Programm (Spiel, Video) läuft, sonst null.</summary>
    private static string? FindFullscreenScreen()
    {
        var fg = Native.GetForegroundWindow();
        if (fg == IntPtr.Zero || !Native.IsWindowVisible(fg)) return null;
        Native.GetWindowThreadProcessId(fg, out uint pid);
        if (pid == Environment.ProcessId) return null;
        var cls = Native.ClassName(fg);
        if (cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") return null;
        if (!Native.GetWindowRect(fg, out var r)) return null;
        var mon = Native.MonitorFromWindow(fg, Native.MONITOR_DEFAULTTONEAREST);
        var info = new Native.MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<Native.MONITORINFO>() };
        if (!Native.GetMonitorInfo(mon, ref info)) return null;
        var m = info.rcMonitor;
        bool covers = r.Left <= m.Left && r.Top <= m.Top && r.Right >= m.Right && r.Bottom >= m.Bottom;
        return covers ? Screen.FromHandle(fg).DeviceName : null;
    }

    // ---------------------------------------------------------------- Einstellungen

    public void SetValue(string key, JsonNode? value)
    {
        if (!Definition.IsSetting(key)) return;
        Settings.Values[key] = value;
        foreach (var w in _windows) w.SendSetting(key, value);
        ScheduleSave(backup: false);
    }

    public void PressButton(string key)
    {
        if (!Definition.IsButton(key)) return;
        foreach (var w in _windows) w.SendSetting(key, JsonValue.Create(true));
    }

    public void ResetToDefaults()
    {
        Settings.Save(backup: true); // vorher sichern
        Settings.Values.Clear();
        Settings.FillDefaults(Definition.Defaults);
        PushAllSettings();
        ScheduleSave(backup: false);
    }

    /// <summary>Alle Werte neu senden. Ein im Visualizer geladenes Preset oder ein Speicherplatz wird dabei verworfen.</summary>
    private void PushAllSettings()
    {
        foreach (var w in _windows)
        {
            w.SendSetting("useLivelyValues", JsonValue.Create(true));
            w.SendAllSettings();
        }
    }

    private void ScheduleSave(bool backup)
    {
        _saveBackupPending |= backup;
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    public void OpenSettings()
    {
        if (_env == null) return;
        if (_settingsWindow is { IsDisposed: false })
        {
            _settingsWindow.Activate();
            return;
        }
        _settingsWindow = new SettingsWindow(this, _env, _appDir);
        _settingsWindow.FormClosed += (_, _) => { Settings.Save(backup: true); _settingsWindow = null; };
        _settingsWindow.Show();
    }

    private void ExportSettings()
    {
        using var dlg = new SaveFileDialog
        {
            Title = L.T("Einstellungen exportieren", "Export settings"),
            Filter = L.T("Einstellungen (*.json)|*.json", "Settings (*.json)|*.json"),
            FileName = $"BottomVisualizer-{DateTime.Now:yyyy-MM-dd}.json",
        };
        if (dlg.ShowDialog() != DialogResult.OK) return;
        try
        {
            Settings.ExportTo(dlg.FileName);
            Balloon(L.T("Einstellungen exportiert.", "Settings exported."));
        }
        catch (Exception ex) { ShowError(ex); }
    }

    private void ImportSettings()
    {
        using var dlg = new OpenFileDialog
        {
            Title = L.T("Einstellungen importieren", "Import settings"),
            Filter = L.T("Einstellungen (*.json)|*.json", "Settings (*.json)|*.json"),
        };
        if (dlg.ShowDialog() != DialogResult.OK) return;
        try
        {
            var imported = AppSettings.ImportFrom(dlg.FileName, Definition.Defaults);
            Settings.Save(backup: true); // alten Stand sichern
            Settings = imported;
            Settings.Save(backup: false);
            RebuildWindows();
            _audio.Start(Settings.AudioDeviceId);
            Balloon(L.T("Einstellungen importiert.", "Settings imported."));
        }
        catch (Exception ex) { ShowError(ex); }
    }

    // ---------------------------------------------------------------- Autostart

    private static bool AutostartEnabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(RunName) is string;
        }
        set
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value) key.SetValue(RunName, $"\"{Environment.ProcessPath}\"");
            else key.DeleteValue(RunName, false);
        }
    }

    // ---------------------------------------------------------------- Menü

    private void BuildMenu()
    {
        var m = _tray.ContextMenuStrip!;
        m.Items.Clear();

        var title = new ToolStripMenuItem($"{Program.AppName} {Application.ProductVersion}") { Enabled = false };
        m.Items.Add(title);
        m.Items.Add(new ToolStripSeparator());

        var settings = new ToolStripMenuItem(L.T("Einstellungen …", "Settings …"), null, (_, _) => OpenSettings());
        settings.Font = new Font(settings.Font, FontStyle.Bold);
        m.Items.Add(settings);

        m.Items.Add(new ToolStripMenuItem(_manualPause ? L.T("Fortsetzen", "Resume") : L.T("Pausieren", "Pause"), null,
            (_, _) => { _manualPause = !_manualPause; ApplyPauseState(); }));

        // Anzeige / Bildschirme
        var display = new ToolStripMenuItem(L.T("Bildschirme", "Displays"));
        display.DropDownItems.Add(Radio(L.T("Nur Hauptbildschirm", "Primary display only"),
            Settings.DisplayMode == DisplayMode.Primary, () => SetDisplayMode(DisplayMode.Primary)));
        display.DropDownItems.Add(Radio(L.T("Auf allen Bildschirmen duplizieren", "Duplicate on all displays"),
            Settings.DisplayMode == DisplayMode.All, () => SetDisplayMode(DisplayMode.All)));
        display.DropDownItems.Add(new ToolStripSeparator());
        display.DropDownItems.Add(new ToolStripMenuItem(L.T("Ausgewählte Bildschirme:", "Selected displays:")) { Enabled = false });
        int n = 1;
        foreach (var s in Screen.AllScreens)
        {
            var label = $"{L.T("Bildschirm", "Display")} {n++} – {s.Bounds.Width}×{s.Bounds.Height}" +
                        (s.Primary ? L.T(" (Haupt)", " (primary)") : "");
            bool on = Settings.DisplayMode == DisplayMode.Selected && Settings.SelectedScreens.Contains(s.DeviceName);
            var dev = s.DeviceName;
            display.DropDownItems.Add(new ToolStripMenuItem(label, null, (_, _) => ToggleScreen(dev)) { Checked = on });
        }
        m.Items.Add(display);

        // Vollbild
        var fs = new ToolStripMenuItem(L.T("Bei Spielen / Vollbild", "While gaming / fullscreen"));
        fs.DropDownItems.Add(Radio(L.T("Weiterlaufen", "Keep running"),
            Settings.Fullscreen == FullscreenPolicy.KeepRunning, () => SetFullscreen(FullscreenPolicy.KeepRunning)));
        fs.DropDownItems.Add(Radio(L.T("Nur diesen Bildschirm pausieren", "Pause that display only"),
            Settings.Fullscreen == FullscreenPolicy.PauseAffected, () => SetFullscreen(FullscreenPolicy.PauseAffected)));
        fs.DropDownItems.Add(Radio(L.T("Alle Bildschirme pausieren", "Pause all displays"),
            Settings.Fullscreen == FullscreenPolicy.PauseAll, () => SetFullscreen(FullscreenPolicy.PauseAll)));
        m.Items.Add(fs);

        // Audiogerät
        var audio = new ToolStripMenuItem(L.T("Audiogerät", "Audio device"));
        audio.DropDownItems.Add(Radio(L.T("Windows-Standardgerät", "Windows default device"),
            Settings.AudioDeviceId == "", () => SetAudioDevice("")));
        foreach (var (id, name) in _audio.ListDevices())
            audio.DropDownItems.Add(Radio(name, Settings.AudioDeviceId == id, () => SetAudioDevice(id)));
        m.Items.Add(audio);

        // Sicherung
        var backup = new ToolStripMenuItem(L.T("Sicherung", "Backup"));
        backup.DropDownItems.Add(new ToolStripMenuItem(L.T("Einstellungen exportieren …", "Export settings …"), null, (_, _) => ExportSettings()));
        backup.DropDownItems.Add(new ToolStripMenuItem(L.T("Einstellungen importieren …", "Import settings …"), null, (_, _) => ImportSettings()));
        backup.DropDownItems.Add(new ToolStripSeparator());
        backup.DropDownItems.Add(new ToolStripMenuItem(L.T("Ordner mit automatischen Sicherungen öffnen", "Open automatic backups folder"), null,
            (_, _) => OpenFolder(AppSettings.BackupDir)));
        m.Items.Add(backup);

        m.Items.Add(new ToolStripMenuItem(L.T("Mit Windows starten", "Start with Windows"), null,
            (_, _) => { try { AutostartEnabled = !AutostartEnabled; } catch (Exception ex) { ShowError(ex); } })
        { Checked = AutostartEnabled });

        m.Items.Add(new ToolStripSeparator());
        m.Items.Add(new ToolStripMenuItem(L.T("Beenden", "Exit"), null, (_, _) => ExitApp()));
    }

    private static ToolStripMenuItem Radio(string text, bool on, Action click) =>
        new(text, null, (_, _) => click()) { Checked = on };

    private void SetDisplayMode(DisplayMode mode)
    {
        Settings.DisplayMode = mode;
        ScheduleSave(backup: false);
        RebuildWindows();
    }

    private void ToggleScreen(string device)
    {
        if (Settings.DisplayMode != DisplayMode.Selected)
        {
            Settings.DisplayMode = DisplayMode.Selected;
            Settings.SelectedScreens.Clear();
        }
        if (!Settings.SelectedScreens.Remove(device)) Settings.SelectedScreens.Add(device);
        ScheduleSave(backup: false);
        RebuildWindows();
    }

    private void SetFullscreen(FullscreenPolicy policy)
    {
        Settings.Fullscreen = policy;
        ScheduleSave(backup: false);
        ApplyPauseState();
    }

    private void SetAudioDevice(string id)
    {
        Settings.AudioDeviceId = id;
        ScheduleSave(backup: false);
        _audio.Start(id);
    }

    private static void OpenFolder(string dir)
    {
        Directory.CreateDirectory(dir);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = true });
    }

    private void Balloon(string text) => _tray.ShowBalloonTip(2500, Program.AppName, text, ToolTipIcon.Info);

    private static void ShowError(Exception ex)
    {
        Log.Error("UI", ex);
        MessageBox.Show(ex.Message, Program.AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    private void ExitApp()
    {
        if (_exiting) return;
        _exiting = true;
        _fullscreenTimer.Stop();
        _saveTimer.Stop();
        Settings.Save(backup: false);
        SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        _audio.Dispose();
        _settingsWindow?.Close();
        foreach (var w in _windows) { w.Close(); w.Dispose(); }
        _windows.Clear();
        _shellWatcher.Dispose();
        Native.RefreshWallpaper(_originalWallpaper); // normales Hintergrundbild zurück
        _tray.Visible = false;
        _tray.Dispose();
        ExitThread();
    }

    // ---------------------------------------------------------------- Symbol

    /// <summary>Symbol zur Laufzeit zeichnen: fünf Regenbogen-Balken.</summary>
    public static Icon CreateIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            Color[] colors = { Color.FromArgb(255, 212, 0), Color.FromArgb(120, 230, 40), Color.FromArgb(0, 210, 200),
                               Color.FromArgb(70, 110, 255), Color.FromArgb(230, 50, 200) };
            int[] heights = { 22, 28, 16, 24, 12 };
            for (int i = 0; i < 5; i++)
            {
                using var b = new SolidBrush(colors[i]);
                g.FillRectangle(b, 2 + i * 6, 30 - heights[i], 5, heights[i]);
            }
        }
        return Icon.FromHandle(bmp.GetHicon());
    }
}

/// <summary>Bemerkt, wenn der Explorer neu startet (Taskleiste neu erstellt), und meldet es.</summary>
internal sealed class ShellWatcher : NativeWindow, IDisposable
{
    private readonly uint _taskbarCreated = Native.RegisterWindowMessage("TaskbarCreated");
    private readonly Action _onRestart;

    public ShellWatcher(Action onRestart)
    {
        _onRestart = onRestart;
        CreateHandle(new CreateParams());
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == _taskbarCreated) _onRestart();
        base.WndProc(ref m);
    }

    public void Dispose() => DestroyHandle();
}
