using System;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using NAudio.Dsp;
using NAudio.Wave;

namespace Isla;

/// <summary>
/// Escucha lo que suena por la salida de audio (WASAPI loopback) para mover las ondas
/// al ritmo real de la música, y controla el volumen del sistema.
/// Debe crearse y reiniciarse desde el hilo de la interfaz.
/// </summary>
public sealed class AudioEngine : IDisposable, IMMNotificationClient
{
    private const int FftBits = 11;               // 2048 muestras
    private const int FftSize = 1 << FftBits;
    private const int Hop = FftSize / 4;

    // Bandas de frecuencia de cada barra (Hz): graves, medios-graves, medios, agudos
    private static readonly (double Lo, double Hi)[] Bands = { (40, 200), (200, 800), (800, 3000), (3000, 12000) };

    private readonly MMDeviceEnumerator _enumerator = new();
    private MMDevice? _device;
    private WasapiLoopbackCapture? _capture;

    private readonly float[] _ring = new float[FftSize];
    private int _ringPos, _sinceLast;
    private readonly Complex[] _fft = new Complex[FftSize];
    private readonly float[] _window = new float[FftSize];
    private readonly double[] _peakDb = { -40, -40, -40, -40 };

    /// <summary>Nivel actual de cada banda (0..1), escrito desde el hilo de captura.</summary>
    public readonly float[] Levels = new float[4];

    private long _lastData;
    public bool IsReceiving => Environment.TickCount64 - _lastData < 250;

    public event Action<float, bool>? VolumeChanged;   // (volumen 0..1, silenciado)
    public event Action? DefaultDeviceChanged;         // hay que llamar a Restart() desde la UI
    public event Action? CaptureFailed;                // la captura se cortó o no arrancó: reintentar

    public AudioEngine()
    {
        for (int i = 0; i < FftSize; i++)
            _window[i] = (float)(0.5 * (1 - Math.Cos(2 * Math.PI * i / (FftSize - 1))));
    }

    public void Start()
    {
        try { _enumerator.RegisterEndpointNotificationCallback(this); } catch { }
        Restart();
    }

    public void Restart()
    {
        Stop();
        try
        {
            _device = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            _device.AudioEndpointVolume.OnVolumeNotification += OnVolumeNotification;
            _capture = new WasapiLoopbackCapture(_device);
            _capture.DataAvailable += OnData;
            _capture.RecordingStopped += OnRecordingStopped;
            _capture.StartRecording();
        }
        catch (Exception error)
        {
            // Sin dispositivo de salida las ondas quedan quietas; si hay uno, se vuelve a intentar
            Log.Error("Audio: iniciar la captura", error);
            if (_device != null) CaptureFailed?.Invoke();
        }
        VolumeChanged?.Invoke(Volume, Muted);
    }

    private void Stop()
    {
        if (_capture != null)
        {
            _capture.DataAvailable -= OnData;
            _capture.RecordingStopped -= OnRecordingStopped; // parada pedida: no es un fallo
            try { _capture.StopRecording(); } catch { }
            _capture.Dispose();
            _capture = null;
        }
        if (_device != null)
        {
            try { _device.AudioEndpointVolume.OnVolumeNotification -= OnVolumeNotification; } catch { }
            _device.Dispose();
            _device = null;
        }
        Array.Clear(Levels);
    }

    private void OnRecordingStopped(object? sender, StoppedEventArgs e)
    {
        if (!ReferenceEquals(sender, _capture)) return; // aviso de una captura ya reemplazada
        if (e.Exception != null) Log.Error("Audio: la captura se cortó", e.Exception);
        CaptureFailed?.Invoke();
    }

    // ───────── Volumen ─────────

    public float Volume
    {
        get { try { return _device?.AudioEndpointVolume.MasterVolumeLevelScalar ?? 0; } catch { return 0; } }
        set { try { if (_device != null) _device.AudioEndpointVolume.MasterVolumeLevelScalar = Math.Clamp(value, 0f, 1f); } catch { } }
    }

    public bool Muted
    {
        get { try { return _device?.AudioEndpointVolume.Mute ?? false; } catch { return false; } }
        set { try { if (_device != null) _device.AudioEndpointVolume.Mute = value; } catch { } }
    }

    private void OnVolumeNotification(AudioVolumeNotificationData d) => VolumeChanged?.Invoke(d.MasterVolume, d.Muted);

    // ───────── Análisis del audio ─────────

    private void OnData(object? sender, WaveInEventArgs e)
    {
        var cap = _capture;
        if (cap == null) return;
        var fmt = cap.WaveFormat;
        int ch = fmt.Channels;
        int bps = fmt.BitsPerSample / 8;
        int frame = bps * ch;
        bool isFloat = fmt.Encoding == WaveFormatEncoding.IeeeFloat || (fmt.Encoding == WaveFormatEncoding.Extensible && fmt.BitsPerSample == 32);
        if (frame == 0) return;

        int frames = e.BytesRecorded / frame;
        var bytes = e.Buffer.AsSpan(0, frames * frame);
        if (isFloat)
        {
            var samples = MemoryMarshal.Cast<byte, float>(bytes);
            for (int f = 0, i = 0; f < frames; f++, i += ch)
            {
                float sum = 0;
                for (int c = 0; c < ch; c++) sum += samples[i + c];
                Push(sum / ch, fmt.SampleRate);
            }
        }
        else if (bps == 2)
        {
            var samples = MemoryMarshal.Cast<byte, short>(bytes);
            for (int f = 0, i = 0; f < frames; f++, i += ch)
            {
                float sum = 0;
                for (int c = 0; c < ch; c++) sum += samples[i + c];
                Push(sum / (ch * 32768f), fmt.SampleRate);
            }
        }
        _lastData = Environment.TickCount64;
    }

    private void Push(float sample, int sampleRate)
    {
        _ring[_ringPos] = sample;
        if (++_ringPos == FftSize) _ringPos = 0;
        if (++_sinceLast >= Hop)
        {
            _sinceLast = 0;
            Analyze(sampleRate);
        }
    }

    private void Analyze(int sampleRate)
    {
        for (int i = 0; i < FftSize; i++)
        {
            _fft[i].X = _ring[(_ringPos + i) % FftSize] * _window[i];
            _fft[i].Y = 0;
        }
        FastFourierTransform.FFT(true, FftBits, _fft);

        double binHz = (double)sampleRate / FftSize;
        for (int b = 0; b < Bands.Length; b++)
        {
            int lo = Math.Max(1, (int)(Bands[b].Lo / binHz));
            int hi = Math.Min(FftSize / 2 - 1, (int)(Bands[b].Hi / binHz));
            double acc = 0;
            for (int k = lo; k <= hi; k++)
            {
                double re = _fft[k].X, im = _fft[k].Y;
                acc += re * re + im * im;
            }
            double rms = Math.Sqrt(acc / Math.Max(1, hi - lo + 1));
            double db = 20 * Math.Log10(rms + 1e-12);

            // Ganancia automática: el pico de cada banda decae despacio
            _peakDb[b] = Math.Max(db, Math.Max(_peakDb[b] - 0.04, -75));
            double floor = _peakDb[b] - 28;
            double level = db < -95 ? 0 : (db - floor) / 28;
            // Al cuadrado casi: con música fuerte todas las bandas rondan su pico y las barras se veían iguales
            Levels[b] = (float)Math.Pow(Math.Clamp(level, 0, 1), 1.8);
        }
    }

    // ───────── Cambios de dispositivo (auriculares, etc.) ─────────

    public void OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId)
    {
        if (flow == DataFlow.Render && role == Role.Multimedia) DefaultDeviceChanged?.Invoke();
    }
    public void OnDeviceStateChanged(string deviceId, DeviceState newState) { }
    public void OnDeviceAdded(string pwstrDeviceId) { }
    public void OnDeviceRemoved(string deviceId) { }
    public void OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key) { }

    public void Dispose()
    {
        try { _enumerator.UnregisterEndpointNotificationCallback(this); } catch { }
        Stop();
        _enumerator.Dispose();
    }
}
