namespace FramePilot.Engine;

public static class VideoEngineExtensions
{
    public static int TimeToFrameIndex(this IVideoEngineManager engine, double seconds)
    {
        var info = engine.VideoInfo;
        if (info == null) { return 0; }

        if (info.FrameCount <= 0) { return 0; }

        var index = (int)(Math.Round(seconds * info.Fps));

        return Math.Clamp(index, 0, Math.Max(0, info.FrameCount - 1));
    }

    public static double GetTimestampSeconds(this IVideoEngineManager engine, int frameIndex)
    {
        var info = engine.VideoInfo;
        if (info == null) { return 0; }

        if (info.FrameCount <= 0) { return 0; }

        var clamped = Math.Clamp(frameIndex, 0, Math.Max(0, info.FrameCount - 1));

        return (double)clamped / info.Fps;
    }
}