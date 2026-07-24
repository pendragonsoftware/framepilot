#pragma once
#include <string>
#include <atomic>
#include <mutex>
#include <functional>

// FFmpeg forward decls
extern "C" {
#include <libavformat/avformat.h>
#include <libavfilter/buffersrc.h>
#include <libavfilter/buffersink.h>
}

enum class PixelFormat : int32_t { BGRA = 0, YUV420P = 1, NV12 = 2 };

// Frame payload (to marshal to C#)
struct PackedFrame {
    int32_t  frame_index{};
    int64_t  pts{};
    PixelFormat fmt{ PixelFormat::BGRA };

    int32_t  width{};
    int32_t  height{};
    int32_t  stride{};

    uint8_t* plane0; int32_t plane0Size;
    uint8_t* plane1; int32_t plane1Size;
    uint8_t* plane2; int32_t plane2Size;
};

struct FilterConfig {
    int src_w = 0, src_h = 0;
    AVPixelFormat src_fmt = AV_PIX_FMT_NONE;
    int out_fmt = 0;
    int rotation_deg = 0;
};

class Filtergraph {
public:
    Filtergraph();
    ~Filtergraph();

    void BuildIfNeeded(AVStream* vstream, int src_w, int src_h, AVPixelFormat src_fmt, PixelFormat out_fmt, int rotation_deg);
    void Destroy();
    AVFrame* ApplyRotationIfNeeded(AVFrame* frame);
    PackedFrame RenderToPackedFrameFreeFilterFrame(AVFrame* filt, int32_t frame_index, int64_t pts, PixelFormat format);
private:
    void PackBGRA(AVFrame* frame, PackedFrame& out);
    void PackYUV420P(AVFrame* frame, PackedFrame& out);
    void PackNV12(AVFrame* frame, PackedFrame& out);
    std::string make_filter_descr(AVPixelFormat src_fmt, PixelFormat out_fmt, int rotation_deg) const;
private:
    // Filters (cached)
    AVFilterGraph* filter_graph_{};
    AVFilterContext* buffersrc_ctx_{};
    AVFilterContext* buffersink_ctx_{};

    std::mutex mtx_;
    FilterConfig current_;
};