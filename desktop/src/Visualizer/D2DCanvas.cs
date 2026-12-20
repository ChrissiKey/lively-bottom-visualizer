using System.Numerics;
using Vortice.Direct2D1;
using Vortice.DirectComposition;
using Vortice.DXGI;
using Vortice.DirectWrite;
using Vortice.Mathematics;

namespace BottomVisualizer.Desktop.Visualizer;

/// <summary>
/// Direct2D-Zeichenfläche für ein Fenster. Zeichnet direkt über die Grafikkarte,
/// ohne Browser. Läuft ausschließlich im Zeichen-Thread.
/// </summary>
public sealed class D2DCanvas : ICanvas, IDisposable
{
    private readonly GpuContext _gpu;
    private readonly IDWriteFactory _dwrite;
    private ID2D1DeviceContext? _rt;
    private IDXGISwapChain1? _swap;
    private ID2D1Bitmap1? _backBuffer;
    private IDCompositionTarget? _target;
    private IDCompositionVisual? _visual;
    private ID2D1SolidColorBrush? _brush;
    private readonly Dictionary<(Rgb, Rgb, float, float), ID2D1LinearGradientBrush> _gradients = new();
    private readonly Dictionary<float, IDWriteTextFormat> _fonts = new();
    private IntPtr _hwnd;
    private int _w, _h;
    private float _dpi = 96;
    private Matrix3x2 _transform = Matrix3x2.Identity;

    public D2DCanvas(GpuContext gpu)
    {
        _gpu = gpu;
        _dwrite = gpu.DWrite;
    }

    /// <summary>Für ein Fenster vorbereiten bzw. an neue Größe anpassen. Gibt false zurück, wenn nicht möglich.</summary>
    public bool Prepare(IntPtr hwnd, int pixelW, int pixelH, float dpi)
    {
        if (pixelW <= 0 || pixelH <= 0) return false;
        if (_swap != null && hwnd != _hwnd) ReleaseTarget();
        if (_swap == null)
        {
            var desc = new SwapChainDescription1
            {
                Width = (uint)pixelW,
                Height = (uint)pixelH,
                Format = Format.B8G8R8A8_UNorm,
                Stereo = false,
                SampleDescription = new SampleDescription(1, 0),
                BufferUsage = Usage.RenderTargetOutput,
                BufferCount = 2,
                Scaling = Scaling.Stretch,
                SwapEffect = SwapEffect.FlipSequential,
                AlphaMode = Vortice.DXGI.AlphaMode.Ignore,
            };
            _swap = _gpu.DxgiFactory.CreateSwapChainForComposition(_gpu.D3D, desc, null);
            _gpu.DComp.CreateTargetForHwnd(hwnd, true, out _target).CheckError();
            _gpu.DComp.CreateVisual(out _visual).CheckError();
            _visual.SetContent(_swap);
            _target.SetRoot(_visual);
            _gpu.DComp.Commit();
            _hwnd = hwnd;
            _w = pixelW;
            _h = pixelH;
            Log.Info($"DirectComposition target {pixelW}x{pixelH} @ {dpi} dpi");
        }
        else if (pixelW != _w || pixelH != _h)
        {
            ReleaseBackBuffer();
            _swap.ResizeBuffers(2, (uint)pixelW, (uint)pixelH, Format.B8G8R8A8_UNorm, SwapChainFlags.None);
            _w = pixelW;
            _h = pixelH;
        }
        _dpi = dpi;
        _rt = _gpu.Dc;
        if (_backBuffer == null)
        {
            using var surface = _swap.GetBuffer<IDXGISurface>(0);
            var props = new BitmapProperties1(
                new Vortice.DCommon.PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Ignore),
                dpi, dpi, BitmapOptions.Target | BitmapOptions.CannotDraw);
            _backBuffer = _rt.CreateBitmapFromDxgiSurface(surface, props);
        }
        _brush ??= _rt.CreateSolidColorBrush(new Color4(1, 1, 1, 1));
        return true;
    }

    public void Begin()
    {
        _rt!.Target = _backBuffer;
        _rt.Dpi = new Vortice.Mathematics.Size(_dpi, _dpi);
        _rt.AntialiasMode = AntialiasMode.PerPrimitive;
        _rt.TextAntialiasMode = Vortice.Direct2D1.TextAntialiasMode.Grayscale;
        _rt.BeginDraw();
        _transform = Matrix3x2.Identity;
        _rt.Transform = _transform;
    }

    /// <summary>Frame abschließen. Bei verlorenem Grafikgerät wird alles neu angelegt.</summary>
    public void End()
    {
        var result = _rt!.EndDraw();
        _rt.Target = null;
        if (result.Failure)
        {
            Log.Info($"Direct2D EndDraw: 0x{result.Code:X8}, recreating");
            ReleaseTarget();
            return;
        }
        // Takt kommt von DwmFlush, daher ohne Warten anzeigen
        var present = _swap!.Present(0, PresentFlags.None);
        if (present.Failure)
        {
            Log.Info($"Present: 0x{present.Code:X8}, recreating");
            ReleaseTarget();
        }
    }

    public void Clear(Rgb color) => _rt!.Clear(new Color4(color.R, color.G, color.B, 1));

    public void FillRect(float x, float y, float w, float h, float radius, Rgb color, float alpha)
    {
        if (w <= 0 || h <= 0 || alpha <= 0) return;
        _brush!.Color = new Color4(color.R, color.G, color.B, 1);
        _brush.Opacity = alpha;
        var rect = new System.Drawing.RectangleF(x, y, w, h);
        if (radius > 0.5f)
        {
            float r = Math.Min(radius, Math.Min(w, h) / 2);
            _rt!.FillRoundedRectangle(new RoundedRectangle(rect, r, r), _brush);
        }
        else
        {
            _rt!.FillRectangle(new Vortice.RawRectF(x, y, x + w, y + h), _brush);
        }
    }

    public void FillGradientRect(float x, float y, float w, float h, Rgb bottom, Rgb top, float alphaBottom, float alphaTop)
    {
        if (w <= 0 || h <= 0) return;
        if (bottom == top && alphaBottom == alphaTop)
        {
            FillRect(x, y, w, h, 0, bottom, alphaBottom);
            return;
        }
        var key = (bottom, top, alphaBottom, alphaTop);
        if (!_gradients.TryGetValue(key, out var brush))
        {
            if (_gradients.Count > 512) ClearGradients(); // Speicher begrenzen
            var stops = new[]
            {
                new GradientStop(0, new Color4(bottom.R, bottom.G, bottom.B, alphaBottom)),
                new GradientStop(1, new Color4(top.R, top.G, top.B, alphaTop)),
            };
            using var collection = _rt!.CreateGradientStopCollection(stops);
            brush = _rt.CreateLinearGradientBrush(
                new LinearGradientBrushProperties(Vector2.Zero, Vector2.UnitY), collection);
            _gradients[key] = brush;
        }
        brush.StartPoint = new Vector2(x, y + h);
        brush.EndPoint = new Vector2(x, y);
        _rt!.FillRectangle(new Vortice.RawRectF(x, y, x + w, y + h), brush);
    }

    private IDWriteTextFormat Font(float size)
    {
        size = MathF.Round(size, 1);
        if (!_fonts.TryGetValue(size, out var f))
        {
            f = _dwrite.CreateTextFormat("Segoe UI", null, FontWeight.SemiBold, Vortice.DirectWrite.FontStyle.Normal,
                FontStretch.Normal, size, "de-de");
            f.WordWrapping = WordWrapping.NoWrap;
            _fonts[size] = f;
        }
        return f;
    }

    public float MeasureText(string text, float size)
    {
        using var layout = _dwrite.CreateTextLayout(text, Font(size), 10000, 1000);
        return layout.Metrics.WidthIncludingTrailingWhitespace;
    }

    public void DrawText(string text, float x, float y, float size, Rgb color, float alpha)
    {
        _brush!.Color = new Color4(color.R, color.G, color.B, 1);
        _brush.Opacity = alpha;
        _rt!.DrawText(text, Font(size), new Rect(x, y, 10000, size * 2), _brush);
    }

    public void SetMirror(float y)
    {
        _transform = Matrix3x2.CreateScale(1, -1, new Vector2(0, y));
        _rt!.Transform = _transform;
    }

    public void ResetMirror()
    {
        _transform = Matrix3x2.Identity;
        _rt!.Transform = _transform;
    }

    private void ClearGradients()
    {
        foreach (var b in _gradients.Values) b.Dispose();
        _gradients.Clear();
    }

    private void ReleaseBackBuffer()
    {
        _backBuffer?.Dispose();
        _backBuffer = null;
    }

    private void ReleaseTarget()
    {
        ClearGradients();
        _brush?.Dispose();
        _brush = null;
        ReleaseBackBuffer();
        _visual?.Dispose();
        _visual = null;
        _target?.Dispose();
        _target = null;
        _swap?.Dispose();
        _swap = null;
        _rt = null; // gehört dem GpuContext
    }

    public void Dispose()
    {
        ReleaseTarget();
        foreach (var f in _fonts.Values) f.Dispose();
        _fonts.Clear();
    }
}
