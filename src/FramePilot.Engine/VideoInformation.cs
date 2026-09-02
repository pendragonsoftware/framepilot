namespace FramePilot.Engine;

public sealed class VideoInformation
{
    public required string Path { get; init; }
    public required int Width { get; init; }
    public required int Height { get; init; }
    public required int RotationDegrees { get; init; }
    public required double Fps { get; init; }
    public required int FrameCount { get; init; }
    public (int Num, int Den) TimeBase { get; init; }
    public DateTimeOffset? CreationTime { get; init; }
    public (double Latitude, double Longitude, double? Altitude)? Location { get; init; }
    public TimeSpan Duration { get; init; }
    public string? DeviceMake { get; init; }
    public string? DeviceModel { get; init; }
    public bool HasAudio { get; init; }
    public int AudioSampleRate { get; init; }
    public int AudioChannels { get; init; }
}