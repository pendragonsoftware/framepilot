![FramePilot](assets/banner.png)

# FramePilot

`FramePilot` is a .NET MAUI video playback and frame-scrubbing library built around a managed caching engine and an FFmpeg-backed native decoder. It is designed for apps that need more than simple media playback: frame-accurate seeking, keyframe-aware cache warmup, GPU-backed rendering on Windows, reverse playback, configurable RAM/VRAM cache budgets, and access to decoded video timing information.

The current package set is focused on Windows desktop x64. The repository is structured so the engine, MAUI player controls, Windows FFmpeg package, native C++ bridge, sample app, and tests can evolve independently.

## Packages

Install the MAUI player package into your application:

```powershell
dotnet add package FramePilot.Player
```

For Windows builds, the player brings in the FFmpeg native package:

```powershell
dotnet add package FramePilot.Player.Ffmpeg.Windows
```

Mac Catalyst FFmpeg package scaffolding is present in source as `FramePilot.Player.Ffmpeg.MacCatalyst`, but it still requires Mac-built FFmpeg and `libffmpeg_videoengine.dylib` runtime assets before it can be released.

If you only need the lower-level frame cache and engine abstractions, install:

```powershell
dotnet add package FramePilot.Engine
```

`FramePilot.Player` depends on a platform FFmpeg package for supported builds today because there is not yet a non-FFmpeg engine implementation. During local development, the sample app references the projects directly.

## Supported Platforms

| Platform | Status | Notes |
| --- | --- | --- |
| Windows x64 | Supported | FFmpeg native runtime, GPU rendering path, audio, frame cache, and scrub/play controls. |
| Mac Catalyst | Experimental, native assets required | Managed package scaffolding and handlers exist; first runtime pass needs Mac Catalyst FFmpeg dylibs and `libffmpeg_videoengine.dylib`. |
| iOS | Planned | Future FFmpeg packaging, native decoder builds, and MAUI handlers are planned. |
| Android | Planned | Future FFmpeg packaging, native decoder builds, and MAUI handlers are planned. |

## Quick Start

Register the player in `MauiProgram.cs`:

```csharp
using Microsoft.Extensions.Logging;
using FramePilot.Engine;
using FramePilot.Player;

namespace MyApp;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();

        builder
            .UseMauiApp<App>()
            .UseFramePilot(options =>
            {
                options.PixelFormat = PixelFormat.YUV420P;
                options.UseGpu = true;
                options.RamCacheBudgetMb = 256;
                options.GpuCacheBudgetMb = 512;
                options.EnableAudio = true;
                options.CachingEnabled = true;
            });

#if DEBUG
        builder.Logging.AddDebug();
#endif

        return builder.Build();
    }
}
```

Add a viewer and controls to a page:

```xml
<?xml version="1.0" encoding="utf-8" ?>
<ContentPage
    x:Class="MyApp.VideoPage"
    xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
    xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
    xmlns:video="clr-namespace:FramePilot.Player;assembly=FramePilot.Player">

    <Grid RowDefinitions="*,Auto">
        <video:Viewer
            x:Name="VideoViewer"
            BackgroundColor="Black" />

        <video:Controls
            x:Name="VideoControls"
            Grid.Row="1" />
    </Grid>
</ContentPage>
```

Open a video through `IVideoEngineManager` and attach it to the controls:

```csharp
using FramePilot.Engine;

namespace MyApp;

public partial class VideoPage : ContentPage
{
    private readonly IVideoEngineManager _engine;

    public VideoPage(IVideoEngineManager engine)
    {
        InitializeComponent();

        _engine = engine;
        VideoViewer.Engine = engine;
        VideoControls.Engine = engine;
        VideoControls.Viewer = VideoViewer;
    }

    private async Task OpenVideo(string path)
    {
        await _engine.Open(path);

        _engine.PopulateCache(frameIndex: 0);
        VideoViewer.SetFrameIndex(0);
    }
}
```

Use the platform file picker to choose a file:

```csharp
private async Task PickAndOpenVideo()
{
    var result = await FilePicker.Default.PickAsync(new PickOptions
    {
        PickerTitle = "Choose a video file"
    });

    if (result is null)
    {
        return;
    }

    await OpenVideo(result.FullPath);
}
```

## Playback And Scrubbing

`Viewer` renders the current frame and exposes simple playback commands:

```csharp
VideoViewer.Play();
VideoViewer.Pause();
VideoViewer.ReversePlay();
VideoViewer.SetFrameIndex(120);
```

`Controls` provides a ready-made scrub bar, frame stepping, reverse play, play/pause, cache tick marks, and time/frame labels. Bind it to the same `IVideoEngineManager` and `Viewer` instance.

You can also drive the engine directly:

```csharp
_engine.PlaybackRate = 0.5;
_engine.PopulateCache(frameIndex: 240);
_engine.SetGpuCacheBudgetMb(1024);
_engine.SetRamCacheBudgetMb(512);
```

## Configuration Options

`UseFramePilot` accepts a `VideoEngineConfiguration` callback:

```csharp
.UseFramePilot(options =>
{
    options.UseGpu = true;
    options.PixelFormat = PixelFormat.NV12;
    options.GpuCacheBudgetMb = 768;
    options.RamCacheBudgetMb = 256;
    options.EnableAudio = true;
    options.CachingEnabled = true;
});
```

Key options:

- `UseGpu`: caches and renders frames using the GPU where supported. This is recommended on Windows.
- `PixelFormat`: controls decoded frame storage. `YUV420P` and `NV12` are compact and GPU-friendly; `BGRA` is larger but simple.
- `RamCacheBudgetMb`: target system memory cache budget.
- `GpuCacheBudgetMb`: target VRAM cache budget when GPU mode is enabled.
- `EnableAudio`: enables FFmpeg audio decode for playback and frame stepping.
- `CachingEnabled`: enables the surrounding frame/keyframe cache. Disable for "latest request wins" scrubber scenarios.

## Low-Level Engine Usage

Apps that do not need the MAUI controls can register the engine services directly:

```csharp
using FramePilot.Engine;
using FramePilot.Player.Ffmpeg.Windows;

builder.Services.AddFfmpegWindowsVideoEngine();
builder.Services.AddVideoEngine(
    pixelFormat: PixelFormat.YUV420P,
    useGpu: true,
    initialCacheBudgetMb: 256,
    initialGpuCacheBudgetMb: 512,
    enableAudio: true,
    cachingEnabled: true);
```

Then consume `IVideoEngineManager` from dependency injection:

```csharp
public sealed class VideoService(IVideoEngineManager engine)
{
    public async Task LoadAsync(string path)
    {
        await engine.Open(path);
        engine.PopulateCache(0);
    }
}
```

## Native Runtime Notes

The `FramePilot.Player.Ffmpeg.Windows` package includes FFmpeg runtime binaries and the `ffmpeg_videoengine.dll` native bridge. Large native runtime files are tracked with Git LFS in this repository and ship as native package assets under:

```text
runtimes/win-x64/native
```

The C++ project in `native/ffmpeg_videoengine` copies its post-build output into the Windows x64 package runtime folder so local package builds pick up the latest native bridge.

iPhone-recorded MOVs are first-class citizens: HEVC 10-bit decodes through both the software and D3D11VA paths (with transparent software fallback), BT.2020 HLG/PQ HDR - including the HLG base layer of Dolby Vision profile 8.4 - is tone-mapped to SDR for playback frames and poster frames, display-matrix rotation is applied to the decoded pixels, seeks are frame accurate across long GOPs, and multi-track audio picks the default decodable track. See [CHANGELOG.md](CHANGELOG.md) for details.


### FFmpeg License

`FramePilot.Player` and `FramePilot.Engine` are licensed under MIT. The `FramePilot.Player.Ffmpeg.*` runtime packages are FFmpeg-backed and are marked as GPL-3.0-or-later with license acceptance required. Each package includes the FFmpeg GPL license text under `THIRD-PARTY-NOTICES/LICENSE`.

## Repository Layout

```text
native/   C++ FFmpeg bridge and native build assets
samples/  Sample MAUI applications
src/      C# packages: FramePilot.Engine, FramePilot.Player, FramePilot.Player.Ffmpeg.*
tests/    Automated tests
```

## Roadmap: iOS And Android

The current architecture intentionally separates the managed engine, MAUI controls, platform handlers, and native decoder bridge so additional platforms can be added without rewriting the public API.

Planned Windows runtime work includes building a custom trimmed FFmpeg x64 build that keeps only the codecs, demuxers, filters, protocols, and hardware acceleration paths required by FramePilot. This should reduce package size and native dependency surface while preserving the current Windows feature set.

Planned iOS and Android work includes:

- building FFmpeg native libraries for iOS device/simulator and Android ABIs;
- adding package runtime assets for each target platform;
- implementing platform handlers for rendering decoded frames efficiently;
- wiring platform audio output to the existing `IAudioOutput` abstraction;
- validating hardware acceleration support and fallback CPU decode paths per platform;
- extending the sample app and tests to cover mobile file access, playback, and scrubbing.

The expected app-facing setup should remain the same:

```csharp
builder.UseFramePilot(options =>
{
    options.UseGpu = true;
    options.GpuCacheBudgetMb = 512;
});
```

Platform-specific native packaging should be handled by the NuGet packages rather than by application code.

## Status

This project is under active development. The Windows path is the primary supported target today; iOS and Android support are planned next steps.

## License And Attribution

FramePilot is open source under the MIT License (see MIT license tab).

![Pendragon Development](assets/pendragonicon.png)

Attribution to [Pendragon Development](http://www.pendragondevelopment.com) is appreciated. If FramePilot helps your project, a mention of Pendragon Development or a link back to the FramePilot repository is welcome, but not required by the license.
