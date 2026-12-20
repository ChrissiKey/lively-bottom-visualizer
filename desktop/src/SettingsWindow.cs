using System.Text.Json.Nodes;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace BottomVisualizer.Desktop;

/// <summary>
/// Einstellungsfenster. Baut sich aus derselben LivelyProperties.json auf wie das
/// Lively-Menü (gleiche Gruppen, gleiche Regler, Deutsch oder Englisch).
/// Jede Änderung wirkt sofort auf allen Bildschirmen und wird gespeichert.
/// </summary>
public sealed class SettingsWindow : Form
{
    private const string Host = "bottomvisualizer.local";

    private readonly WebView2 _web;
    private readonly CoreWebView2Environment _env;
    private readonly string _appDir;
    private readonly TrayApp _app;

    public SettingsWindow(TrayApp app, CoreWebView2Environment env, string appDir)
    {
        _app = app;
        _env = env;
        _appDir = appDir;
        Text = L.T("Bottom Visualizer – Einstellungen", "Bottom Visualizer – Settings");
        Icon = TrayApp.CreateIcon();
        StartPosition = FormStartPosition.CenterScreen;
        Size = new Size(620, 860);
        MinimumSize = new Size(480, 500);
        BackColor = Color.FromArgb(24, 26, 32);
        _web = new WebView2 { Dock = DockStyle.Fill, DefaultBackgroundColor = Color.FromArgb(24, 26, 32) };
        Controls.Add(_web);
    }

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        try
        {
            await _web.EnsureCoreWebView2Async(_env);
            var core = _web.CoreWebView2;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            core.SetVirtualHostNameToFolderMapping(Host, _appDir, CoreWebView2HostResourceAccessKind.Deny);
            core.NavigationStarting += (_, a) =>
            {
                if (!a.Uri.StartsWith($"https://{Host}/", StringComparison.OrdinalIgnoreCase)) a.Cancel = true;
            };
            core.NewWindowRequested += (_, a) => a.Handled = true;
            core.WebMessageReceived += OnMessage;
            core.NavigationCompleted += (_, _) => SendInit();
            core.Navigate($"https://{Host}/settings/index.html");
        }
        catch (Exception ex)
        {
            Log.Error("SettingsWindow.Init", ex);
        }
    }

    /// <summary>Werte neu anzeigen (z. B. nach Laden eines Speicherplatzes).</summary>
    public void RefreshValues() => SendInit();

    private void SendInit()
    {
        if (_web.CoreWebView2 == null) return;
        var def = _app.Definition;
        var files = new JsonObject();
        foreach (var (key, node) in def.Properties)
            if (node?["type"]?.GetValue<string>() == "folderDropdown")
                files[key] = new JsonArray(def.ListFolder(key).Select(f => (JsonNode)JsonValue.Create(f)!).ToArray());

        var values = new JsonObject();
        foreach (var (k, v) in _app.Settings.Values) values[k] = v?.DeepClone();

        var msg = new JsonObject
        {
            ["init"] = new JsonObject
            {
                ["lang"] = L.German ? "de" : "en",
                ["values"] = values,
                ["files"] = files,
                ["version"] = Application.ProductVersion,
                ["hidden"] = new JsonArray(TrayApp.HiddenKeys.Select(k => (JsonNode)JsonValue.Create(k)!).ToArray()),
            },
        };
        _web.CoreWebView2?.PostWebMessageAsJson(msg.ToJsonString());
    }

    private void OnMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            var msg = JsonNode.Parse(e.WebMessageAsJson);
            if (msg == null) return;
            if (msg["set"] is JsonArray set && set.Count == 2)
            {
                var key = set[0]?.GetValue<string>() ?? "";
                _app.SetValue(key, set[1]?.DeepClone());
            }
            else if (msg["button"] is JsonValue button)
            {
                _app.PressButton(button.GetValue<string>());
            }
            else if (msg["reset"] != null)
            {
                _app.ResetToDefaults();
                SendInit();
            }
        }
        catch (Exception ex)
        {
            Log.Error("SettingsWindow.Message", ex);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _web.Dispose();
        base.Dispose(disposing);
    }
}
