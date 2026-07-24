using AVFoundation;
using FramePilot.Engine;

namespace FramePilot.Player.Platforms.MacCatalyst.Audio;

/// <summary>
/// Streams <see cref="AudioChunk"/>s via AVAudioEngine/AVAudioPlayerNode. Fixed to interleaved
/// 16-bit PCM, stereo, 48kHz - matching the ffmpeg_videoengine native engine's fixed resample
/// output format (kOutSampleRate/kOutChannels in engine.cpp).
///
/// NOTE: MacCatalyst is not currently an active TargetFramework in FramePilot.csproj (see the
/// commented-out entry there), so this has not been build-verified - it mirrors the same
/// not-yet-wired-up state as the rest of Platforms/MacCatalyst/ViewerHandler.cs.
/// </summary>
internal sealed class AvAudioEngineOutput : IAudioOutput
{
    private readonly AVAudioEngine _engine = new();
    private readonly AVAudioPlayerNode _player = new();
    private readonly AVAudioFormat _format;

    public AvAudioEngineOutput()
    {
        _format = new AVAudioFormat(AVAudioCommonFormat.PCMInt16, 48000, 2, true);

        _engine.AttachNode(_player);
        _engine.Connect(_player, _engine.MainMixerNode, _format);

        _engine.StartAndReturnError(out _);
        _player.Play();
    }

    public unsafe void Submit(AudioChunk chunk)
    {
        if (chunk.Pcm.Length == 0) return;

        const int bytesPerSample = 2; // S16
        var frameCount = (uint)(chunk.Pcm.Length / (bytesPerSample * chunk.Channels));
        if (frameCount == 0) return;

        var buffer = new AVAudioPcmBuffer(_format, frameCount) { FrameLength = frameCount };

        var channelData = (short**)buffer.Int16ChannelData;
        var dst = (byte*)channelData[0];
        fixed (byte* src = chunk.Pcm)
        {
            Buffer.MemoryCopy(src, dst, chunk.Pcm.Length, chunk.Pcm.Length);
        }

        _player.ScheduleBuffer(buffer, null);
    }

    public void Reset()
    {
        _player.Stop();
        _player.Play();
    }

    public void Dispose()
    {
        _player.Stop();
        _engine.Stop();
        _player.Dispose();
        _engine.Dispose();
    }
}
