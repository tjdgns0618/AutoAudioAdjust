using NAudio.CoreAudioApi;
using NAudio.Dsp;
using NAudio.Wave;
using System.Runtime.InteropServices;

namespace AutoAudioAdjust.App.Audio;

// The loopback PID belongs to WebView2. Render in the parent, outside that capture tree.
public sealed class SpotifyOutput : IDisposable
{
    public const float SourceLevel = .0001f;
    private const float Restore = 1f / SourceLevel;
    private static readonly int[] Frequencies = [31, 63, 125, 250, 500, 1000, 2000, 4000, 8000, 16000];
    private readonly BufferedWaveProvider _queue = new(WaveFormat.CreateIeeeFloatWaveFormat(44100, 2))
    {
        BufferDuration = TimeSpan.FromMilliseconds(200), DiscardOnBufferOverflow = true
    };
    private readonly MMDevice _device;
    private readonly WasapiOut _output;
    private volatile int[] _levels = new int[11];
    private int[]? _previous;
    private BiQuadFilter[][] _filters = [];
    private byte[] _bytes = new byte[16384];
    private long _lastSignal = -1000;
    private int _settle = 44100 / 2; // 250 ms stereo, discard pre-attenuation packets
    private volatile float _volume;
    public volatile string? Failure;
    private volatile bool _failed;
    public string DeviceId { get; }
    public bool Failed => _failed;
    public bool HasSignal => Environment.TickCount64 - Interlocked.Read(ref _lastSignal) < 650;

    public SpotifyOutput(string deviceId)
    {
        DeviceId = deviceId;
        using var devices = new MMDeviceEnumerator();
        _device = devices.GetDevice(deviceId);
        try
        {
            _output = new WasapiOut(_device, AudioClientShareMode.Shared, true, 20);
            _output.Init(_queue);
            _output.PlaybackStopped += (_, e) =>
            {
                Failure = e.Exception?.Message ?? "장치 중단";
                _failed = true;
            };
            _output.Play();
        }
        catch
        {
            _output?.Dispose();
            _device.Dispose();
            throw;
        }
    }

    public void Update(float volume, int[] levels)
    {
        _volume = Math.Clamp(volume, 0, 1);
        if (!_levels.SequenceEqual(levels)) _levels = [.. levels];
    }

    public void Process(float[] pcm, int count)
    {
        var data = pcm.AsSpan(0, count);
        if (_failed || _settle > 0)
        {
            _settle -= count;
            data.Clear();
            return;
        }
        // Never amplify a packet from an unattenuated or externally changed session.
        foreach (var sample in data)
        {
            if (!float.IsFinite(sample) || Math.Abs(sample) > 1.5f / Restore)
            {
                Failure = "입력 신호가 예상 범위를 넘었습니다.";
                _failed = true;
                data.Clear();
                return;
            }
        }
        var levels = _levels;
        if (_previous != levels)
        {
            _filters = Enumerable.Range(0, 2).Select(_ => Frequencies.Select((hz, i) =>
                BiQuadFilter.PeakingEQ(44100, hz, 1.41f, levels[i+1])).ToArray()).ToArray();
            _previous = levels;
        }
        float volume = _volume;
        float gain = Restore * MathF.Pow(10, levels[0] / 20f);
        float peak = 0;
        for (int i = 0; i < count; i++)
        {
            float x = pcm[i] * gain;
            foreach (var filter in _filters[i & 1]) x = filter.Transform(x);
            if (Math.Abs(x) > .9f)
                x = MathF.CopySign(.9f + .1f * MathF.Tanh((Math.Abs(x) - .9f) * 10), x);
            pcm[i] = x * volume;
            peak = Math.Max(peak, Math.Abs(pcm[i]));
        }
        if (peak > .00001f) Interlocked.Exchange(ref _lastSignal, Environment.TickCount64);
        var bytes = MemoryMarshal.AsBytes(data);
        if (_bytes.Length < bytes.Length) _bytes = new byte[bytes.Length];
        bytes.CopyTo(_bytes);
        if (_queue.BufferedDuration.TotalMilliseconds > 100) _queue.ClearBuffer();
        _queue.AddSamples(_bytes, 0, bytes.Length);
    }

    public void Dispose()
    {
        _failed = true;
        _output.Dispose();
        _device.Dispose();
    }
}
