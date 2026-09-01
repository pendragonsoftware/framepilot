# Changelog

## 0.10.0

iPhone-recorded MOV support hardened end to end. The following are now
verified by regression tests (`tests/FramePilot.Engine.Tests/IphoneMovCompatibilityTests.cs`,
fixtures generated with the bundled FFmpeg CLI) and guaranteed by the Windows engine:

### What is now guaranteed for iPhone MOVs

- **HEVC 10-bit (yuv420p10le) decodes on both paths.** Software decode and the
  D3D11VA hwaccel path both produce correct frames, and a failed hardware
  initialisation (unsupported GPU, tiny stream, remote session) falls back to
  software decode transparently with identical output.
- **HDR renders tone-mapped, not washed out.** BT.2020 HLG and PQ sources are
  tone-mapped to BT.709 SDR inside the engine's filter graph (zscale + hable
  tone mapping), so both playback frames and poster frames/thumbnails come out
  with correct saturation. Dolby Vision profile 8.4 clips decode via their plain
  HLG base layer; the DV RPU side data is stripped so no green/purple tint can
  be introduced downstream.
- **Display-matrix rotation is honoured everywhere.** Portrait clips (stored
  landscape + 90-degree display matrix) report rotated width/height in
  `VFS_FullVideoInfo_C`, and the decoded pixels are rotated upright in playback
  frames and poster frames alike, matching FFmpeg's own autorotation.
- **Frame-accurate seeks across long GOPs.** Seeking to a mid-GOP frame decodes
  from the preceding keyframe and emits exactly the requested frame - no
  smeared or grey frames while scrubbing. Frame-index estimation now also
  accounts for streams whose first pts is non-zero (edit-list start offsets).
- **Multi-track audio is safe.** Files carrying several audio tracks (stereo
  AAC plus a spatial track) pick the default decodable track; a track that
  fails to open no longer disables audio for the whole file - the engine falls
  back to the next audio stream.

### Fixes

- `HwAccelManager::DownloadIfHW` no longer frees the frame buffers it hands out
  (use-after-free on every hardware-decoded frame) and now preserves frame
  properties (pts, colorimetry, HDR side data) across the GPU download - losing
  `color_trc` silently disabled tone mapping on the hwaccel path.
- The hardware pixel format chooser picks the format matching the created
  device (e.g. `d3d11` for a D3D11VA device) instead of the first hardware
  format offered (`d3d11va_vld`), which always failed initialisation and cost a
  retry round-trip; D3D11VA is preferred when several device types exist.
- The filter graph is rebuilt from the actual decoded frame's properties
  (format, dimensions, colorimetry) instead of the open-time codec parameters,
  so hardware-downloaded NV12/P010 frames and mid-stream format changes
  negotiate correctly. Source colorspace/range are declared on the buffersrc
  link so auto-inserted conversions keep colorimetry intact.
- Keyframe scanning no longer risks an infinite loop on demuxer read errors,
  and decode-worker failures are logged through the engine log callback instead
  of being swallowed silently.

The native interop surface (exported `vfs_*` functions and structs) is
unchanged and remains backward compatible.

## 0.9.1

- Allow concurrent video engines.
- Fetch Git LFS objects during workflow checkout.
