#include "filtergraph.hpp"
#include "engine.hpp"
#include <cstring>
#include <stdexcept>

extern "C" {
#include <libavutil/pixdesc.h>
}

static void throw_ff(int err, const char* where) {
    char buf[256]; av_strerror(err, buf, sizeof(buf));
    throw std::runtime_error(std::string(where) + ": " + buf);
}

Filtergraph::Filtergraph() {
}

Filtergraph::~Filtergraph() {
    Destroy();
}

bool Filtergraph::IsHdrTransfer(int color_trc) {
    return color_trc == AVCOL_TRC_SMPTE2084       // PQ (HDR10, Dolby Vision base layers)
        || color_trc == AVCOL_TRC_ARIB_STD_B67;   // HLG (default iPhone HDR)
}

void Filtergraph::BuildForFrameIfNeeded(AVStream* vstream,
    const AVFrame* frame,
    PixelFormat out_fmt,
    int rotation_deg) {
    BuildIfNeeded(vstream,
        frame->width,
        frame->height,
        static_cast<AVPixelFormat>(frame->format),
        out_fmt,
        rotation_deg,
        static_cast<int>(frame->color_trc),
        static_cast<int>(frame->color_primaries),
        static_cast<int>(frame->colorspace),
        static_cast<int>(frame->color_range));
}

void Filtergraph::BuildIfNeeded(AVStream* vstream,
    int src_w,
    int src_h,
    AVPixelFormat src_fmt,
    PixelFormat out_fmt,
    int rotation_deg,
    int color_trc,
    int color_primaries,
    int colorspace,
    int color_range) {
    std::lock_guard<std::mutex> lk(mtx_);
    FilterConfig wanted{ src_w, src_h, src_fmt, static_cast<int>(out_fmt), rotation_deg,
        color_trc, color_primaries, colorspace, color_range };
    if (filter_graph_
        && current_.src_w == wanted.src_w
        && current_.src_h == wanted.src_h
        && current_.src_fmt == wanted.src_fmt
        && current_.out_fmt == wanted.out_fmt
        && current_.rotation_deg == wanted.rotation_deg
        && current_.color_trc == wanted.color_trc
        && current_.color_primaries == wanted.color_primaries
        && current_.colorspace == wanted.colorspace
        && current_.color_range == wanted.color_range) {
        return; // nothing to do
    }

    Destroy();

    filter_graph_ = avfilter_graph_alloc();
    if (!filter_graph_) throw std::bad_alloc();

    const AVFilter* buffersrc = avfilter_get_by_name("buffer");
    const AVFilter* buffersink = avfilter_get_by_name("buffersink");

    char args[512];
    AVRational tb = vstream->time_base;
    AVRational sar = vstream->sample_aspect_ratio.num ? vstream->sample_aspect_ratio : av_make_q(1, 1);

    snprintf(args, sizeof(args),
        "video_size=%dx%d:pix_fmt=%d:time_base=%d/%d:pixel_aspect=%d/%d",
        src_w, src_h, src_fmt, tb.num, tb.den, sar.num, sar.den);

    // Declare the source colorimetry on the buffersrc link when it's known.
    // Filters inserted automatically during negotiation (e.g. the P010 -> planar
    // conversion on the hwaccel path) propagate the link's negotiated colorspace;
    // leaving it unspecified makes zscale fail with "no path between colorspaces".
    if (colorspace != AVCOL_SPC_UNSPECIFIED) {
        if (const char* csp_name = av_color_space_name(static_cast<AVColorSpace>(colorspace))) {
            size_t len = strlen(args);
            snprintf(args + len, sizeof(args) - len, ":colorspace=%s", csp_name);
        }
    }
    if (color_range != AVCOL_RANGE_UNSPECIFIED) {
        if (const char* range_name = av_color_range_name(static_cast<AVColorRange>(color_range))) {
            size_t len = strlen(args);
            snprintf(args + len, sizeof(args) - len, ":range=%s", range_name);
        }
    }

    int ret = avfilter_graph_create_filter(&buffersrc_ctx_, buffersrc, "in", args, nullptr, filter_graph_);
    if (ret < 0) throw_ff(ret, "avfilter_graph_create_filter(buffersrc)");

    ret = avfilter_graph_create_filter(&buffersink_ctx_, buffersink, "out", nullptr, nullptr, filter_graph_);
    if (ret < 0) throw_ff(ret, "avfilter_graph_create_filter(buffersink)");

    // Build middle chain
    std::string descr = make_filter_descr(src_fmt, out_fmt, rotation_deg, IsHdrTransfer(color_trc));
    AVFilterInOut* outputs = avfilter_inout_alloc();
    AVFilterInOut* inputs = avfilter_inout_alloc();
    if (!outputs || !inputs) throw std::bad_alloc();

    outputs->name = av_strdup("in");
    outputs->filter_ctx = buffersrc_ctx_;
    outputs->pad_idx = 0;
    outputs->next = nullptr;

    inputs->name = av_strdup("out");
    inputs->filter_ctx = buffersink_ctx_;
    inputs->pad_idx = 0;
    inputs->next = nullptr;

    if (!descr.empty()) {
        ret = avfilter_graph_parse_ptr(filter_graph_, descr.c_str(), &inputs, &outputs, nullptr);
        if (ret < 0) throw_ff(ret, "avfilter_graph_parse_ptr");
    }
    else {
        // Direct link in->out
        ret = avfilter_link(buffersrc_ctx_, 0, buffersink_ctx_, 0);
        if (ret < 0) throw_ff(ret, "avfilter_link");
    }

    ret = avfilter_graph_config(filter_graph_, nullptr);
    if (ret < 0) throw_ff(ret, "avfilter_graph_config");

    avfilter_inout_free(&inputs);
    avfilter_inout_free(&outputs);

    current_ = wanted;
}

void Filtergraph::Destroy() {
    if (filter_graph_) avfilter_graph_free(&filter_graph_);
    buffersrc_ctx_ = nullptr;
    buffersink_ctx_ = nullptr;
}

AVFrame* Filtergraph::ApplyRotationIfNeeded(AVFrame* frame)
{
    // 1. Push decoder frame_ into filter graph
    int fret = av_buffersrc_add_frame_flags(buffersrc_ctx_, frame, AV_BUFFERSRC_FLAG_KEEP_REF);
    if (fret < 0) {
        av_frame_unref(frame);
        return nullptr;
    }

    // 2. Pull filtered frame
    AVFrame* filt = av_frame_alloc();
    if (!filt) { av_frame_unref(frame); return nullptr; }

    fret = av_buffersink_get_frame(buffersink_ctx_, filt);
    av_frame_unref(frame); // decoder frame no longer needed
    if (fret < 0) {
        av_frame_free(&filt);
        return nullptr;
    }

    return filt;
}

PackedFrame Filtergraph::RenderToPackedFrameFreeFilterFrame(AVFrame* filt, int32_t frame_index, int64_t pts, PixelFormat format)
{
    // Convert + buffer swap + callback. We'll reuse your Filtergraph logic.
    PackedFrame vf{};
    vf.width = filt->width;
    vf.height = filt->height;
    vf.frame_index = frame_index;
    vf.pts = pts;
    vf.fmt = format;

    switch (format) {
    case PixelFormat::BGRA:
        PackBGRA(filt, vf);
        break;
    case PixelFormat::YUV420P:
        PackYUV420P(filt, vf);
        break;
    case PixelFormat::NV12:
        PackNV12(filt, vf);
        break;
    default:
        // Fallback: no packing
        break;
    }

    av_frame_free(&filt);

    return vf;
}

void Filtergraph::PackBGRA(AVFrame* frame, PackedFrame& out)
{
    // Expect frame->format == AV_PIX_FMT_BGRA (enforced by filter graph)
    const int dst_bpp = 4;
    out.stride = frame->width * dst_bpp;
    const int32_t totalBytes = out.stride * frame->height;

    uint8_t* dst = (uint8_t*)av_malloc(totalBytes);
    if (!dst) throw std::bad_alloc();

    const uint8_t* src = frame->data[0];
    const int src_stride = frame->linesize[0];

    for (int y = 0; y < frame->height; ++y) {
        std::memcpy(dst + (size_t)y * out.stride,
            src + (size_t)y * src_stride,
            (size_t)out.stride);
    }

    out.plane0 = dst;
    out.plane0Size = totalBytes;
    out.plane1 = nullptr; out.plane1Size = 0;
    out.plane2 = nullptr; out.plane2Size = 0;
}

void Filtergraph::PackYUV420P(AVFrame* frame, PackedFrame& out)
{
    // Expect AV_PIX_FMT_YUV420P from filter graph
    // Y
    const int y_stride = frame->linesize[0];
    out.stride = y_stride; // we report luma stride as 'stride'
    const int32_t y_bytes = y_stride * frame->height;

    uint8_t* ydst = (uint8_t*)av_malloc(y_bytes);
    if (!ydst) throw std::bad_alloc();

    for (int y = 0; y < frame->height; ++y) {
        std::memcpy(ydst + (size_t)y * y_stride,
            frame->data[0] + (size_t)y * frame->linesize[0],
            (size_t)y_stride);
    }

    // U
    const int h2 = frame->height / 2;
    const int u_stride = frame->linesize[1];
    const int32_t u_bytes = u_stride * h2;

    uint8_t* udst = (uint8_t*)av_malloc(u_bytes);
    if (!udst) { av_free(ydst); throw std::bad_alloc(); }

    for (int y = 0; y < h2; ++y) {
        std::memcpy(udst + (size_t)y * u_stride,
            frame->data[1] + (size_t)y * frame->linesize[1],
            (size_t)u_stride);
    }

    // V
    const int v_stride = frame->linesize[2];
    const int32_t v_bytes = v_stride * h2;

    uint8_t* vdst = (uint8_t*)av_malloc(v_bytes);
    if (!vdst) { av_free(ydst); av_free(udst); throw std::bad_alloc(); }

    for (int y = 0; y < h2; ++y) {
        std::memcpy(vdst + (size_t)y * v_stride,
            frame->data[2] + (size_t)y * frame->linesize[2],
            (size_t)v_stride);
    }

    out.plane0 = ydst; out.plane0Size = y_bytes;
    out.plane1 = udst; out.plane1Size = u_bytes;
    out.plane2 = vdst; out.plane2Size = v_bytes;
}

void Filtergraph::PackNV12(AVFrame* frame, PackedFrame& out)
{
    // Expect AV_PIX_FMT_NV12 from filter graph
    // Y
    const int y_stride = frame->linesize[0];
    out.stride = y_stride;
    const int32_t y_bytes = y_stride * frame->height;

    uint8_t* ydst = (uint8_t*)av_malloc(y_bytes);
    if (!ydst) throw std::bad_alloc();

    for (int y = 0; y < frame->height; ++y) {
        std::memcpy(ydst + (size_t)y * y_stride,
            frame->data[0] + (size_t)y * frame->linesize[0],
            (size_t)y_stride);
    }

    // UV (interleaved), half height
    const int uv_stride = frame->linesize[1];
    const int h2 = frame->height / 2;
    const int32_t uv_bytes = uv_stride * h2;

    uint8_t* uvdst = (uint8_t*)av_malloc(uv_bytes);
    if (!uvdst) { av_free(ydst); throw std::bad_alloc(); }

    for (int y = 0; y < h2; ++y) {
        std::memcpy(uvdst + (size_t)y * uv_stride,
            frame->data[1] + (size_t)y * frame->linesize[1],
            (size_t)uv_stride);
    }

    out.plane0 = ydst;  out.plane0Size = y_bytes;
    out.plane1 = uvdst; out.plane1Size = uv_bytes;
    out.plane2 = nullptr; out.plane2Size = 0;
}

std::string Filtergraph::make_filter_descr(AVPixelFormat src_fmt, PixelFormat out_fmt, int rotation_deg, bool tonemap_hdr) const {
    // Build a once-per-stream filter chain:
    // buffer -> (tone map HDR->SDR) -> (transpose/rotate) -> format -> buffersink
    // Handle 0/90/180/270 via transpose/rotate filters.

    // BT.2020 PQ/HLG sources (iPhone HDR, including the HLG base layer of Dolby
    // Vision profile 8.4) are tone-mapped to BT.709 SDR; without this the
    // BGRA/YUV outputs read the 2020 signal as 709 and come out washed out.
    // zscale/tonemap take input colorimetry from the frame properties.
    std::string tonemap;
    if (tonemap_hdr) {
        tonemap =
            "zscale=transfer=linear:npl=100,"
            "format=gbrpf32le,"
            "zscale=primaries=bt709,"
            "tonemap=tonemap=hable:desat=0,"
            "zscale=transfer=bt709:matrix=bt709:range=limited,"
            "format=yuv420p,";
    }

    std::string rotate;
    switch (rotation_deg) {
    case 0:   rotate = ""; break;
        case 90:  rotate = "transpose=clock,"; break;        // CW
        case 180: rotate = "transpose=clock,transpose=clock,"; break;
        case 270: rotate = "transpose=cclock,"; break;        // CCW
    }

    std::string fmt;
    switch (out_fmt) {
        case PixelFormat::BGRA:    fmt = "format=bgra"; break;
        case PixelFormat::YUV420P: fmt = "format=yuv420p"; break;
        case PixelFormat::NV12:    fmt = "format=nv12"; break;
    }
    return tonemap + rotate + fmt;
}