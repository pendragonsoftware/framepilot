namespace FramePilot.Engine;

public interface ICachedFrame : IDisposable
{
    int Width { get; }
    int Height { get; }

    bool IsOnGpu { get; }

    /// <summary>
    /// Copies this frame into a tightly packed BGRA buffer. The destination must be at least
    /// <c>Width * Height * 4</c> bytes.
    /// </summary>
    void CopyToBgra(byte[] destination);
}
