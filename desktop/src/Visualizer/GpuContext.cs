using Vortice.Direct2D1;
using Vortice.Direct3D;
using D3DFeatureLevel = Vortice.Direct3D.FeatureLevel;
using Vortice.Direct3D11;
using Vortice.DirectComposition;
using Vortice.DirectWrite;
using Vortice.DXGI;

namespace BottomVisualizer.Desktop.Visualizer;

/// <summary>
/// Gemeinsame Grafik-Objekte für alle Bildschirme: Direct3D-Gerät, Direct2D,
/// DirectWrite und DirectComposition. DirectComposition ist derselbe Weg, den
/// auch WebView2 nutzt; nur so ist das Bild hinter den Desktop-Symbolen auf
/// allen Windows-Versionen sichtbar (ein normales Fenster-Zeichnen wird dort
/// von neueren Windows-11-Versionen nicht angezeigt).
/// </summary>
public sealed class GpuContext : IDisposable
{
    public ID3D11Device D3D { get; }
    public IDXGIDevice Dxgi { get; }
    public IDXGIFactory2 DxgiFactory { get; }
    public ID2D1Factory1 D2DFactory { get; }
    public ID2D1Device D2DDevice { get; }
    public ID2D1DeviceContext Dc { get; }
    public IDCompositionDevice DComp { get; }
    public IDWriteFactory DWrite { get; }
    public Vortice.WIC.IWICImagingFactory Wic { get; } = new();

    public GpuContext()
    {
        var levels = new[] { D3DFeatureLevel.Level_11_1, D3DFeatureLevel.Level_11_0, D3DFeatureLevel.Level_10_1, D3DFeatureLevel.Level_10_0 };
        var flags = DeviceCreationFlags.BgraSupport;
        // Erst Grafikkarte, sonst Software (WARP)
        var hr = D3D11.D3D11CreateDevice(IntPtr.Zero, DriverType.Hardware, flags, levels, out ID3D11Device? device);
        if (hr.Failure)
        {
            D3D11.D3D11CreateDevice(IntPtr.Zero, DriverType.Warp, flags, levels, out device).CheckError();
            Log.Info("Direct3D: using WARP (software)");
        }
        D3D = device ?? throw new InvalidOperationException("No Direct3D device");
        Dxgi = D3D.QueryInterface<IDXGIDevice>();
        using (var adapter = Dxgi.GetAdapter())
            DxgiFactory = adapter.GetParent<IDXGIFactory2>();
        D2DFactory = D2D1.D2D1CreateFactory<ID2D1Factory1>(Vortice.Direct2D1.FactoryType.SingleThreaded);
        D2DDevice = D2DFactory.CreateDevice(Dxgi);
        Dc = D2DDevice.CreateDeviceContext(DeviceContextOptions.None);
        DComp = DCompositionCreate(Dxgi);
        DWrite = Vortice.DirectWrite.DWrite.DWriteCreateFactory<IDWriteFactory>(Vortice.DirectWrite.FactoryType.Shared);
        Log.Info($"Direct3D feature level: {D3D.FeatureLevel}");
    }

    private static IDCompositionDevice DCompositionCreate(IDXGIDevice dxgi)
    {
        return Vortice.DirectComposition.DComp.DCompositionCreateDevice<IDCompositionDevice>(dxgi);
    }

    public void Dispose()
    {
        Wic.Dispose();
        DWrite.Dispose();
        DComp.Dispose();
        Dc.Dispose();
        D2DDevice.Dispose();
        D2DFactory.Dispose();
        DxgiFactory.Dispose();
        Dxgi.Dispose();
        D3D.Dispose();
    }
}
