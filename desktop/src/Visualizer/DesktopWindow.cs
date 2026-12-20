using System.Runtime.InteropServices;

namespace BottomVisualizer.Desktop.Visualizer;

/// <summary>
/// Leeres Fenster pro Bildschirm, hinter den Desktop-Symbolen eingehängt.
/// Gezeichnet wird von außen (Zeichen-Thread, Direct2D).
/// </summary>
public sealed class DesktopWindow : Form
{
    public Screen Screen { get; }

    // Werden im UI-Thread gesetzt und im Zeichen-Thread gelesen
    public volatile bool IsPaused;
    public IntPtr Hwnd { get; private set; }
    public int PixelWidth { get; private set; }
    public int PixelHeight { get; private set; }
    public float Dpi { get; private set; } = 96;
    public volatile bool Attached;

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    public DesktopWindow(Screen screen)
    {
        Screen = screen;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        BackColor = Color.Black;
        Bounds = screen.Bounds;
        Text = $"{Program.AppName} – {screen.DeviceName}";
        // Kein Neuzeichnen durch Windows Forms: Direct2D zeichnet selbst
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.Opaque, true);
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= (int)(Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE);
            return cp;
        }
    }

    protected override bool ShowWithoutActivation => true;

    protected override void OnPaintBackground(PaintEventArgs e) { }

    /// <summary>Wird aufgerufen, wenn Windows einen Bereich neu gezeichnet haben möchte.</summary>
    public Action? RepaintRequested;

    protected override void OnPaint(PaintEventArgs e) => RepaintRequested?.Invoke();

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        AttachToDesktop();
    }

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

        var b = Screen.Bounds;
        var r = new Native.RECT { Left = b.Left, Top = b.Top, Right = b.Right, Bottom = b.Bottom };
        Native.MapWindowPoints(IntPtr.Zero, layer, ref r, 2);
        Native.SetWindowPos(Handle, IntPtr.Zero, r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top,
            Native.SWP_NOZORDER | Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW);
        UpdateMetrics();
        Attached = true;
    }

    private void UpdateMetrics()
    {
        Hwnd = Handle;
        PixelWidth = ClientSize.Width;
        PixelHeight = ClientSize.Height;
        try { Dpi = GetDpiForWindow(Handle); } catch { Dpi = 96; }
        if (Dpi <= 0) Dpi = 96;
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (IsHandleCreated) UpdateMetrics();
    }
}
