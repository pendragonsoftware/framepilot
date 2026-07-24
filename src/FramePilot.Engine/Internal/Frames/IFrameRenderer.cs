namespace FramePilot.Engine;

public interface IFrameRenderer : IDisposable
{
    void Render(ICachedFrame frame);
}