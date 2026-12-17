using System;
using System.Runtime.InteropServices;
using System.Threading;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using NAudio.Dsp;
using NAudio.Wave;

namespace Isla;

public sealed class AudioEngine : IDisposable, IMMNotificationClient
{
    private const int FftBits = 11;
    private const int FftSize = 1 << FftBits;
    private const int FftMask = FftSize - 1;
    private const int Hop = FftSize / 4;
    private static readonly Guid IeeeFloatSubFormat = new("00000003-0000-0010-8000-00aa00389b71");

    private static readonly (double Lo, double Hi)[] Bands = { (40, 200), (200, 800), (800, 3000), (3000, 12000) };

    private readonly MMDeviceEnumerator _enumerator = new();
    private readonly object _dataGate = new();
    private MMDevice? _device;
    private WasapiLoopbackCapture? _capture;
    private WaveFormat? _waveFormat;
    private volatile bool _stopping;

    private readonly float[] _ring = new float[FftSize];
    private int _ringPos, _sinceLast;
    private readonly Complex[] _fft = new Complex[FftSize];
    private readonly float[] _window = new float[FftSize];
    private readonly double[] _peakDb = { -40, -40, -40, -40 };

    public readonly float[] Levels = new float[4];

    public string CurrentDeviceName { get; private set; } = "";

    private long _lastData;
    public bool IsReceiving => Environment.TickCount64 - Volatile.Read(ref _lastData) < 250;

    public event Action<float, bool>? VolumeChanged;
    public event Action? DefaultDeviceChanged;
    public event Action? CaptureFailed;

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
            _stopping = false;
            _device = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            CurrentDeviceName = _device.FriendlyName ?? "";
            _device.AudioEndpointVolume.OnVolumeNotification += OnVolumeNotification;
            _capture = new WasapiLoopbackCapture(_device);
            _waveFormat = _capture.WaveFormat;
            _capture.DataAvailable += OnData;
            _capture.RecordingStopped += OnRecordingStopped;
            _capture.StartRecording();
        }
        catch (Exception error)
        {
            if (_capture != null)
            {
                _capture.DataAvailable -= OnData;
                _capture.RecordingStopped -= OnRecordingStopped;
                try { _capture.Dispose(); } catch { }
                _capture = null;
                _waveFormat = null;
            }
            Log.Error("Audio: iniciar la captura", error);
            if (_device != null) CaptureFailed?.Invoke();
        }
        VolumeChanged?.Invoke(Volume, Muted);
    }

    private void Stop()
    {
        _stopping = true;
        if (_capture != null)
        {
            _capture.DataAvailable -= OnData;
            _capture.RecordingStopped -= OnRecordingStopped;
            try { _capture.StopRecording(); } catch { }
            lock (_dataGate)
            {
                _capture.Dispose();
                _capture = null;
                _waveFormat = null;
            }
        }
        if (_device != null)
        {
            try { _device.AudioEndpointVolume.OnVolumeNotification -= OnVolumeNotification; } catch { }
            _device.Dispose();
            _device = null;
        }
        lock (_dataGate)
        {
            Array.Clear(_ring);
            _ringPos = 0;
            _sinceLast = 0;
            for (int i = 0; i < _peakDb.Length; i++) _peakDb[i] = -40;
            for (int i = 0; i < Levels.Length; i++) Volatile.Write(ref Levels[i], 0f);
            Volatile.Write(ref _lastData, 0L);
        }
    }

    private void OnRecordingStopped(object? sender, StoppedEventArgs e)
    {
        if (_stopping || !ReferenceEquals(sender, _capture)) return;
        if (e.Exception != null) Log.Error("Audio: la captura se cortó", e.Exception);
        CaptureFailed?.Invoke();
    }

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

    private void OnData(object? sender, WaveInEventArgs e)
    {
        if (_stopping) return;
        lock (_dataGate)
        {
            if (_stopping || !ReferenceEquals(sender, _capture) || _waveFormat is not { } fmt) return;
            int ch = fmt.Channels;
            int bps = fmt.BitsPerSample / 8;
            int frame = bps * ch;
            bool isFloat = fmt.Encoding == WaveFormatEncoding.IeeeFloat ||
                           (fmt is WaveFormatExtensible ext && ext.SubFormat == IeeeFloatSubFormat) ||
                           (fmt.Encoding == WaveFormatEncoding.Extensible && fmt is not WaveFormatExtensible && fmt.BitsPerSample == 32);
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
            Volatile.Write(ref _lastData, Environment.TickCount64);
        }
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
            _fft[i].X = _ring[(_ringPos + i) & FftMask] * _window[i];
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

            _peakDb[b] = Math.Max(db, Math.Max(_peakDb[b] - 0.04, -75));
            double floor = _peakDb[b] - 28;
            double level = db < -95 ? 0 : (db - floor) / 28;
            Volatile.Write(ref Levels[b], (float)Math.Pow(Math.Clamp(level, 0, 1), 1.8));
        }
    }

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
