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
    // Colorimetry of the source (AVColorTransferCharacteristic etc. as ints).
    // HDR sources (PQ/HLG) get a tone-mapping chain inserted into the graph.
    // Note AVCOL_SPC_RGB is 0, so "not set" must be the UNSPECIFIED values.
    int color_trc = AVCOL_TRC_UNSPECIFIED;
    int color_primaries = AVCOL_PRI_UNSPECIFIED;
    int colorspace = AVCOL_SPC_UNSPECIFIED;
    int color_range = AVCOL_RANGE_UNSPECIFIED;
};

class Filtergraph {
public:
    Filtergraph();
    ~Filtergraph();

    void BuildIfNeeded(AVStream* vstream, int src_w, int src_h, AVPixelFormat src_fmt, PixelFormat out_fmt, int rotation_deg,
        int color_trc = AVCOL_TRC_UNSPECIFIED, int color_primaries = AVCOL_PRI_UNSPECIFIED,
        int colorspace = AVCOL_SPC_UNSPECIFIED, int color_range = AVCOL_RANGE_UNSPECIFIED);
    // Rebuild (if needed) from the actual decoded frame's properties. Hardware
    // decoding downloads to NV12/P010 rather than the open-time codec pix_fmt,
    // so this must be called per frame before ApplyRotationIfNeeded.
    void BuildForFrameIfNeeded(AVStream* vstream, const AVFrame* frame, PixelFormat out_fmt, int rotation_deg);
    void Destroy();
    AVFrame* ApplyRotationIfNeeded(AVFrame* frame);
    PackedFrame RenderToPackedFrameFreeFilterFrame(AVFrame* filt, int32_t frame_index, int64_t pts, PixelFormat format);

    // PQ (SMPTE 2084) and HLG (ARIB STD-B67) sources need tone mapping to SDR.
    static bool IsHdrTransfer(int color_trc);
private:
    void PackBGRA(AVFrame* frame, PackedFrame& out);
    void PackYUV420P(AVFrame* frame, PackedFrame& out);
    void PackNV12(AVFrame* frame, PackedFrame& out);
    std::string make_filter_descr(AVPixelFormat src_fmt, PixelFormat out_fmt, int rotation_deg, bool tonemap_hdr) const;
private:
    // Filters (cached)
    AVFilterGraph* filter_graph_{};
    AVFilterContext* buffersrc_ctx_{};
    AVFilterContext* buffersink_ctx_{};

    std::mutex mtx_;
    FilterConfig current_;
};