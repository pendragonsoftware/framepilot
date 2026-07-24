#pragma once
#include <cstdint>
extern "C" {
#include <libavcodec/avcodec.h>
#include <libavutil/pixfmt.h>
}

class HwAccelManager {
public:
    HwAccelManager();
    ~HwAccelManager();

    // Probe decoder for a usable HW device; returns true if one is created.
    bool Setup(const AVCodec* decoder);

    // Attach the created device (if any) to the decoder context.
    // Safe to call even if Setup() failed; it's a no-op then.
    void Attach(AVCodecContext* ctx);

    // If the frame is in HW pixel format, download to software.
    // Returns the same pointer; modifies in-place to become SW when needed.
    AVFrame* DownloadIfHW(AVFrame* in);

    // Free device and reset state.
    void Reset();

    // Whether a HW path is active.
    bool IsActive() const { return hw_pix_fmt_ != AV_PIX_FMT_NONE && hw_device_ctx_ != nullptr; }
    AVPixelFormat HwPixelFormat() const { return hw_pix_fmt_; }
    bool IsHardwareFrame(const AVFrame* frame) const;

private:
    AVPixelFormat hw_pix_fmt_;
    AVBufferRef* hw_device_ctx_;
    static enum AVPixelFormat GetHwFormat(AVCodecContext* ctx, const enum AVPixelFormat* pix_fmts);

    // Non-copyable
    HwAccelManager(const HwAccelManager&) = delete;
    HwAccelManager& operator=(const HwAccelManager&) = delete;
};
