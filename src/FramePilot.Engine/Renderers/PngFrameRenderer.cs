using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.PixelFormats;
using FramePilot.Engine.Internal.Renderers;

namespace FramePilot.Engine.Renderers;

public class PngFrameRenderer(string path) : ScratchFrameRenderer, IFrameRenderer
{
    public virtual void Render(ICachedFrame frame)
    {
        var scratch = EnsureScratch(frame);

        frame.CopyToBgra(scratch);

        using Image<Bgra32> img = Image.LoadPixelData<Bgra32>(scratch, frame.Width, frame.Height);
        img.Save(path, new PngEncoder());
    }
}