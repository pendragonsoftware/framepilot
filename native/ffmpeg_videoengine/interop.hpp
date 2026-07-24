#pragma once
#include "engine.hpp"
#include "logger.hpp"

#ifdef _WIN32
#define VFS_API extern "C" __declspec(dllexport)
#else
#define VFS_API extern "C" __attribute__((visibility("default")))
#endif

#pragma pack(push, 8)

struct VFS_VideoInfo_C {
    int32_t  width;
    int32_t  height;
    int32_t  stride;
    uint64_t key_frame_count;
};

struct VFS_OpenOptions_C {
    int32_t use_hwaccel;
    int32_t prefer_gpu_resident_frames;
    int32_t require_cpu_readable_frames;
    int32_t enable_audio;
};

struct VFS_FullVideoInfo_C {
    int32_t  width;
    int32_t  height;
    int32_t  stride;

    int32_t  rotation_deg;
    double   fps;
    int32_t  frame_count;
    int32_t  timebase_num;
    int32_t  timebase_den;

    int64_t  duration_ms;
    int64_t  creation_time_unix_ms;

    int32_t  location_valid;        // 0 or 1
    double   location_longitude;
    double   location_latitude;
    double   location_altitude;

    char     device_make[128];      // UTF-8, null-terminated or empty
    char     device_model[128];     // UTF-8, null-terminated or empty

    uint64_t key_frame_count;

    int32_t  has_audio;             // 0 or 1
    int32_t  audio_sample_rate;
    int32_t  audio_channels;
    int32_t  audio_timebase_num;
    int32_t  audio_timebase_den;
};

#pragma pack(pop)

static_assert(sizeof(VFS_OpenOptions_C) == 16, "VFS_OpenOptions_C size mismatch");
static_assert(sizeof(VFS_VideoInfo_C) == 24, "VFS_VideoInfo_C size mismatch");
static_assert(sizeof(VFS_FullVideoInfo_C) == 376, "VFS_FullVideoInfo_C size mismatch");

static_assert(offsetof(VFS_FullVideoInfo_C, location_valid) == 56, "offset mismatch");
static_assert(offsetof(VFS_FullVideoInfo_C, location_longitude) == 64, "offset mismatch");
static_assert(offsetof(VFS_FullVideoInfo_C, device_make) == 88, "offset mismatch");
static_assert(offsetof(VFS_FullVideoInfo_C, key_frame_count) == 344, "offset mismatch");
static_assert(offsetof(VFS_FullVideoInfo_C, has_audio) == 352, "offset mismatch");
static_assert(offsetof(VFS_FullVideoInfo_C, audio_timebase_den) == 368, "offset mismatch");

// Opaque handle is just the pointer value
typedef void* VFS_Handle;
typedef void* VFS_GpuFrameHandle;

VFS_API VFS_Handle vfs_create(EngineFrameReadyCb frameCb, EngineAudioReadyCb audioCb);
VFS_API VFS_Handle vfs_create_with_gpu_callback(EngineFrameReadyCb frameCb, EngineAudioReadyCb audioCb, EngineGpuFrameReadyCb gpuFrameCb);
VFS_API void       vfs_destroy(VFS_Handle h);

// Open (full)
VFS_API int vfs_open(VFS_Handle h, const char* path, int pixelFormat, int useHwAccel,
    int enableAudio, /*out*/ VFS_FullVideoInfo_C* outInfo);
VFS_API int vfs_open_with_options(VFS_Handle h, const char* path, int pixelFormat, const VFS_OpenOptions_C* options, /*out*/ VFS_FullVideoInfo_C* outInfo);

VFS_API int vfs_get_keyframes(VFS_Handle h, int64_t* pts_out, int32_t* frame_out);

// Open fast (no metadata return)
VFS_API int vfs_open_fast(VFS_Handle h, const char* path, int pixelFormat, int useHwAccel,
    int enableAudio, /*out*/ VFS_VideoInfo_C* outInfo);
VFS_API int vfs_open_fast_with_options(VFS_Handle h, const char* path, int pixelFormat, const VFS_OpenOptions_C* options, /*out*/ VFS_VideoInfo_C* outInfo);

// Close
VFS_API void vfs_close(VFS_Handle h);
VFS_API void vfs_cancel_requests(VFS_Handle h);

VFS_API void vfs_request_frames(VFS_Handle h, int32_t startFrame, int32_t count);

VFS_API void vfs_request_keyframes_set(
    VFS_Handle h,
    const int32_t* frameIndices,
    int32_t frameCount);

VFS_API void vfs_request_frame_set(
    VFS_Handle h,
    const int32_t* frameIndices,
    int32_t frameCount);


VFS_API void vfs_request_audio_range(VFS_Handle h, int32_t startFrame, int32_t count);

VFS_API void vfs_set_playback_rate(VFS_Handle h, double playbackRate);
VFS_API void vfs_release_gpu_frame(VFS_GpuFrameHandle frameHandle);


VFS_API const char* vfs_get_last_error();
VFS_API void        vfs_clear_last_error();

VFS_API void vfs_set_log_callback(LogCallback cb)
{
    Logger::Instance().SetLogCallback(cb);
}
