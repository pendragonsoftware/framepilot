namespace FramePilot.Player;

public sealed class Subtitles
{
    public List<SubtitleSpan> Spans { get; init; } = [];
}

public sealed record SubtitleSpan(
    TimeSpan Start,
    TimeSpan End,
    long StartFrame,
    long EndFrame,
    string Text);

