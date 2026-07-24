using NAudio.CoreAudioApi;
using NAudio.Wave;
using FramePilot.Engine;

namespace FramePilot.Player.Platforms.Windows.Audio;

/// <summary>
/// Streams <see cref="AudioChunk"/>s to the default output device via WASAPI. Fixed to
/// interleaved 16-bit PCM, stereo, 48kHz - matching the ffmpeg_videoengine native engine's
/// fixed resample output format (kOutSampleRate/kOutChannels in engine.cpp), so no per-chunk
/// format negotiation is needed.
/// </summary>
internal sealed class WasapiAudioOutput : IAudioOutput
{
    private readonly BufferedWaveProvider _buffer;
    private readonly WasapiOut _output;

    public WasapiAudioOutput()
    {
        var format = new WaveFormat(48000, 16, 2);
        _buffer = new BufferedWaveProvider(format)
        {
            DiscardOnBufferOverflow = true,
            BufferDuration = TimeSpan.FromSeconds(2),
        };

        _output = new WasapiOut(AudioClientShareMode.Shared, latency: 50);
        _output.Init(_buffer);
        _output.Play();
    }

    public void Submit(AudioChunk chunk)
    {
        if (chunk.Pcm.Length == 0) return;
        _buffer.AddSamples(chunk.Pcm, 0, chunk.Pcm.Length);
    }

    public void Reset()
    {
        _buffer.ClearBuffer();
    }

    public void Dispose()
    {
        _output.Stop();
        _output.Dispose();
    }
}
