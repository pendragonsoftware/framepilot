# FramePilot.Player.Ffmpeg.MacCatalyst

This package contains the managed FFmpeg engine binding for Mac Catalyst.

Native binaries are expected under:

- `runtimes/maccatalyst-arm64/native`
- `runtimes/maccatalyst-x64/native`

Initial CPU-readable runtime asset names expected by `NativeBootstrap`:

- `libffmpeg_videoengine.dylib` or `ffmpeg_videoengine.dylib`
- `libavutil.60.dylib` or `libavutil.dylib`
- `libswresample.6.dylib` or `libswresample.dylib`
- `libswscale.9.dylib` or `libswscale.dylib`
- `libavcodec.62.dylib` or `libavcodec.dylib`
- `libavformat.62.dylib` or `libavformat.dylib`
- `libavfilter.11.dylib` or `libavfilter.dylib`
- Optional: `libavdevice.62.dylib` or `libavdevice.dylib`

VideoToolbox GPU-resident frame handling is intentionally deferred. The first Mac Catalyst pass should build FFmpeg with software frame readback working through the existing C ABI.
