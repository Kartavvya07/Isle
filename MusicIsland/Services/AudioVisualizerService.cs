using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using NAudio.Dsp;
using NAudio.Wave;

namespace MusicIsland.Services;

public sealed class AudioVisualizerService : IMMNotificationClient, IDisposable
{
    public const int BandCount = 36;
    private const int FftLength = 1024;
    private const int FftLog2 = 10;

    private readonly object _lock = new();
    private readonly float[] _sampleBuffer = new float[FftLength];
    private readonly Complex[] _fftBuffer = new Complex[FftLength];
    private readonly float[] _hannWindow = new float[FftLength];
    private readonly float[] _smoothedBands = new float[BandCount];
    private readonly int[] _bandBinStarts = new int[BandCount];
    private readonly int[] _bandBinEnds = new int[BandCount];

    private WasapiLoopbackCapture? _capture;
    private MMDeviceEnumerator? _deviceEnumerator;
    private int _sampleBufferPos;
    private int _sampleRate = 48000;
    private long _lastEmitTicks;
    private bool _isRunning;
    private bool _disposed;

    public event Action<float[], float>? BandsUpdated;

    public AudioVisualizerService()
    {
        for (int i = 0; i < FftLength; i++)
        {
            _hannWindow[i] = (float)(0.5 * (1.0 - Math.Cos(2.0 * Math.PI * i / (FftLength - 1))));
        }

        try
        {
            _deviceEnumerator = new MMDeviceEnumerator();
            _deviceEnumerator.RegisterEndpointNotificationCallback(this);
        }
        catch (Exception ex)
        {
            AppLogger.Warn($"Audio device notification registration failed: {ex.Message}");
        }
    }

    public void Start()
    {
        lock (_lock)
        {
            if (_disposed || _isRunning) return;
            _isRunning = true;
            StartCaptureInternal();
        }
    }

    public void Stop()
    {
        lock (_lock)
        {
            if (!_isRunning) return;
            _isRunning = false;
            StopCaptureInternal();
            Array.Clear(_smoothedBands);
        }
        BandsUpdated?.Invoke(new float[BandCount], 0f);
    }

    private void StartCaptureInternal()
    {
        try
        {
            StopCaptureInternal();

            if (_deviceEnumerator is null) return;
            using var device = _deviceEnumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            if (device is null) return;

            _capture = new WasapiLoopbackCapture(device);
            _sampleRate = _capture.WaveFormat.SampleRate;
            ComputeLogBandBins(_sampleRate);

            _capture.DataAvailable += OnDataAvailable;
            _capture.RecordingStopped += OnRecordingStopped;
            _capture.StartRecording();
        }
        catch (Exception ex)
        {
            // Silently disable if no audio device is present or capture fails.
            AppLogger.Warn($"WASAPI loopback capture unavailable: {ex.Message}");
            StopCaptureInternal();
        }
    }

    private void StopCaptureInternal()
    {
        if (_capture is null) return;

        try
        {
            _capture.DataAvailable -= OnDataAvailable;
            _capture.RecordingStopped -= OnRecordingStopped;
            _capture.StopRecording();
            _capture.Dispose();
        }
        catch
        {
            // Ignore disposal errors
        }
        finally
        {
            _capture = null;
        }
    }

    private void ComputeLogBandBins(int sampleRate)
    {
        const double minFreq = 45.0;
        double maxFreq = Math.Min(16000.0, sampleRate / 2.0 - 100.0);
        double binHz = (double)sampleRate / FftLength;

        for (int b = 0; b < BandCount; b++)
        {
            double fLow = minFreq * Math.Pow(maxFreq / minFreq, (double)b / BandCount);
            double fHigh = minFreq * Math.Pow(maxFreq / minFreq, (double)(b + 1) / BandCount);

            int binLow = Math.Clamp((int)Math.Floor(fLow / binHz), 1, FftLength / 2 - 1);
            int binHigh = Math.Clamp((int)Math.Ceiling(fHigh / binHz), binLow, FftLength / 2 - 1);

            _bandBinStarts[b] = binLow;
            _bandBinEnds[b] = binHigh;
        }
    }

    private void OnDataAvailable(object? sender, WaveInEventArgs e)
    {
        if (!_isRunning || e.BytesRecorded == 0 || _capture is null) return;

        var format = _capture.WaveFormat;
        int channels = Math.Max(1, format.Channels);
        int bytesPerSample = format.BitsPerSample / 8;
        if (bytesPerSample == 0) return;

        int frameSize = bytesPerSample * channels;
        int frameCount = e.BytesRecorded / frameSize;

        for (int i = 0; i < frameCount; i++)
        {
            int offset = i * frameSize;
            float mono = 0f;

            if (format.Encoding == WaveFormatEncoding.IeeeFloat && bytesPerSample == 4)
            {
                for (int ch = 0; ch < channels; ch++)
                {
                    mono += BitConverter.ToSingle(e.Buffer, offset + ch * 4);
                }
                mono /= channels;
            }
            else if (bytesPerSample == 2)
            {
                for (int ch = 0; ch < channels; ch++)
                {
                    mono += BitConverter.ToInt16(e.Buffer, offset + ch * 2) / 32768f;
                }
                mono /= channels;
            }

            _sampleBuffer[_sampleBufferPos++] = mono;
            if (_sampleBufferPos >= FftLength)
            {
                _sampleBufferPos = 0;
                ProcessFft();
            }
        }
    }

    private void ProcessFft()
    {
        long nowTicks = Environment.TickCount64;
        if (nowTicks - _lastEmitTicks < 30) // ~33 fps cap
            return;
        _lastEmitTicks = nowTicks;

        for (int i = 0; i < FftLength; i++)
        {
            _fftBuffer[i].X = _sampleBuffer[i] * _hannWindow[i];
            _fftBuffer[i].Y = 0;
        }

        FastFourierTransform.FFT(true, FftLog2, _fftBuffer);

        var output = new float[BandCount];
        float sumLevel = 0f;

        for (int b = 0; b < BandCount; b++)
        {
            int start = _bandBinStarts[b];
            int end = _bandBinEnds[b];
            float peak = 0f;

            for (int k = start; k <= end; k++)
            {
                float mag = (float)Math.Sqrt(_fftBuffer[k].X * _fftBuffer[k].X + _fftBuffer[k].Y * _fftBuffer[k].Y);
                if (mag > peak) peak = mag;
            }

            // Convert to normalized 0..1 perceptual scale with responsive dynamic range
            float db = 20f * (float)Math.Log10(peak + 1e-6f);
            float normalized = Math.Clamp((db + 54f) / 42f, 0f, 1f);
            normalized = MathF.Pow(normalized, 0.85f);

            // Fast attack, smooth release
            float prev = _smoothedBands[b];
            float smoothed = normalized > prev
                ? prev + (normalized - prev) * 0.62f
                : prev + (normalized - prev) * 0.22f;

            _smoothedBands[b] = smoothed;
            output[b] = smoothed;
            sumLevel += smoothed;
        }

        float overall = Math.Clamp(sumLevel / BandCount * 1.4f, 0f, 1f);
        BandsUpdated?.Invoke(output, overall);
    }

    private void OnRecordingStopped(object? sender, StoppedEventArgs e)
    {
        if (e.Exception is not null)
        {
            AppLogger.Warn($"WASAPI recording stopped with error: {e.Exception.Message}");
        }
    }

    public void OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId)
    {
        if (flow != DataFlow.Render || role != Role.Multimedia) return;

        lock (_lock)
        {
            if (_disposed || !_isRunning) return;
            StartCaptureInternal();
        }
    }

    public void OnDeviceStateChanged(string deviceId, DeviceState newState) { }
    public void OnDeviceAdded(string pwstrDeviceId) { }
    public void OnDeviceRemoved(string deviceId) { }
    public void OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key) { }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
            _isRunning = false;
            StopCaptureInternal();
        }

        try
        {
            _deviceEnumerator?.UnregisterEndpointNotificationCallback(this);
            _deviceEnumerator?.Dispose();
        }
        catch
        {
            // Ignore cleanup errors
        }
    }
}
