# Mac Catalyst FFmpeg Agent Handoff

This repo has been prepared from Windows for a first Mac Catalyst FFmpeg runtime pass. The goal on the Mac is to build and validate CPU-readable decoding first. Do not start with VideoToolbox zero-copy; the native engine can try FFmpeg hardware acceleration, but the managed rendering path should work from copied frames before GPU-resident frame plumbing is added.

## What Changed

- Added `src/FramePilot.Player.Ffmpeg.MacCatalyst`.
  - Public registration: `FramePilot.Player.Ffmpeg.MacCatalyst.DependencyInjection.AddFfmpegMacCatalystVideoEngine`.
  - Mac loader: `src/FramePilot.Player.Ffmpeg.MacCatalyst/Internal/NativeBootstrap.cs`.
  - It reuses the existing managed P/Invoke engine implementation from `src/FramePilot.Player.Ffmpeg.Windows/Internal`.
- Moved the shared managed FFmpeg engine classes into namespace `FramePilot.Player.Ffmpeg.Internal`.
- Updated `src/FramePilot.Player/FramePilot.Player.csproj` so non-Windows builds target `net10.0-maccatalyst` and reference the Mac Catalyst FFmpeg package.
- Updated `src/FramePilot.Player/DependencyInjection.cs` so `UseFramePilot()` registers the FFmpeg engine on Mac Catalyst.
- Added `native/ffmpeg_videoengine/CMakeLists.txt` as a native bridge build entry point once Mac Catalyst FFmpeg libraries exist.
- Updated `native/ffmpeg_videoengine/interop.hpp` to mark non-Windows C exports with default symbol visibility.

## Expected Native Runtime Layout

Place Mac Catalyst native outputs here:

- `src/FramePilot.Player.Ffmpeg.MacCatalyst/runtimes/maccatalyst-arm64/native`
- `src/FramePilot.Player.Ffmpeg.MacCatalyst/runtimes/maccatalyst-x64/native`

The loader accepts these names:

- `libffmpeg_videoengine.dylib` or `ffmpeg_videoengine.dylib`
- `libavutil.60.dylib` or `libavutil.dylib`
- `libswresample.6.dylib` or `libswresample.dylib`
- `libswscale.9.dylib` or `libswscale.dylib`
- `libavcodec.62.dylib` or `libavcodec.dylib`
- `libavformat.62.dylib` or `libavformat.dylib`
- `libavfilter.11.dylib` or `libavfilter.dylib`
- Optional: `libavdevice.62.dylib` or `libavdevice.dylib`

Prefer `@loader_path` install names/RPATHs so `libffmpeg_videoengine.dylib` can find the FFmpeg dylibs sitting beside it in the app bundle/output directory.

## First Mac Commands To Try

From repo root:

```bash
dotnet workload restore samples/FramePilot.Player.Sample/FramePilot.Player.Sample.csproj
dotnet restore samples/FramePilot.Player.Sample/FramePilot.Player.Sample.csproj
dotnet build src/FramePilot.Player.Ffmpeg.MacCatalyst/FramePilot.Player.Ffmpeg.MacCatalyst.csproj -f net10.0-maccatalyst -r maccatalyst-arm64
```

That build will probably fail until the native `.dylib` files are present, but it should expose any managed project/targeting errors first.

Once native files are copied into the runtime folder, try:

```bash
dotnet build samples/FramePilot.Player.Sample/FramePilot.Player.Sample.csproj -f net10.0-maccatalyst -r maccatalyst-arm64
dotnet run --project samples/FramePilot.Player.Sample/FramePilot.Player.Sample.csproj -f net10.0-maccatalyst -r maccatalyst-arm64
```

## Native Bridge Build Shape

The new CMake file expects a Mac Catalyst FFmpeg install root:

```bash
cmake -S native/ffmpeg_videoengine -B artifacts/maccatalyst-arm64/ffmpeg_videoengine \
  -DFFMPEG_ROOT=/path/to/ffmpeg-maccatalyst-arm64 \
  -DCMAKE_BUILD_TYPE=Release

cmake --build artifacts/maccatalyst-arm64/ffmpeg_videoengine --config Release
```

The exact CMake toolchain flags may need adjustment for Catalyst on the Mac. The important requirement is that both FFmpeg and `libffmpeg_videoengine.dylib` are built for the same Mac Catalyst slice, not plain macOS and not iOS device.

Useful checks:

```bash
file path/to/libffmpeg_videoengine.dylib
otool -L path/to/libffmpeg_videoengine.dylib
nm -gU path/to/libffmpeg_videoengine.dylib | grep vfs_create
```

## Likely First Failure Points

- Wrong platform slice: a plain macOS arm64 dylib is not a Mac Catalyst arm64 dylib.
- Missing or absolute FFmpeg install names. Use `install_name_tool` so sibling dylibs resolve through `@loader_path`.
- Native library copied to build output but not into the final `.app` bundle. If that happens, inspect the generated app contents and adjust the Mac package item metadata.
- `CoreGraphicsGpuFrame.FromNv12` and `FromYuv420p` assume compact chroma planes when stride is not supplied. If decoded FFmpeg planes arrive padded, fix the managed copy helpers after reproducing with a real file.
- Audio/rendering should be validated after basic `OpenAndRetrieveMetadata` and keyframe fetch work.

## Explicitly Deferred

- VideoToolbox zero-copy frame dispatch.
- Mapping `AV_PIX_FMT_VIDEOTOOLBOX` / `CVPixelBufferRef` into a native Mac renderer.
- Universal `.xcframework` packaging. Start with `maccatalyst-arm64`, then add `maccatalyst-x64`, then package both.
