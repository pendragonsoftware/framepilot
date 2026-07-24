#include "interop.hpp"
#include <new>
#include <cstring>
#include <exception>
#include <typeinfo>
#include <sstream>
extern "C" {
#include <libavutil/frame.h>
}

namespace {
thread_local std::string g_last_error;

void clear_last_error_internal()
{
    g_last_error.clear();
}

std::string build_error_message(const char* api, const char* file, int line, const std::exception& ex)
{
    std::ostringstream oss;
    oss << api << " failed at " << file << ':' << line << " with " << typeid(ex).name() << ": " << ex.what();
    return oss.str();
}

std::string build_unknown_error_message(const char* api, const char* file, int line)
{
    std::ostringstream oss;
    oss << api << " failed at " << file << ':' << line << " with unknown native exception";
    return oss.str();
}

void set_last_error_internal(std::string&& message)
{
    g_last_error = std::move(message);
    Logger::Instance().LogMessage(g_last_error);
}

#define VFS_CAPTURE_STD_EXCEPTION(api_name, ex) set_last_error_internal(build_error_message(api_name, __FILE__, __LINE__, ex))
#define VFS_CAPTURE_UNKNOWN_EXCEPTION(api_name) set_last_error_internal(build_unknown_error_message(api_name, __FILE__, __LINE__))
}

inline uint32_t utf8_copy_trunc(char* dst, size_t dst_cap, const std::string& s) {
    if (!dst || dst_cap == 0) return 0;

    if (s.empty()) {
        dst[0] = '\0';
        return 0;
    }

    const size_t max_copy = dst_cap - 1; // reserve for NUL
    size_t n = s.size();
    uint32_t truncated = 0;

    if (n > max_copy) {
        n = max_copy;
        truncated = 1;
    }

    std::memcpy(dst, s.data(), n);
    dst[n] = '\0';
    return truncated; // 1 if truncated, else 0
}

static EngineOpenOptions to_engine_options(const VFS_OpenOptions_C* src) {
    EngineOpenOptions options{};
    if (!src) return options;
    options.use_hwaccel = src->use_hwaccel != 0;
    options.prefer_gpu_resident_frames = src->prefer_gpu_resident_frames != 0;
    options.require_cpu_readable_frames = src->require_cpu_readable_frames != 0;
    options.enable_audio = src->enable_audio != 0;
    return options;
}

static void fill_info_pod_fast(const VFS_VideoInfo& src, VFS_VideoInfo_C* out_) {
    if (!out_) return;
    VFS_VideoInfo_C dst{};
    dst.width = src.width;
    dst.height = src.height;
    dst.stride = src.stride;
    dst.key_frame_count = static_cast<uint64_t>(src.key_frame_count);
    *out_ = dst;
}

static void fill_info_pod(const VFS_VideoInfo& src, VFS_FullVideoInfo_C* out_) {
    if (!out_) return;
    VFS_FullVideoInfo_C dst{};

    dst.width = src.width;
    dst.height = src.height;
    dst.stride = src.stride;

    dst.rotation_deg = src.rotation_deg;
    dst.fps = src.fps;
    dst.frame_count = src.frame_count;
    dst.timebase_num = src.timebase_num;
    dst.timebase_den = src.timebase_den;

    dst.duration_ms = src.duration_ms;
    dst.creation_time_unix_ms = src.creation_time_unix_ms;

    dst.location_valid = src.location_valid ? 1 : 0;
    dst.location_longitude = src.location_longitude;
    dst.location_latitude = src.location_latitude;
    dst.location_altitude = src.location_altitude;

    utf8_copy_trunc(dst.device_make, sizeof(dst.device_make), src.device_make);
    utf8_copy_trunc(dst.device_model, sizeof(dst.device_model), src.device_model);

    dst.key_frame_count = static_cast<uint64_t>(src.key_frame_count);

    dst.has_audio = src.has_audio ? 1 : 0;
    dst.audio_sample_rate = src.audio_sample_rate;
    dst.audio_channels = src.audio_channels;
    dst.audio_timebase_num = src.audio_timebase_num;
    dst.audio_timebase_den = src.audio_timebase_den;

    *out_ = dst;
}

VFS_Handle vfs_create(EngineFrameReadyCb frameCb, EngineAudioReadyCb audioCb) {
    clear_last_error_internal();
    try {
        Engine* eng = new Engine(frameCb, audioCb);
        return eng;
    }
    catch (const std::exception& ex) {
        VFS_CAPTURE_STD_EXCEPTION("vfs_create", ex);
        return nullptr;
    }
    catch (...) {
        VFS_CAPTURE_UNKNOWN_EXCEPTION("vfs_create");
        return nullptr;
    }
}

VFS_Handle vfs_create_with_gpu_callback(EngineFrameReadyCb frameCb, EngineAudioReadyCb audioCb, EngineGpuFrameReadyCb gpuFrameCb) {
    clear_last_error_internal();
    try {
        Engine* eng = new Engine(frameCb, audioCb, gpuFrameCb);
        return eng;
    }
    catch (const std::exception& ex) {
        VFS_CAPTURE_STD_EXCEPTION("vfs_create_with_gpu_callback", ex);
        return nullptr;
    }
    catch (...) {
        VFS_CAPTURE_UNKNOWN_EXCEPTION("vfs_create_with_gpu_callback");
        return nullptr;
    }
}

void vfs_destroy(VFS_Handle h) {
    clear_last_error_internal();
    if (!h) return;

    try {
        delete static_cast<Engine*>(h);
    }
    catch (const std::exception& ex) {
        VFS_CAPTURE_STD_EXCEPTION("vfs_destroy", ex);
    }
    catch (...) {
        VFS_CAPTURE_UNKNOWN_EXCEPTION("vfs_destroy");
    }
}

int vfs_open(VFS_Handle h, const char* path, int pixelFormat, int useHwAccel, int enableAudio, VFS_FullVideoInfo_C* outInfo) {
    clear_last_error_internal();
    if (!h || !path || !outInfo) {
        set_last_error_internal("vfs_open invalid argument: handle/path/outInfo must be non-null");
        return -1;
    }

    auto eng = static_cast<Engine*>(h);
    try {
        auto info = eng->Open(path, (PixelFormat)pixelFormat, useHwAccel != 0, enableAudio != 0);
        fill_info_pod(info, outInfo);
        return 0;
    }
    catch (const std::exception& ex) {
        VFS_CAPTURE_STD_EXCEPTION("vfs_open", ex);
        return -2;
    }
    catch (...) {
        VFS_CAPTURE_UNKNOWN_EXCEPTION("vfs_open");
        return -2;
    }
}


int vfs_open_with_options(VFS_Handle h, const char* path, int pixelFormat, const VFS_OpenOptions_C* options, VFS_FullVideoInfo_C* outInfo) {
    clear_last_error_internal();
    if (!h || !path || !options || !outInfo) {
        set_last_error_internal("vfs_open_with_options invalid argument: handle/path/options/outInfo must be non-null");
        return -1;
    }

    auto eng = static_cast<Engine*>(h);
    try {
        auto info = eng->OpenWithOptions(path, (PixelFormat)pixelFormat, to_engine_options(options));
        fill_info_pod(info, outInfo);
        return 0;
    }
    catch (const std::exception& ex) {
        VFS_CAPTURE_STD_EXCEPTION("vfs_open_with_options", ex);
        return -2;
    }
    catch (...) {
        VFS_CAPTURE_UNKNOWN_EXCEPTION("vfs_open_with_options");
        return -2;
    }
}

int vfs_get_keyframes(VFS_Handle h, int64_t* pts_out, int32_t* frame_out)
{
    clear_last_error_internal();
    if (!h || !pts_out || !frame_out) {
        set_last_error_internal("vfs_get_keyframes invalid argument: handle/pts_out/frame_out must be non-null");
        return -1;
    }

    auto eng = static_cast<Engine*>(h);
    try {
        eng->GetKeyframes(pts_out, frame_out);
        return 0;
    }
    catch (const std::exception& ex) {
        VFS_CAPTURE_STD_EXCEPTION("vfs_get_keyframes", ex);
        return -2;
    }
    catch (...) {
        VFS_CAPTURE_UNKNOWN_EXCEPTION("vfs_get_keyframes");
        return -2;
    }
}

int vfs_open_fast(VFS_Handle h, const char* path, int pixelFormat, int useHwAccel, int enableAudio, VFS_VideoInfo_C* outInfo) {
    clear_last_error_internal();
    if (!h || !path || !outInfo) {
        set_last_error_internal("vfs_open_fast invalid argument: handle/path/outInfo must be non-null");
        return -1;
    }

    auto eng = static_cast<Engine*>(h);
    try {
        auto info = eng->OpenFast(path, (PixelFormat)pixelFormat, useHwAccel != 0, enableAudio != 0);
        fill_info_pod_fast(info, outInfo);
        return 0;
    }
    catch (const std::exception& ex) {
        VFS_CAPTURE_STD_EXCEPTION("vfs_open_fast", ex);
        return -2;
    }
    catch (...) {
        VFS_CAPTURE_UNKNOWN_EXCEPTION("vfs_open_fast");
        return -2;
    }
}


int vfs_open_fast_with_options(VFS_Handle h, const char* path, int pixelFormat, const VFS_OpenOptions_C* options, VFS_VideoInfo_C* outInfo) {
    clear_last_error_internal();
    if (!h || !path || !options || !outInfo) {
        set_last_error_internal("vfs_open_fast_with_options invalid argument: handle/path/options/outInfo must be non-null");
        return -1;
    }

    auto eng = static_cast<Engine*>(h);
    try {
        auto info = eng->OpenFastWithOptions(path, (PixelFormat)pixelFormat, to_engine_options(options));
        fill_info_pod_fast(info, outInfo);
        return 0;
    }
    catch (const std::exception& ex) {
        VFS_CAPTURE_STD_EXCEPTION("vfs_open_fast_with_options", ex);
        return -2;
    }
    catch (...) {
        VFS_CAPTURE_UNKNOWN_EXCEPTION("vfs_open_fast_with_options");
        return -2;
    }
}

void vfs_release_gpu_frame(VFS_GpuFrameHandle frameHandle) {
    clear_last_error_internal();
    AVFrame* frame = static_cast<AVFrame*>(frameHandle);
    if (frame) {
        av_frame_free(&frame);
    }
}

void vfs_close(VFS_Handle h) {
    clear_last_error_internal();
    auto eng = static_cast<Engine*>(h);
    if (!eng) return;

    try {
        eng->Close();
    }
    catch (const std::exception& ex) {
        VFS_CAPTURE_STD_EXCEPTION("vfs_close", ex);
    }
    catch (...) {
        VFS_CAPTURE_UNKNOWN_EXCEPTION("vfs_close");
    }
}

void vfs_cancel_requests(VFS_Handle h)
{
    clear_last_error_internal();
    auto eng = static_cast<Engine*>(h);
    if (!eng) return;

    try {
        eng->CancelPendingRequests();
    }
    catch (const std::exception& ex) {
        VFS_CAPTURE_STD_EXCEPTION("vfs_cancel_requests", ex);
    }
    catch (...) {
        VFS_CAPTURE_UNKNOWN_EXCEPTION("vfs_cancel_requests");
    }
}

void vfs_request_frames(VFS_Handle h, int32_t startFrame, int32_t count)
{
    clear_last_error_internal();
    if (!h) return;

    auto eng = static_cast<Engine*>(h);
    try {
        eng->RequestFrameRange(startFrame, count);
    }
    catch (const std::exception& ex) {
        VFS_CAPTURE_STD_EXCEPTION("vfs_request_frames", ex);
    }
    catch (...) {
        VFS_CAPTURE_UNKNOWN_EXCEPTION("vfs_request_frames");
    }
}

void vfs_request_keyframes_set(
    VFS_Handle h,
    const int32_t* frameIndices,
    int32_t frameCount)
{
    clear_last_error_internal();
    if (!h) return;

    auto eng = static_cast<Engine*>(h);
    try {
        eng->RequestKeyFrames(frameIndices, frameCount);
    }
    catch (const std::exception& ex) {
        VFS_CAPTURE_STD_EXCEPTION("vfs_request_keyframes_set", ex);
    }
    catch (...) {
        VFS_CAPTURE_UNKNOWN_EXCEPTION("vfs_request_keyframes_set");
    }
}

void vfs_request_frame_set(
    VFS_Handle h,
    const int32_t* frameIndices,
    int32_t frameCount)
{
    clear_last_error_internal();
    if (!h) return;

    auto eng = static_cast<Engine*>(h);
    try {
        eng->RequestSpecificFrames(frameIndices, frameCount);
    }
    catch (const std::exception& ex) {
        VFS_CAPTURE_STD_EXCEPTION("vfs_request_frame_set", ex);
    }
    catch (...) {
        VFS_CAPTURE_UNKNOWN_EXCEPTION("vfs_request_frame_set");
    }
}

void vfs_request_audio_range(VFS_Handle h, int32_t startFrame, int32_t count)
{
    clear_last_error_internal();
    if (!h) return;

    auto eng = static_cast<Engine*>(h);
    try {
        eng->RequestAudioRange(startFrame, count);
    }
    catch (const std::exception& ex) {
        VFS_CAPTURE_STD_EXCEPTION("vfs_request_audio_range", ex);
    }
    catch (...) {
        VFS_CAPTURE_UNKNOWN_EXCEPTION("vfs_request_audio_range");
    }
}

void vfs_set_playback_rate(VFS_Handle h, double playbackRate)
{
    clear_last_error_internal();
    if (!h) return;

    auto eng = static_cast<Engine*>(h);
    try {
        eng->SetPlaybackRate(playbackRate);
    }
    catch (const std::exception& ex) {
        VFS_CAPTURE_STD_EXCEPTION("vfs_set_playback_rate", ex);
    }
    catch (...) {
        VFS_CAPTURE_UNKNOWN_EXCEPTION("vfs_set_playback_rate");
    }
}

const char* vfs_get_last_error()
{
    return g_last_error.empty() ? nullptr : g_last_error.c_str();
}

void vfs_clear_last_error()
{
    clear_last_error_internal();
}
