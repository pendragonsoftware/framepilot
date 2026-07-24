namespace FramePilot.Engine;

/// <summary>
/// Interleaved 16-bit PCM audio belonging to a single video frame's presentation window.
/// </summary>
public sealed record AudioChunk(int SampleRate, int Channels, byte[] Pcm);
