#pragma once
#include <atomic>
#include <condition_variable>
#include <cstdint>
#include <deque>
#include <memory>
#include <mutex>
#include <optional>
#include <string>
#include <thread>
#include <vector>
#include "filtergraph.hpp"
#include "keyframes.hpp"
#include "decodeplan.hpp"
#include "metadata.hpp"
#include "hwaccel.hpp"

extern "C" {
#include <libavformat/avformat.h>
#include <libavcodec/avcodec.h>
}

struct SwrContext; // fwd decl; real header only needed in engine.cpp

struct VFS_VideoInfo {
    std::string path;
    int32_t width{};
    int32_t height{};
    int32_t stride{};
    int32_t rotation_deg{};
    double fps{};
    int32_t frame_count{};
    int32_t timebase_num{};
    int32_t timebase_den{};
    // First video pts (stream time_base units); non-zero when the container has
    // an edit-list/start offset. Frame index estimates are relative to this.
    int64_t start_time_pts{};
    int64_t duration_ms{};
    size_t key_frame_count{};

    int64_t creation_time_unix_ms{ -1 };
    int32_t location_valid;
    double location_longitude;
    double location_latitude;
    double location_altitude;
    std::string device_make;
    std::string device_model;

    // Audio (optional - many sources are video-only, in which case has_audio is false
    // and the remaining audio_* fields are left zeroed).
    bool has_audio{ false };
    int32_t audio_sample_rate{};
    int32_t audio_channels{};
    int32_t audio_timebase_num{};
    int32_t audio_timebase_den{};
};

// Callback: engineHandle, frameIndex, fmt, w, h, stride, planes...
using EngineFrameReadyCb = void(*)(void* engineHandle,
    int32_t frameIndex,
    int32_t pixelFormat,
    int32_t width,
    int32_t height,
    int32_t stride,
    uint8_t* plane0, int32_t plane0Size,
    uint8_t* plane1, int32_t plane1Size,
    uint8_t* plane2, int32_t plane2Size);

// Callback: engineHandle, frameIndex, sampleRate, channels, interleaved S16 PCM, pcmSize.
// Delivers the audio belonging to a single video frame's presentation window (see
// RequestAudioRange). pcm/pcmSize may be 0-length if that frame had no audio (e.g. trailing
// frame past the last decoded audio sample).
using EngineAudioReadyCb = void(*)(void* engineHandle,
    int32_t frameIndex,
    int32_t sampleRate,
    int32_t channels,
    uint8_t* pcm, int32_t pcmSize);

// Prototype GPU-resident callback. nativeFrameHandle is an owned AVFrame reference;
// release it with vfs_release_gpu_frame when the managed renderer/cache is done.
using EngineGpuFrameReadyCb = void(*)(void* engineHandle,
    int32_t frameIndex,
    int32_t pixelFormat,
    int32_t width,
    int32_t height,
    void* nativeFrameHandle,
    void* textureHandle,
    int32_t textureArrayIndex);

struct EngineOpenOptions {
    bool use_hwaccel = false;
    bool prefer_gpu_resident_frames = false;
    bool require_cpu_readable_frames = true;
    bool enable_audio = true;
};

enum class NextPacketResult { SUCCESS, CONTINUE, BREAK };

class Engine {
public:
    Engine(EngineFrameReadyCb frameCb, EngineAudioReadyCb audioCb, EngineGpuFrameReadyCb gpuFrameCb = nullptr);
    ~Engine();

    VFS_VideoInfo Open(const std::string& path, PixelFormat fmt, bool use_hwaccel, bool enable_audio = true);
    VFS_VideoInfo OpenFast(const std::string& path, PixelFormat fmt, bool use_hwaccel, bool enable_audio = true);
    VFS_VideoInfo OpenWithOptions(const std::string& path, PixelFormat fmt, const EngineOpenOptions& options);
    VFS_VideoInfo OpenFastWithOptions(const std::string& path, PixelFormat fmt, const EngineOpenOptions& options);
    void Close();
    int64_t CountFramesExact();

    size_t GetKeyframeCount();
    void   GetKeyframes(int64_t* pts_out, int32_t* frame_out);

    void RequestFrameRange(int32_t startFrame, int32_t count);
    void RequestKeyFrames(const int32_t* frameIndices, int32_t frameCount);
    void RequestSpecificFrames(const int32_t* frameIndices, int32_t frameCount);
    void RequestAudioRange(int32_t startFrame, int32_t count);
    void SetPlaybackRate(double playbackRate);
    void CancelPendingRequests();
private:
    // ---------------- Worker thread + request queue ----------------
    enum class RequestKind { Range, KeyFrames, SpecificFrames, AudioRange };
    struct Request {
        RequestKind kind = RequestKind::Range;
        // For Range
        int32_t startFrame = 0;
        int32_t count = 0;
        // For KeyFrames / SpecificFrames
        std::vector<int32_t> frames;
        // Cooperative cancel for this request
        std::shared_ptr<std::atomic_bool> cancel;
    };

    void StartWorkerIfNeeded();
    void StopWorkerJoin(); // used by Close()
    void WorkerLoop();

    void EnqueueAndSignal(Request&& r);

    void DecodePlan(DecodePlanSpec& plan,
        const std::shared_ptr<std::atomic_bool>& cancelToken,
        int32_t fallbackStartFrame);

    void DispatchPacked(int32_t frameIndex, PackedFrame& pf);
    bool DispatchGpuResidentFrameIfPossible(int32_t frameIndex, int64_t pts);

    void PerformSeekToPts(int32_t frame_index, int64_t pts, KeyFrameBookends bookends, bool exact);
    NextPacketResult NextPacket();

    bool TryOpenAudioStream(int stream_index);
    void DecodeAudioRange(int32_t startFrame, int32_t count, const std::shared_ptr<std::atomic_bool>& cancelToken);
    void DispatchAudio(int32_t frameIndex, const uint8_t* pcm, int32_t pcmSize);
    std::vector<uint8_t> ApplyAudioPlaybackRate(const uint8_t* pcm, int32_t pcmSize) const;

private:
    // ---------------- FFmpeg state & metadata ----------------
    AVFormatContext* fmt_ctx_ = nullptr;
    AVCodecContext* dec_ctx_ = nullptr;
    AVStream* vstream_ = nullptr;
    int              vstream_idx_ = -1;

    AVFrame* frame_ = nullptr;
    AVPacket* pkt_ = nullptr;

    // ---------------- Audio decode state (optional; astream_idx_ == -1 if no audio track) ----
    AVStream* astream_ = nullptr;
    AVCodecContext* adec_ctx_ = nullptr;
    SwrContext* swr_ctx_ = nullptr;
    AVFrame* aframe_ = nullptr;
    int              astream_idx_ = -1;
    double           playback_rate_ = 1.0;

    Filtergraph      filter_graph_;
    Keyframes        keyframes_;
    VFS_VideoInfo    info_{};

    std::string      path_;
    PixelFormat      out_fmt_ = PixelFormat::BGRA;
    EngineOpenOptions open_options_{};
    bool             use_hwaccel_ = false;

    int              rotation_deg_ = 0;
    int              rotated_w_ = 0;
    int              rotated_h_ = 0;

    HwAccelManager hwaccel_;

    // The currently running cancel token (owned by worker, but we modify it when enqueueing)
    std::shared_ptr<std::atomic_bool> current_cancel_token_;
    std::mutex q_mtx_;
    std::condition_variable q_cv_;
    std::deque<Request> queue_;
    std::thread worker_;
    bool shutting_down_ = false;

    EngineFrameReadyCb frame_cb_ = nullptr;
    EngineAudioReadyCb audio_cb_ = nullptr;
    EngineGpuFrameReadyCb gpu_frame_cb_ = nullptr;
};
