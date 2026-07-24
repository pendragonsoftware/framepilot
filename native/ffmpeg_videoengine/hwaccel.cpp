#include "hwaccel.hpp"
#include <stdexcept>
extern "C" {
#include <libavutil/hwcontext.h>
#include <libavutil/imgutils.h>
}

HwAccelManager::HwAccelManager()
    : hw_pix_fmt_(AV_PIX_FMT_NONE), hw_device_ctx_(nullptr) {
}

HwAccelManager::~HwAccelManager() {
    Reset();
}

bool HwAccelManager::Setup(const AVCodec* decoder) {
    Reset(); // drop any previous device

    if (!decoder) return false;

    // Walk decoder HW configs and pick the first device we can create.
    for (int i = 0;; ++i) {
        const AVCodecHWConfig* config = avcodec_get_hw_config(decoder, i);
        if (!config) break;
        if (!(config->methods & AV_CODEC_HW_CONFIG_METHOD_HW_DEVICE_CTX)) continue;

        // Try to create device of this type.
        AVBufferRef* dev = nullptr;
        if (av_hwdevice_ctx_create(&dev, config->device_type, nullptr, nullptr, 0) == 0) {
            hw_device_ctx_ = dev;
            hw_pix_fmt_ = config->pix_fmt;
            return true;
        }
    }
    hw_pix_fmt_ = AV_PIX_FMT_NONE;
    return false;
}

void HwAccelManager::Attach(AVCodecContext* ctx) {
    if (!ctx) return;
    if (!IsActive()) return;

    // Set format chooser + attach device
    ctx->get_format = &HwAccelManager::GetHwFormat;
    ctx->hw_device_ctx = av_buffer_ref(hw_device_ctx_);
}

AVFrame* HwAccelManager::DownloadIfHW(AVFrame* in) {
    if (!in) return nullptr;
    if (!IsActive()) return in;
    if ((AVPixelFormat)in->format != hw_pix_fmt_) return in; // already SW

    AVFrame* sw = av_frame_alloc();
    if (!sw) return in;

    if (av_hwframe_transfer_data(sw, in, 0) == 0) {
        sw->width = in->width;
        sw->height = in->height;
        sw->pts = in->pts;
        sw->best_effort_timestamp = in->best_effort_timestamp;

        // Move SW contents into 'in' (reuse caller's storage)
        av_frame_unref(in);
        *in = *sw;
        av_frame_free(&sw);
    }
    else {
        av_frame_free(&sw);
    }
    return in;
}

bool HwAccelManager::IsHardwareFrame(const AVFrame* frame) const {
    return frame && IsActive() && static_cast<AVPixelFormat>(frame->format) == hw_pix_fmt_;
}

void HwAccelManager::Reset() {
    if (hw_device_ctx_) {
        av_buffer_unref(&hw_device_ctx_);
        hw_device_ctx_ = nullptr;
    }
    hw_pix_fmt_ = AV_PIX_FMT_NONE;
}

enum AVPixelFormat HwAccelManager::GetHwFormat(AVCodecContext* ctx, const enum AVPixelFormat* pix_fmts) {
    // Choose the format that matches our active device; fallback to the first.
    // We cannot access 'this' here, so rely on ctx->hw_device_ctx being set:
    AVPixelFormat desired = AV_PIX_FMT_NONE;
    if (ctx && ctx->hw_device_ctx) {
        // We can't read device->hwctx to get pix_fmt here portably.
        // Instead, FFmpeg presents the hardware pixel format in pix_fmts;
        // pick the first *hardware* format when hw_device_ctx is present.
        for (const enum AVPixelFormat* p = pix_fmts; *p != AV_PIX_FMT_NONE; ++p) {
            const AVPixFmtDescriptor* d = av_pix_fmt_desc_get(*p);
            if (d && (d->flags & AV_PIX_FMT_FLAG_HWACCEL)) {
                desired = *p;
                break;
            }
        }
    }
    if (desired != AV_PIX_FMT_NONE) return desired;
    return pix_fmts[0];
}