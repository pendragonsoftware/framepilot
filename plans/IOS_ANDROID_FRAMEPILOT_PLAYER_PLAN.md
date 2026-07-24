# iOS and Android FramePilot Control Implementation Plan

## Scope

Add first-class iOS and Android implementations for the `FramePilot` MAUI controls:

- `Player`: native platform playback for a single file path, using platform media APIs.
- `Viewer`: frame-accurate preview/playback backed by the existing `VideoEngine` abstractions.

FFmpeg binary acquisition, packaging, signing, and per-architecture native build production are intentionally out of scope for this plan. The plan assumes the native `ffmpeg_videoengine` library will become available to the .NET runtime for each target later.

## Current State

- `FramePilot.csproj` currently targets Mac Catalyst, and conditionally Windows when building on Windows.
- Handler registration exists for Windows and Mac Catalyst only.
- Windows has a `ViewerHandler` with CPU and GPU rendering paths plus WASAPI audio output.
- Mac Catalyst has:
  - `ViewerHandler` using `UIImageView` rendering plus `AVAudioEngine` output.
  - `PlayerHandler` using `AVPlayerLayer` for simple native playback.
- `NativeMethods` P/Invokes a single native library name, `ffmpeg_videoengine`.

## Goals

1. Enable `net10.0-ios` and `net10.0-android` target frameworks.
2. Add platform handlers for `Player` and `Viewer` on both iOS and Android.
3. Preserve the existing public cross-platform control API.
4. Keep native playback (`Player`) separate from frame-accurate engine playback (`Viewer`).
5. Prepare the managed project structure for platform native libraries without solving FFmpeg binary production yet.

## Non-Goals

- Building or sourcing FFmpeg binaries for iOS or Android.
- Hardware decoder integration beyond what native platform players already provide.
- Replacing the existing Windows or Mac Catalyst implementations.
- Redesigning the public `Player`, `Viewer`, or `VideoEngine` APIs unless gaps are discovered during implementation.

## Phase 1: Project Targeting and Conditional Compilation

### 1. Update Target Frameworks

Update `FramePilot/FramePilot.csproj` to include iOS and Android targets:

```xml
<TargetFrameworks>net10.0-android;net10.0-ios;net10.0-maccatalyst</TargetFrameworks>
<TargetFrameworks Condition="$([MSBuild]::IsOSPlatform('windows'))">$(TargetFrameworks);net10.0-windows10.0.22621</TargetFrameworks>
```

Add platform versions as needed:

```xml
<SupportedOSPlatformVersion Condition="$([MSBuild]::GetTargetPlatformIdentifier('$(TargetFramework)')) == 'ios'">15.0</SupportedOSPlatformVersion>
<SupportedOSPlatformVersion Condition="$([MSBuild]::GetTargetPlatformIdentifier('$(TargetFramework)')) == 'android'">26.0</SupportedOSPlatformVersion>
```

### 2. Update Handler Registration

Extend `DependencyInjection.UseFramePilotHandlers`:

```csharp
#if WINDOWS
    handlers.AddHandler(typeof(Viewer), typeof(Platforms.Windows.ViewerHandler));
#elif MACCATALYST
    handlers.AddHandler(typeof(Viewer), typeof(Platforms.MacCatalyst.ViewerHandler));
    handlers.AddHandler(typeof(Player), typeof(Platforms.MacCatalyst.PlayerHandler));
#elif IOS
    handlers.AddHandler(typeof(Viewer), typeof(Platforms.iOS.ViewerHandler));
    handlers.AddHandler(typeof(Player), typeof(Platforms.iOS.PlayerHandler));
#elif ANDROID
    handlers.AddHandler(typeof(Viewer), typeof(Platforms.Android.ViewerHandler));
    handlers.AddHandler(typeof(Player), typeof(Platforms.Android.PlayerHandler));
#endif
```

Also decide whether Windows should register a `PlayerHandler`, or whether `Player` remains intentionally unavailable on Windows for now.

### 3. Native Library Loading Placeholder

Keep `NativeMethods` unchanged unless platform-specific library names are needed. Later FFmpeg work can add:

- Android `.so` files under ABI-specific folders.
- iOS static or dynamic native library references.
- MSBuild items for packaging native outputs.

For this plan, add only project comments or placeholders if useful; do not add missing binary references that would break builds.

## Phase 2: iOS Implementation

Because iOS and Mac Catalyst share UIKit, AVFoundation, and CoreGraphics, the fastest path is to reuse most Mac Catalyst code with an iOS-specific folder or a shared Apple implementation.

### 1. Recommended Structure

Option A: duplicate initially for clarity:

- `FramePilot/Platforms/iOS/PlayerHandler.cs`
- `FramePilot/Platforms/iOS/ViewerHandler.cs`
- `FramePilot/Platforms/iOS/Audio/AvAudioEngineOutput.cs`
- `FramePilot/Platforms/iOS/Renderers/UiImageFrameRenderer.cs`
- `FramePilot/Platforms/iOS/Renderers/CoreGraphicsFrameRenderer.cs`
- `FramePilot/Platforms/iOS/Frames/CoreGraphicsGpuFrame.cs`

Option B: refactor shared Apple code:

- `FramePilot/Platforms/Apple/...` for common code.
- Thin `MacCatalyst` and `iOS` wrappers if namespaces or platform-specific APIs diverge.

Start with Option A if schedule is more important than deduplication; refactor after behavior matches Mac Catalyst.

### 2. iOS `PlayerHandler`

Implement native file playback with `AVPlayer` and `AVPlayerLayer`, mirroring Mac Catalyst:

- Host view derives from `UIView`.
- Add `AVPlayerLayer` as a sublayer.
- Map `FilePath`, `Volume`, and `PlaybackRate`.
- Implement `Play`, `Pause`, `TogglePlayPause`, `SeekTo`, and `GetCurrentPosition`.
- Raise `PlayingChanged` via rate observation.
- Raise `PositionChanged` via periodic time observer.
- Dispose time observers, KVO observers, player items, and the player on disconnect.

Validation points:

- Local app bundle resources play correctly.
- App-private file paths play correctly.
- Seeking works before and after playback starts.
- Rotation/aspect-fit behavior is acceptable.

### 3. iOS `ViewerHandler`

Port the Mac Catalyst `ViewerHandler`:

- Use a black `UIView` root.
- Use `UIImageView` with `ScaleAspectFit` for display.
- Reuse the CPU renderer path that turns decoded frames into `UIImage` instances.
- Reuse CoreGraphics renderer for frames identified by `Engine.IsFrameGpu` if the current Mac Catalyst implementation remains valid on iOS.
- Subscribe to `OnVideoOpened`, `OnAudioReady`, `OnPlaybackFrameAdvanced`, and `OnPlaybackStopped`.
- Marshal frame rendering to the MAUI dispatcher before touching UIKit.
- Reset audio output when manual frame setting occurs outside playback.

Validation points:

- First frame renders after opening a video.
- Scrubbing updates the displayed frame.
- Forward and reverse playback advance frames.
- Audio remains synchronized enough for preview use.
- Handler cleanup stops playback and releases image/audio resources.

### 4. iOS Audio Output

Port or share `AvAudioEngineOutput`:

- Confirm `AVAudioEngine`, `AVAudioPlayerNode`, and `AVAudioFormat` calls are available on iOS.
- Ensure audio session category and activation are handled by the app or added to the output class if needed.
- Consider interruption handling later; initial support can reset on app lifecycle changes.

## Phase 3: Android Implementation

Android needs more platform-specific work because the existing implementations use Windows XAML/Direct2D and Apple UIKit/AVFoundation APIs.

### 1. Recommended Structure

Add:

- `FramePilot/Platforms/Android/PlayerHandler.cs`
- `FramePilot/Platforms/Android/ViewerHandler.cs`
- `FramePilot/Platforms/Android/Audio/AudioTrackOutput.cs`
- `FramePilot/Platforms/Android/Renderers/BitmapFrameRenderer.cs`
- Optional later GPU path:
  - `FramePilot/Platforms/Android/Renderers/SurfaceFrameRenderer.cs`
  - `FramePilot/Platforms/Android/Frames/HardwareBufferGpuFrame.cs`

### 2. Android `PlayerHandler`

Implement native file playback with one of these approaches:

#### Recommended Initial Approach: `AndroidX.Media3` / ExoPlayer

Pros:

- Modern, actively maintained playback stack.
- Good file, stream, codec, seek, and playback-rate support.
- Straightforward `PlayerView` hosting.

Cons:

- Adds Android-specific package dependencies.
- Requires project/package setup for AndroidX Media3.

Implementation steps:

1. Add Android-only package references for Media3 if compatible with the selected .NET for Android stack.
2. Create a platform view that hosts a `PlayerView` or a simpler surface-backed view.
3. Create and own an ExoPlayer instance in the handler.
4. Map `FilePath` to a `MediaItem` from a file URI.
5. Map `Volume` and `PlaybackRate` to ExoPlayer properties.
6. Implement commands for play, pause, toggle, seek, and current position.
7. Raise `PlayingChanged` from player state/listener callbacks.
8. Raise `PositionChanged` with a dispatcher-backed periodic timer while playback is active.
9. Release ExoPlayer in `DisconnectHandler`.

#### Fallback Approach: `Android.Media.MediaPlayer`

Pros:

- No extra package dependency.
- Good enough for simple local file playback.

Cons:

- Less flexible lifecycle and playback-rate support.
- More manual surface management.

Use this only if Media3 integration is blocked.

### 3. Android `ViewerHandler`

Implement frame-accurate engine rendering with a CPU-first path:

1. Platform root: `FrameLayout` or similar Android view group.
2. Display view: `ImageView` with `ScaleType.FitCenter` and black background.
3. Renderer: `BitmapFrameRenderer` that converts `VideoEngine` frames into an `Android.Graphics.Bitmap`.
4. Event wiring mirrors Windows and Mac Catalyst:
   - Attach on engine assignment.
   - Initialize renderer on `OnVideoOpened`.
   - Submit audio chunks on `OnAudioReady`.
   - Render frame changes on `OnPlaybackFrameAdvanced`.
   - Stop audio and detach frame callbacks on playback stopped.
5. Always dispatch UI work through the MAUI dispatcher or Android main looper.
6. Dispose/recycle bitmaps and detach event handlers on disconnect.

CPU renderer considerations:

- Prefer BGRA frames if available to avoid repeated YUV conversion in Java/Kotlin/Android APIs.
- Use `Bitmap.Config.Argb8888`.
- Pin/copy frame memory carefully; do not retain pointers after render returns.
- Reuse a bitmap when dimensions do not change to reduce GC pressure.

### 4. Android Audio Output

Implement `AudioTrackOutput` for PCM chunks emitted by `VideoEngine`:

- Use `Android.Media.AudioTrack` in streaming mode.
- Map sample rate and channel count from each `AudioChunk` or initialize lazily from the first chunk.
- Convert channel count to an Android channel mask.
- Use PCM 16-bit if that is what the native engine emits; verify the existing `AudioChunk` contract before coding.
- Reset/flush on seek, pause, and playback-rate changes.
- Release `AudioTrack` on handler disconnect.

### 5. Android GPU Path Later

Start without Android GPU frames. Register `GpuFrameFactory` only for platforms with complete GPU rendering support.

Future GPU options:

- `AHardwareBuffer` plus `ImageReader`/`Surface` interop.
- OpenGL ES texture upload from decoded planes.
- Vulkan or Metal-equivalent abstractions only if cross-platform GPU reuse is planned.

Until then, Android should render CPU frames and `configuration.UseGpu` should either be ignored on Android or fall back to CPU with clear documentation.

## Phase 4: Sample App Updates

1. Update `FramePilot.Player.Sample.csproj` target frameworks to include iOS and Android.
2. Add platform permissions and app settings as needed:
   - Android file/media permissions depending on source location.
   - iOS file access settings only if importing from outside the app sandbox.
3. Verify sample video loading works from app package resources and user-selected files.
4. Add UI status text for unsupported features, especially Android GPU fallback.

## Phase 5: Tests and Validation

### Build Checks

Run target-specific builds where toolchains are available:

```bash
dotnet build samples/FramePilot.Player.Sample.sln -f net10.0-ios
dotnet build samples/FramePilot.Player.Sample.sln -f net10.0-android
dotnet build samples/FramePilot.Player.Sample.sln -f net10.0-maccatalyst
dotnet build samples/FramePilot.Player.Sample.sln -f net10.0-windows10.0.22621
```

### Manual Validation Matrix

| Scenario | iOS Player | iOS Viewer | Android Player | Android Viewer |
| --- | --- | --- | --- | --- |
| Open packaged MP4 | Required | Required | Required | Required |
| Open app-private MP4 | Required | Required | Required | Required |
| First frame display | N/A | Required | N/A | Required |
| Play/pause/toggle | Required | Required | Required | Required |
| Seek by time/frame | Required | Required | Required | Required |
| Playback-rate change | Required | Required | Required | Required |
| Volume change | Required | N/A | Required | N/A |
| Audio after seek | Required | Required | Required | Required |
| Reverse playback | N/A | Required | N/A | Required |
| Handler disconnect cleanup | Required | Required | Required | Required |

### Automated Tests

Add or extend tests where practical:

- Unit tests for frame/time conversions remain platform-neutral.
- Renderer tests can validate pixel conversion without platform UI.
- Handler behavior should be covered by manual device tests or UI tests because the platform APIs require simulators/emulators/devices.

## Risks and Open Questions

- Whether the iOS `Viewer` can fully share Mac Catalyst renderer and audio code without platform-specific adjustments.
- Whether Android Media3 bindings are available and compatible with the current .NET target.
- Android CPU rendering performance may be insufficient for high-resolution playback without GPU upload support.
- Audio synchronization depends on how `VideoEngine` emits chunks and whether playback-rate changes are applied before audio scheduling.
- Native library loading will need platform-specific MSBuild and runtime testing once FFmpeg binaries are introduced.

## Suggested Milestones

1. **Compile targets:** Add iOS/Android target frameworks and handler registration stubs that compile.
2. **iOS native player:** Implement and validate `PlayerHandler` on iOS.
3. **iOS viewer:** Port Mac Catalyst viewer/render/audio path and validate sample playback.
4. **Android native player:** Implement ExoPlayer-based `PlayerHandler`.
5. **Android viewer CPU path:** Implement `ViewerHandler`, `BitmapFrameRenderer`, and `AudioTrackOutput`.
6. **Sample enablement:** Update sample project targets and run device validation.
7. **Native binary integration:** In the separate FFmpeg task, add platform binaries and native packaging.
