using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using NAudio.Wave;

namespace BottomVisualizer.Desktop;

/// <summary>
/// Greift den Systemton ab (WASAPI-Loopback, wie Lively) und liefert etwa 30-mal
/// pro Sekunde 128 Frequenzwerte im selben Format wie Livelys livelyAudioListener:
/// Index 0 = tiefste Frequenz, rohe (nicht normierte) Magnituden.
///
/// Unterschied zu Lively: echtes 4096-Punkte-FFT mit Hann-Fenster statt sehr
/// kurzer Stücke. Dadurch deutlich feinere Bass-Auflösung (≈ 12 Hz pro Bin).
/// Band 0 sammelt alles unter 30 Hz (Sub-Bass, z. B. ein Wachhalte-Ton), die
/// Bänder 1–127 sind logarithmisch von 30 Hz bis 16 kHz verteilt.
/// </summary>
public sealed class AudioEngine : IDisposable, IMMNotificationClient
{
    public const int Bands = 128;
    private const int FftSize = 4096;
    private const int UpdateMs = 33;

    public event Action<double[]>? Spectrum;

    private readonly object _gate = new();
    private readonly float[] _ring = new float[FftSize];
    private int _ringPos;
    private long _lastData;
    private WasapiLoopbackCapture? _capture;
    private readonly MMDeviceEnumerator _enumerator = new();
    private System.Threading.Timer? _timer;
    private System.Threading.Timer? _restartTimer;
    private string _deviceId = "";
    private int _sampleRate = 48000;
    private int[]? _bandStart;
    private int[]? _bandEnd;
    private readonly double[] _window = new double[FftSize];
    private readonly double[] _re = new double[FftSize];
    private readonly double[] _im = new double[FftSize];
    private bool _disposed;

    public AudioEngine()
    {
        for (int i = 0; i < FftSize; i++)
            _window[i] = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (FftSize - 1));
        try { _enumerator.RegisterEndpointNotificationCallback(this); }
        catch (Exception ex) { Log.Error("Audio.Register", ex); }
    }

    /// <summary>Liste der Ausgabegeräte (ID, Name) für das Tray-Menü.</summary>
    public List<(string Id, string Name)> ListDevices()
    {
        var list = new List<(string, string)>();
        try
        {
            foreach (var d in _enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
                list.Add((d.ID, d.FriendlyName));
        }
        catch (Exception ex) { Log.Error("Audio.List", ex); }
        return list;
    }

    public void Start(string deviceId)
    {
        _deviceId = deviceId ?? "";
        Restart();
        _timer ??= new System.Threading.Timer(_ => Tick(), null, UpdateMs, UpdateMs);
    }

    private void Restart()
    {
        lock (_gate)
        {
            if (_disposed) return;
            StopCapture();
            try
            {
                MMDevice? device = null;
                if (_deviceId != "")
                {
                    try { device = _enumerator.GetDevice(_deviceId); }
                    catch { device = null; } // Gerät nicht mehr da → Standardgerät
                }
                device ??= _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);

                _capture = new WasapiLoopbackCapture(device);
                _sampleRate = _capture.WaveFormat.SampleRate;
                BuildBands();
                _capture.DataAvailable += OnData;
                _capture.RecordingStopped += (_, e) =>
                {
                    if (e.Exception != null)
                    {
                        Log.Error("Audio.Stopped", e.Exception);
                        ScheduleRestart(); // z. B. Gerät abgezogen
                    }
                };
                _capture.StartRecording();
                Log.Info($"Audio: {device.FriendlyName}, {_capture.WaveFormat}");
            }
            catch (Exception ex)
            {
                Log.Error("Audio.Start", ex);
                ScheduleRestart();
            }
        }
    }

    private void StopCapture()
    {
        if (_capture == null) return;
        try
        {
            _capture.DataAvailable -= OnData;
            _capture.StopRecording();
            _capture.Dispose();
        }
        catch { }
        _capture = null;
    }

    private void ScheduleRestart()
    {
        if (_disposed) return;
        _restartTimer?.Dispose();
        _restartTimer = new System.Threading.Timer(_ => Restart(), null, 2000, Timeout.Infinite);
    }

    private void OnData(object? sender, WaveInEventArgs e)
    {
        var cap = _capture;
        if (cap == null || e.BytesRecorded == 0) return;
        var fmt = cap.WaveFormat;
        int channels = Math.Max(1, fmt.Channels);
        int bytesPerSample = fmt.BitsPerSample / 8;
        int frame = bytesPerSample * channels;
        int frames = e.BytesRecorded / frame;
        bool isFloat = fmt.Encoding == WaveFormatEncoding.IeeeFloat ||
                       (fmt is WaveFormatExtensible ext && ext.SubFormat == NAudio.Dmo.AudioMediaSubtypes.MEDIASUBTYPE_IEEE_FLOAT);

        lock (_ring)
        {
            for (int f = 0; f < frames; f++)
            {
                double sum = 0;
                int baseIdx = f * frame;
                for (int c = 0; c < channels; c++)
                {
                    int o = baseIdx + c * bytesPerSample;
                    sum += isFloat && bytesPerSample == 4
                        ? BitConverter.ToSingle(e.Buffer, o)
                        : bytesPerSample == 2 ? BitConverter.ToInt16(e.Buffer, o) / 32768.0
                        : bytesPerSample == 4 ? BitConverter.ToInt32(e.Buffer, o) / 2147483648.0
                        : 0;
                }
                _ring[_ringPos] = (float)(sum / channels);
                _ringPos = (_ringPos + 1) % FftSize;
            }
            _lastData = Environment.TickCount64;
        }
    }

    /// <summary>Bandgrenzen: Band 0 = unter 30 Hz, danach logarithmisch bis 16 kHz, jedes Band ≥ 1 Bin.</summary>
    private void BuildBands()
    {
        double binHz = (double)_sampleRate / FftSize;
        int maxBin = Math.Min(FftSize / 2 - 1, (int)(16000 / binHz));
        var start = new int[Bands];
        var end = new int[Bands];
        start[0] = 0;
        end[0] = Math.Max(1, (int)Math.Ceiling(30 / binHz)); // exklusiv
        int prev = end[0];
        for (int b = 1; b < Bands; b++)
        {
            double hz = 30 * Math.Pow(16000.0 / 30, (double)b / (Bands - 1));
            int e = Math.Max(prev + 1, (int)Math.Round(hz / binHz));
            e = Math.Min(e, maxBin + 1);
            start[b] = Math.Min(prev, maxBin);
            end[b] = Math.Max(e, start[b] + 1);
            prev = end[b];
        }
        _bandStart = start;
        _bandEnd = end;
    }

    private void Tick()
    {
        try
        {
            var bands = new double[Bands];
            bool silent;
            lock (_ring)
            {
                // Bei Stille liefert Windows keine Daten: nach 150 ms als Stille werten
                silent = Environment.TickCount64 - _lastData > 150;
                if (!silent)
                {
                    for (int i = 0; i < FftSize; i++)
                    {
                        _re[i] = _ring[(_ringPos + i) % FftSize] * _window[i];
                        _im[i] = 0;
                    }
                }
            }
            if (!silent && _bandStart != null && _bandEnd != null)
            {
                Fft(_re, _im);
                const double norm = 2.0 / (FftSize * 0.5); // Amplitude, Hann-Fenster ausgeglichen
                for (int b = 0; b < Bands; b++)
                {
                    double max = 0;
                    for (int k = _bandStart[b]; k < _bandEnd[b]; k++)
                    {
                        double m = Math.Sqrt(_re[k] * _re[k] + _im[k] * _im[k]);
                        if (m > max) max = m;
                    }
                    bands[b] = max * norm * 100; // Skalierung ähnlich wie Lively (Größenordnung 0–100)
                }
            }
            Spectrum?.Invoke(bands);
        }
        catch (Exception ex)
        {
            Log.Error("Audio.Tick", ex);
        }
    }

    /// <summary>Iterative Radix-2-FFT in place.</summary>
    private static void Fft(double[] re, double[] im)
    {
        int n = re.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j)
            {
                (re[i], re[j]) = (re[j], re[i]);
                (im[i], im[j]) = (im[j], im[i]);
            }
        }
        for (int len = 2; len <= n; len <<= 1)
        {
            double ang = -2 * Math.PI / len;
            double wr = Math.Cos(ang), wi = Math.Sin(ang);
            for (int i = 0; i < n; i += len)
            {
                double cr = 1, ci = 0;
                for (int k = 0; k < len / 2; k++)
                {
                    int a = i + k, b = i + k + len / 2;
                    double tr = re[b] * cr - im[b] * ci;
                    double ti = re[b] * ci + im[b] * cr;
                    re[b] = re[a] - tr; im[b] = im[a] - ti;
                    re[a] += tr; im[a] += ti;
                    double ncr = cr * wr - ci * wi;
                    ci = cr * wi + ci * wr;
                    cr = ncr;
                }
            }
        }
    }

    // --- Gerätewechsel (z. B. Kopfhörer eingesteckt): automatisch neu verbinden ---
    public void OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId)
    {
        if (flow == DataFlow.Render && role == Role.Multimedia && _deviceId == "") ScheduleRestart();
    }
    public void OnDeviceStateChanged(string deviceId, DeviceState newState)
    {
        if (deviceId == _deviceId) ScheduleRestart();
    }
    public void OnDeviceAdded(string pwstrDeviceId) { }
    public void OnDeviceRemoved(string deviceId) { if (deviceId == _deviceId) ScheduleRestart(); }
    public void OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key) { }

    public void Dispose()
    {
        _disposed = true;
        _timer?.Dispose();
        _restartTimer?.Dispose();
        lock (_gate) StopCapture();
        try { _enumerator.UnregisterEndpointNotificationCallback(this); } catch { }
        _enumerator.Dispose();
    }
}
