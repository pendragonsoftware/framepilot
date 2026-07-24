using FramePilot.Engine.Renderers;

namespace FramePilot.Engine;

public static class VideoFrameExtensions
{
    public static int GetBgraBufferSize(this ICachedFrame frame)
    {
        ArgumentNullException.ThrowIfNull(frame);

        return checked(frame.Width * frame.Height * 4);
    }

    public static byte[] ToBgraArray(this ICachedFrame frame)
    {
        ArgumentNullException.ThrowIfNull(frame);

        var bgra = new byte[frame.GetBgraBufferSize()];
        frame.CopyToBgra(bgra);
        return bgra;
    }

    public static void SaveFrameAsPng(this ICachedFrame frame, string path)
    {
        ArgumentNullException.ThrowIfNull(frame);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        using var renderer = new PngFrameRenderer(path);
        renderer.Render(frame);
    }

    public static void WritePngToStream(this ICachedFrame frame, Stream stream)
    {
        ArgumentNullException.ThrowIfNull(frame);
        ArgumentNullException.ThrowIfNull(stream);

        using var renderer = new ImageStreamFrameRenderer(stream);
        renderer.Render(frame);
    }
}
