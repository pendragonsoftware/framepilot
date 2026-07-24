# FFmpeg video engine GPU/CPU pathway review

## Current scrub pipeline

The current native engine already has a hardware-decode switch, but frame scrubbing still ends as a CPU-readable frame. The flow is:

1. `OpenFast` opens FFmpeg, chooses a decoder, optionally probes a hardware device, attaches it to the decoder, then builds a filter graph for rotation and output pixel format.
2. Each scrub request replaces older queued work, seeks to the nearest keyframe, decodes forward, and emits only frames selected by the decode plan.
3. If hardware decode produced a hardware frame, the engine immediately downloads it with `av_hwframe_transfer_data`.
4. The filter graph converts/rotates into BGRA, YUV420P, or NV12.
5. The frame is copied into newly allocated native planes and passed through the callback.
6. Managed code wraps those native planes as CPU-owned frames, or uploads them again into Win2D/CoreGraphics GPU textures when GPU frame rendering is enabled.

That means today there are three separate modes hidden behind two flags:

| Mode | Decode | Convert/rotate | C# frame/display | Best case |
| --- | --- | --- | --- | --- |
| CPU frames, no HW decode | CPU | CPU filter graph | CPU cached frame | Lowest overhead for thumbnails/tests, but CPU-bound at HD/4K. |
| CPU frames, HW decode | GPU decode, then GPU-to-CPU download | CPU filter graph | CPU cached frame | Can help expensive codecs, but the download and CPU conversion often erase much of the gain during random scrubbing. |
| GPU frames, current implementation | Optional HW decode, then GPU-to-CPU download | CPU filter graph | CPU-to-GPU upload in `GpuFrameFactory` | Useful because YUV shader conversion is deferred to render, but still not a zero-copy decode-to-display path. |

## Expected gain ranges

These ranges are estimates for scrub/display workloads and should be validated with trace markers around seek, decode, download, filter, pack, callback, upload, and draw. Actual results depend heavily on codec, GOP size, resolution, device, driver, and requested output format.

| Candidate pathway | Expected gain | Why |
| --- | ---: | --- |
| Keep CPU decode, output NV12/YUV420P instead of BGRA, render YUV on GPU | 1.2x-2x lower CPU time and about 2.7x less callback/cache bandwidth than BGRA | Avoids CPU YUV-to-BGRA conversion and reduces bytes copied from 4 bytes/pixel to about 1.5 bytes/pixel. This is the lowest-risk near-term path because existing managed GPU frame classes already support planar/interleaved YUV. |
| Tune CPU decoder threading adaptively | 1.1x-1.8x for forward range decode; smaller for single-frame random seeks | The engine forces one slice-threaded decoder thread. Multi-threading can improve range population but may add latency/reference pressure for exact single-frame seeks. Make it configurable and benchmark per request type. |
| Hardware decode but still download to CPU | 0.8x-1.5x | Helps when decode dominates, especially HEVC/4K, but can be slower for short seek bursts because `av_hwframe_transfer_data`, software filtering, and callback copies remain on the critical path. |
| Hardware decode plus hardware scaling/color/rotation, then download final NV12/BGRA only if needed | 1.2x-2x | Reduces CPU filter cost. Still pays GPU-to-CPU transfer if managed interop needs pointers. Useful intermediate step. |
| True GPU-resident decode-to-render path with D3D11VA/DXVA2/VideoToolbox surfaces shared into the renderer | 2x-5x CPU reduction; best battery/thermal result | Removes the worst copies: HW frame download, native plane allocation/copy, managed wrapping copy/upload. Biggest architecture change because C# must receive a texture/surface handle plus lifetime synchronization instead of raw pointers. |
| Predecode/cache keyframe windows using GPU-resident NV12 textures | Large perceived scrub gain; latency can drop from GOP-decode time to cache lookup | User-visible improvement is dominated by cache hit rate. Memory pressure and eviction policy become the main constraints. |

## Recommendations

1. **Measure first with stage timings.** Add native timestamps for seek, packet decode, hardware download, filter graph, pack, callback, and managed upload/render. Without this, hardware acceleration can look enabled while still spending most time in GPU-to-CPU download and CPU copies.
2. **Make NV12 the preferred output for GPU display.** For Windows and MacCatalyst display paths, NV12 is the most practical interchange format. It halves bandwidth versus BGRA and maps naturally to common video hardware outputs.
3. **Avoid hardware decode when the next step is CPU scrubbing only.** If the caller needs CPU pixels, thumbnails, or tests, use software decode unless benchmarks prove the codec/resolution benefits from HW decode after transfer overhead.
4. **Split the current `useGpu` meaning.** Keep separate flags for hardware decode, GPU-resident frame cache/rendering, and CPU-readable frame requests. The current managed constructor separates hardware acceleration and GPU frames, but native interop exposes only `useHwAccel`, so future APIs should make the destination explicit.
5. **Prototype a Windows D3D11 path first.** Use FFmpeg D3D11VA frames, keep `AVFrame`/`ID3D11Texture2D` GPU-resident, and pass a shared texture handle/index or owned native frame handle to C#. Render NV12 using the existing shader model instead of creating Win2D bitmaps from CPU bytes.
6. **Keep a CPU fallback path.** CPU output is still required for tests, export, non-GPU platforms, and formats unsupported by hardware decoders.

## Implementation roadmap

### Phase 0: benchmarking hooks

Add low-overhead counters around the existing pipeline and expose aggregate frame timings through a debug API/log event. Use this to compare BGRA vs YUV420P vs NV12, hardware decode on/off, and cache hit/miss patterns.

### Phase 1: optimize the existing CPU-readable pipeline

- Default GPU-rendering configurations to NV12 where supported.
- Avoid BGRA unless the consumer explicitly needs CPU BGRA.
- Consider pooled native plane buffers to reduce per-frame `av_malloc`/copy churn.
- Make decoder thread count configurable by workload: low-latency exact seek versus range predecode.

### Phase 2: hardware filter/download prototype

For hardware-decoded frames, try FFmpeg hardware filters or platform APIs for rotate/scale/format before downloading. This keeps the public callback unchanged while testing whether CPU filter graph work is a bottleneck.

### Phase 3: GPU-resident interop

Introduce a second callback/API that passes an opaque native frame/texture handle rather than CPU planes. The managed frame object owns/references that handle and releases it back to native code. This is the pathway most likely to deliver multi-x CPU savings.

## Main risks

- Hardware decode is not universally faster for random single-frame scrubs because seek/decode bursts are short and transfers are expensive.
- Zero-copy APIs are platform-specific: D3D11VA/DXVA2 on Windows, VideoToolbox/CoreVideo on Apple platforms, MediaCodec/AHardwareBuffer on Android.
- Rotation/filtering may force copies unless handled by the renderer shader or hardware filter graph.
- GPU caches need explicit memory budgets and deterministic release because decoded 4K NV12 frames are still about 12 MB each.
