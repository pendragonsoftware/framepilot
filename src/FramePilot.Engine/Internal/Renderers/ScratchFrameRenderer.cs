namespace FramePilot.Engine.Internal.Renderers;

public abstract class ScratchFrameRenderer
{
    private byte[]? _scratch; // reusable output buffer (Width*Height*4)

    public ScratchFrameRenderer() { }

    public virtual void Dispose()
    {
        _scratch = null;
    }

    protected byte[] EnsureScratch(ICachedFrame frame)
    {
        int pixelBytes = checked(frame.Width * frame.Height * 4);
        if (_scratch is null || _scratch.Length < pixelBytes)
            _scratch = new byte[pixelBytes];
        return _scratch;
    }
}