using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace BottomVisualizer.Desktop;

/// <summary>
/// Ein Visualizer-Fenster pro Bildschirm. Liegt hinter den Desktop-Symbolen und
/// zeigt den unveränderten Lively-Visualizer (web\index.html) in seiner eigenen
/// Auflösung an. Die Daten kommen wie bei Lively über livelyAudioListener und
/// livelyPropertyListener, nur liefert sie jetzt dieses Programm.
/// </summary>
public sealed class WallpaperWindow : Form
{
    public const string Host = "bottomvisualizer.local";

    public Screen Screen { get; }
    public bool Ready { get; private set; }
    public bool IsPaused { get; private set; }

    private readonly WebView2 _web;
    private readonly CoreWebView2Environment _env;
    private readonly string _appDir;
    private readonly Func<IReadOnlyDictionary<string, JsonNode?>> _values;

    // Bootstrap: Nachrichten des Programms an die Lively-Funktionen weiterreichen.
    // Läuft vor main.js, ruft die Funktionen aber erst beim Eintreffen auf.
    private const string Bridge = """
        (() => {
          if (!window.chrome || !window.chrome.webview) return;
          window.chrome.webview.addEventListener('message', (e) => {
            const d = e.data;
            try {
              if (d.a && typeof livelyAudioListener === 'function') livelyAudioListener(d.a);
              else if (d.p && typeof livelyPropertyListener === 'function') {
                for (const [k, v] of d.p) livelyPropertyListener(k, v);
              } else if (d.pause !== undefined && typeof livelyWallpaperPlaybackChanged === 'function') {
                livelyWallpaperPlaybackChanged(JSON.stringify({ IsPaused: !!d.pause }));
              }
            } catch (err) { }
          });
        })();
        """;

    public WallpaperWindow(Screen screen, CoreWebView2Environment env, string appDir,
        Func<IReadOnlyDictionary<string, JsonNode?>> values)
    {
        Screen = screen;
        _env = env;
        _appDir = appDir;
        _values = values;

        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        BackColor = Color.Black;
        Bounds = screen.Bounds;
        Text = $"{Program.AppName} – {screen.DeviceName}";

        _web = new WebView2 { Dock = DockStyle.Fill, DefaultBackgroundColor = Color.Black };
        Controls.Add(_web);
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            // Kein Taskleisten-Eintrag, nie aktivierbar (stiehlt keinen Fokus)
            cp.ExStyle |= (int)(Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE);
            return cp;
        }
    }

    protected override bool ShowWithoutActivation => true;

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        AttachToDesktop();
        try
        {
            await _web.EnsureCoreWebView2Async(_env);
            var core = _web.CoreWebView2;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            core.Settings.AreBrowserAcceleratorKeysEnabled = false;
            core.SetVirtualHostNameToFolderMapping(Host, _appDir, CoreWebView2HostResourceAccessKind.Deny);
            // Nur die eigenen Dateien laden, niemals fremde Seiten
            core.NavigationStarting += (_, a) =>
            {
                if (!a.Uri.StartsWith($"https://{Host}/", StringComparison.OrdinalIgnoreCase)) a.Cancel = true;
            };
            core.NewWindowRequested += (_, a) => a.Handled = true;
            core.DownloadStarting += (_, a) => a.Cancel = true;
            await core.AddScriptToExecuteOnDocumentCreatedAsync(Bridge);
            core.NavigationCompleted += (_, a) =>
            {
                if (!a.IsSuccess) { Log.Info($"Navigation failed: {a.WebErrorStatus}"); return; }
                Ready = true;
                SendAllSettings(); // wie Lively: alle Werte als "Schub" beim Start
                if (IsPaused) Post(new JsonObject { ["pause"] = true });
            };
            core.ProcessFailed += (_, a) =>
            {
                Log.Info($"WebView2 process failed: {a.ProcessFailedKind}");
                Ready = false;
                if (a.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessExited ||
                    a.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessUnresponsive)
                    BeginInvoke(() => { try { _web.Reload(); } catch { } });
            };
            core.Navigate($"https://{Host}/web/index.html");
        }
        catch (Exception ex)
        {
            Log.Error("WallpaperWindow.Init", ex);
        }
    }

    /// <summary>Fenster in die Desktop-Ebene hinter den Symbolen einhängen und auf den Bildschirm legen.</summary>
    public void AttachToDesktop()
    {
        var layer = Native.GetDesktopLayer();
        if (layer == IntPtr.Zero)
        {
            Log.Info("No desktop layer found");
            return;
        }
        var style = Native.GetWindowLongPtr(Handle, Native.GWL_STYLE).ToInt64();
        style = (style & ~Native.WS_POPUP) | Native.WS_CHILD;
        Native.SetWindowLongPtr(Handle, Native.GWL_STYLE, new IntPtr(style));
        Native.SetParent(Handle, layer);

        // Bildschirmkoordinaten in Koordinaten der Desktop-Ebene umrechnen
        var b = Screen.Bounds;
        var r = new Native.RECT { Left = b.Left, Top = b.Top, Right = b.Right, Bottom = b.Bottom };
        Native.MapWindowPoints(IntPtr.Zero, layer, ref r, 2);
        Native.SetWindowPos(Handle, IntPtr.Zero, r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top,
            Native.SWP_NOZORDER | Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW);
    }

    public void SendAllSettings()
    {
        var arr = new JsonArray();
        foreach (var (k, v) in _values()) arr.Add(new JsonArray(k, v?.DeepClone()));
        Post(new JsonObject { ["p"] = arr });
    }

    public void SendSetting(string key, JsonNode? value) =>
        Post(new JsonObject { ["p"] = new JsonArray(new JsonArray(key, value?.DeepClone())) });

    public void SendAudio(string audioJson)
    {
        if (!Ready || IsPaused) return;
        try { _web.CoreWebView2?.PostWebMessageAsJson(audioJson); }
        catch { }
    }

    public void SetPaused(bool paused)
    {
        if (paused == IsPaused) return;
        IsPaused = paused;
        Post(new JsonObject { ["pause"] = paused });
    }

    private void Post(JsonObject msg)
    {
        if (!Ready) return;
        try { _web.CoreWebView2?.PostWebMessageAsJson(msg.ToJsonString()); }
        catch (Exception ex) { Log.Error("WallpaperWindow.Post", ex); }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _web.Dispose();
        base.Dispose(disposing);
    }
}
