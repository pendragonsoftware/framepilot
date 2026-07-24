using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.PixelFormats;
using FramePilot.Engine.Internal.Renderers;

namespace FramePilot.Engine.Renderers;

public class ImageStreamFrameRenderer : ScratchFrameRenderer, IFrameRenderer
{
    private readonly Stream? _defaultStream;

    public ImageStreamFrameRenderer()
    {
    }

    public ImageStreamFrameRenderer(Stream stream)
    {
        _defaultStream = stream;
    }

    public virtual void Render(ICachedFrame frame)
    {
        if (_defaultStream is null)
        {
            throw new InvalidOperationException("No default stream configured. Use Render(frame, stream).");
        }

        Render(frame, _defaultStream);
    }

    public virtual void Render(ICachedFrame frame, Stream stream)
    {
        var scratch = EnsureScratch(frame);

        frame.CopyToBgra(scratch);

        using Image<Bgra32> img = Image.LoadPixelData<Bgra32>(scratch, frame.Width, frame.Height);
        img.Save(stream, new PngEncoder());
        if (stream.CanSeek)
        {
            stream.Position = 0;
        }
    }
}
