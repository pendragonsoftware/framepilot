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

    // Walk decoder HW configs, preferring D3D11VA (pass 0) before any other
    // device type (pass 1), and pick the first device we can create.
    for (int pass = 0; pass < 2; ++pass) {
        for (int i = 0;; ++i) {
            const AVCodecHWConfig* config = avcodec_get_hw_config(decoder, i);
            if (!config) break;
            if (!(config->methods & AV_CODEC_HW_CONFIG_METHOD_HW_DEVICE_CTX)) continue;
            const bool is_d3d11 = config->device_type == AV_HWDEVICE_TYPE_D3D11VA;
            if ((pass == 0) != is_d3d11) continue;

            // Try to create device of this type.
            AVBufferRef* dev = nullptr;
            if (av_hwdevice_ctx_create(&dev, config->device_type, nullptr, nullptr, 0) == 0) {
                hw_device_ctx_ = dev;
                hw_pix_fmt_ = config->pix_fmt;
                return true;
            }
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
        // The transfer only moves pixel data; copy the props (pts, colorimetry,
        // side data) ourselves - HDR tone mapping keys off color_trc, so losing
        // it here would silently disable tone mapping on the hwaccel path.
        av_frame_copy_props(sw, in);
        sw->width = in->width;
        sw->height = in->height;

        // Move SW contents into 'in' (reuse caller's storage). A plain struct
        // copy followed by av_frame_free(&sw) would unref the buffers 'in' now
        // points at; move_ref transfers ownership instead.
        av_frame_unref(in);
        av_frame_move_ref(in, sw);
    }
    av_frame_free(&sw);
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
        // Find the decoder hw config that pairs our device type with the
        // hw_device_ctx method - its pix_fmt is the one that can actually
        // initialise (e.g. AV_PIX_FMT_D3D11, not the ad-hoc d3d11va_vld that
        // also appears in pix_fmts but always fails with a device context).
        auto* device = reinterpret_cast<AVHWDeviceContext*>(ctx->hw_device_ctx->data);
        AVPixelFormat config_fmt = AV_PIX_FMT_NONE;
        for (int i = 0;; ++i) {
            const AVCodecHWConfig* config = avcodec_get_hw_config(ctx->codec, i);
            if (!config) break;
            if (!(config->methods & AV_CODEC_HW_CONFIG_METHOD_HW_DEVICE_CTX)) continue;
            if (config->device_type != device->type) continue;
            config_fmt = config->pix_fmt;
            break;
        }

        for (const enum AVPixelFormat* p = pix_fmts; *p != AV_PIX_FMT_NONE; ++p) {
            if (config_fmt != AV_PIX_FMT_NONE) {
                if (*p == config_fmt) {
                    desired = *p;
                    break;
                }
                continue;
            }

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