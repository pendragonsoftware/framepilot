#include "engine.hpp"
#include "logger.hpp"
#include "audio_timing.hpp"
#include <stdexcept>
#include <cmath>
#include <chrono>
#include <atomic>
#include <algorithm>
#include <vector>
#include <cstring>
#include "hwaccel.hpp"

extern "C" {
#include <libswresample/swresample.h>
#include <libavutil/mathematics.h>
#include <libavutil/opt.h>
}

namespace {
constexpr int kOutSampleRate = 48000;
constexpr int kOutChannels = 2;
constexpr int kOutBytesPerSample = 2; // AV_SAMPLE_FMT_S16
constexpr int kOutBytesPerFrame = kOutChannels * kOutBytesPerSample;
}

static void throw_ff(int err, const char* where) {
    char buf[256]; av_strerror(err, buf, sizeof(buf));
    throw std::runtime_error(std::string(where) + ": " + buf);
}

static inline bool IsCancelled(const std::shared_ptr<std::atomic_bool>& tok) noexcept {
    return tok && tok->load(std::memory_order_acquire);
}

static inline void FreePackedPlanes(PackedFrame& pf) {
    if (pf.plane0) av_free((void*)pf.plane0);
    if (pf.plane1) av_free((void*)pf.plane1);
    if (pf.plane2) av_free((void*)pf.plane2);
    pf.plane0 = pf.plane1 = pf.plane2 = nullptr;
    pf.plane0Size = pf.plane1Size = pf.plane2Size = 0;
}

struct SkipFrameScope {
    AVCodecContext* ctx;
    AVDiscard prev;
    explicit SkipFrameScope(AVCodecContext* c, AVDiscard mode) : ctx(c), prev(c ? c->skip_frame : AVDISCARD_DEFAULT) {
        if (ctx) ctx->skip_frame = mode;
    }
    ~SkipFrameScope() {
        if (ctx) ctx->skip_frame = prev;
    }
};

Engine::Engine(EngineFrameReadyCb frameCb, EngineAudioReadyCb audioCb, EngineGpuFrameReadyCb gpuFrameCb) {
    av_log_set_level(AV_LOG_WARNING);
    frame_ = av_frame_alloc();
    aframe_ = av_frame_alloc();
    pkt_ = av_packet_alloc();
    keyframes_ = Keyframes(&info_);
    frame_cb_ = frameCb;
    audio_cb_ = audioCb;
    gpu_frame_cb_ = gpuFrameCb;
    if (!frame_ || !aframe_ || !pkt_) throw std::bad_alloc();
}

Engine::~Engine() {
    Close(); // ensures worker joined and FFmpeg freed
    if (frame_) av_frame_free(&frame_);
    if (aframe_) av_frame_free(&aframe_);
    if (pkt_)   av_packet_free(&pkt_);
}

VFS_VideoInfo Engine::Open(const std::string& path, PixelFormat fmt, bool use_hwaccel, bool enable_audio) {
    EngineOpenOptions options{};
    options.use_hwaccel = use_hwaccel;
    options.enable_audio = enable_audio;
    options.require_cpu_readable_frames = true;
    OpenFastWithOptions(path, fmt, options);

    // “Full” scan for human metadata (creation time, gps, device, duration if missing, etc.)
    if (fmt_ctx_) {
        info_.creation_time_unix_ms = MetadataExtractor::retrieveCreationTime(vstream_, fmt_ctx_);

        LocationInfo location = MetadataExtractor::retrieveLocation(vstream_, fmt_ctx_);
        info_.location_valid = location.valid == true ? 1 : 0;
        info_.location_longitude = location.valid ? location.longitude : 0;
        info_.location_latitude = location.valid ? location.latitude : 0;
        info_.location_altitude = location.valid ? location.altitude : 0;

        DeviceInfo dev = MetadataExtractor::retrieveDeviceInfo(fmt_ctx_);
        info_.device_make = dev.make;
        info_.device_model = dev.model;
    }
    return info_;
}

VFS_VideoInfo Engine::OpenWithOptions(const std::string& path, PixelFormat fmt, const EngineOpenOptions& options) {
    OpenFastWithOptions(path, fmt, options);

    if (fmt_ctx_) {
        info_.creation_time_unix_ms = MetadataExtractor::retrieveCreationTime(vstream_, fmt_ctx_);

        LocationInfo location = MetadataExtractor::retrieveLocation(vstream_, fmt_ctx_);
        info_.location_valid = location.valid == true ? 1 : 0;
        info_.location_longitude = location.valid ? location.longitude : 0;
        info_.location_latitude = location.valid ? location.latitude : 0;
        info_.location_altitude = location.valid ? location.altitude : 0;

        DeviceInfo dev = MetadataExtractor::retrieveDeviceInfo(fmt_ctx_);
        info_.device_make = dev.make;
        info_.device_model = dev.model;
    }
    return info_;
}

VFS_VideoInfo Engine::OpenFast(const std::string& path, PixelFormat fmt, bool use_hwaccel, bool enable_audio) {
    EngineOpenOptions options{};
    options.use_hwaccel = use_hwaccel;
    options.enable_audio = enable_audio;
    options.require_cpu_readable_frames = true;
    return OpenFastWithOptions(path, fmt, options);
}

VFS_VideoInfo Engine::OpenFastWithOptions(const std::string& path, PixelFormat fmt, const EngineOpenOptions& options) {
    Close(); // stop worker + free prior contexts if any

    path_ = path;
    out_fmt_ = fmt;
    open_options_ = options;
    use_hwaccel_ = options.use_hwaccel;

    // NEW
    AVDictionary* fmt_opts = nullptr;
    //av_dict_set(&fmt_opts, "probesize", "64k", 0);
    //av_dict_set(&fmt_opts, "analyzeduration", "0", 0);

    AVFormatContext* fctx = nullptr;
    int ret = avformat_open_input(&fctx, path.c_str(), nullptr, &fmt_opts);
    if (ret < 0) throw_ff(ret, "avformat_open_input");
    fmt_ctx_ = fctx;

    ret = avformat_find_stream_info(fmt_ctx_, nullptr);
    if (ret < 0) throw_ff(ret, "avformat_find_stream_info");

    // Find best video stream
    ret = av_find_best_stream(fmt_ctx_, AVMEDIA_TYPE_VIDEO, -1, -1, nullptr, 0);
    if (ret < 0) throw_ff(ret, "av_find_best_stream");

    vstream_idx_ = ret;
    vstream_ = fmt_ctx_->streams[vstream_idx_];

    // Open decoder
    const AVCodec* dec = avcodec_find_decoder(vstream_->codecpar->codec_id);

    if (!dec) throw std::runtime_error("No decoder found");

    LOG(dec->name);
    dec_ctx_ = avcodec_alloc_context3(dec);
    if (!dec_ctx_) throw std::bad_alloc();

    ret = avcodec_parameters_to_context(dec_ctx_, vstream_->codecpar);
    if (ret < 0) throw_ff(ret, "avcodec_parameters_to_context");

    // Enable decoder multithreading
    //dec_ctx_->thread_count = 0;               // auto (use all cores)
    //dec_ctx_->thread_type = FF_THREAD_FRAME; // prefer frame threading
    // NEW
    dec_ctx_->thread_count = 1;        // before avcodec_open2
    dec_ctx_->thread_type = FF_THREAD_SLICE; // avoids extra reference frames vs FRAME

    // Try to enable hardware acceleration if requested
    if (use_hwaccel_) {
        if (hwaccel_.Setup(dec)) {
            hwaccel_.Attach(dec_ctx_);        // sets get_format and device ref
        }
    }

    ret = avcodec_open2(dec_ctx_, dec, nullptr);
    if (ret < 0) throw_ff(ret, "avcodec_open2");

    rotation_deg_ = MetadataExtractor::retrieveRotation(vstream_, fctx);
    int src_w = dec_ctx_->width;
    int src_h = dec_ctx_->height;

    if (rotation_deg_ == 90 || rotation_deg_ == 270) {
        rotated_w_ = src_h;
        rotated_h_ = src_w;
    }
    else {
        rotated_w_ = src_w;
        rotated_h_ = src_h;
    }

    // Cache filter graph for this stream. This is validation/warm-up only: the
    // graph is rebuilt from real frame properties during decode (see DecodePlan),
    // which matters for hwaccel where downloaded frames arrive as NV12/P010
    // rather than the codec's nominal pix_fmt.
    if (dec_ctx_->pix_fmt != AV_PIX_FMT_NONE) {
        filter_graph_.BuildIfNeeded(vstream_, src_w, src_h, dec_ctx_->pix_fmt, out_fmt_, rotation_deg_,
            static_cast<int>(vstream_->codecpar->color_trc),
            static_cast<int>(vstream_->codecpar->color_primaries),
            static_cast<int>(vstream_->codecpar->color_space),
            static_cast<int>(vstream_->codecpar->color_range));
    }

    LOG("Built filter graph");
    // Fill info_
    info_ = {};
    info_.path = path_;
    info_.width = rotated_w_;
    info_.height = rotated_h_;

    switch (out_fmt_) {
    case PixelFormat::BGRA:    info_.stride = info_.width * 4; break;
    case PixelFormat::YUV420P: info_.stride = info_.width;     break;
    case PixelFormat::NV12:    info_.stride = info_.width;     break;
    default:                   info_.stride = 0;               break;
    }

    info_.rotation_deg = rotation_deg_;

    FrameInfo* frame_info = MetadataExtractor::retrieveFrameInfo(vstream_, fmt_ctx_);
    info_.fps = frame_info->frame_rate;
    info_.frame_count = frame_info->frame_count;
    Timebase* tb = MetadataExtractor::retrieveTimeBase(vstream_);
    info_.timebase_num = tb->num; info_.timebase_den = tb->den;
    info_.start_time_pts = (vstream_->start_time != AV_NOPTS_VALUE) ? vstream_->start_time : 0;
    info_.duration_ms = frame_info->duration_ms;

    // Build keyframe map
    keyframes_ = Keyframes(&info_);
    keyframes_.BuildPtsToKeyframeMappings(fmt_ctx_, vstream_idx_, vstream_);
    info_.key_frame_count = keyframes_.GetKeyframeCount();

    // Detect/open audio stream (optional - many sources are video-only). Failure to open audio is
    // not fatal to Open()/OpenFast(): info_.has_audio simply stays false. When audio decode is
    // disabled for this engine, keep source metadata but avoid decoder/resampler allocation.
    // iPhone MOVs can carry several audio tracks (e.g. default stereo AAC plus a
    // spatial-audio track): start from av_find_best_stream's pick, then fall back
    // to the remaining audio streams until one actually decodes + resamples.
    int aret = av_find_best_stream(fmt_ctx_, AVMEDIA_TYPE_AUDIO, -1, -1, nullptr, 0);
    if (aret >= 0) {
        AVStream* detected_audio_stream = fmt_ctx_->streams[aret];
        if (!open_options_.enable_audio) {
            info_.has_audio = true;
            info_.audio_sample_rate = kOutSampleRate;
            info_.audio_channels = kOutChannels;
            info_.audio_timebase_num = detected_audio_stream->time_base.num;
            info_.audio_timebase_den = detected_audio_stream->time_base.den;
        }
        else {
            if (!TryOpenAudioStream(aret)) {
                for (unsigned i = 0; i < fmt_ctx_->nb_streams; ++i) {
                    if (static_cast<int>(i) == aret) continue;
                    if (fmt_ctx_->streams[i]->codecpar->codec_type != AVMEDIA_TYPE_AUDIO) continue;
                    if (TryOpenAudioStream(static_cast<int>(i))) break;
                }
            }
        }
    }

    // Ensure the worker thread is running for this engine
    StartWorkerIfNeeded();

    return info_;
}

// Attempts to open the given audio stream (decoder + stereo S16 resampler). On
// success fills the audio fields of info_ and returns true; on failure leaves
// the engine with no audio stream selected and returns false.
bool Engine::TryOpenAudioStream(int stream_index) {
    astream_idx_ = stream_index;
    astream_ = fmt_ctx_->streams[stream_index];

    const AVCodec* adec = avcodec_find_decoder(astream_->codecpar->codec_id);
    if (adec) {
        adec_ctx_ = avcodec_alloc_context3(adec);
        if (adec_ctx_
            && avcodec_parameters_to_context(adec_ctx_, astream_->codecpar) >= 0
            && avcodec_open2(adec_ctx_, adec, nullptr) >= 0) {

            AVChannelLayout outLayout = AV_CHANNEL_LAYOUT_STEREO;
            SwrContext* swr = nullptr;
            int swrRet = swr_alloc_set_opts2(&swr,
                &outLayout, AV_SAMPLE_FMT_S16, kOutSampleRate,
                &adec_ctx_->ch_layout, adec_ctx_->sample_fmt, adec_ctx_->sample_rate,
                0, nullptr);

            if (swrRet >= 0 && swr && swr_init(swr) >= 0) {
                swr_ctx_ = swr;
                info_.has_audio = true;
                info_.audio_sample_rate = kOutSampleRate;
                info_.audio_channels = kOutChannels;
                info_.audio_timebase_num = astream_->time_base.num;
                info_.audio_timebase_den = astream_->time_base.den;
                return true;
            }

            if (swr) swr_free(&swr);
        }
        if (adec_ctx_) avcodec_free_context(&adec_ctx_);
        adec_ctx_ = nullptr;
    }

    astream_ = nullptr;
    astream_idx_ = -1;
    return false;
}

void Engine::Close() {
    // Signal worker to stop and cancel any in-flight request before tearing down FFmpeg
    StopWorkerJoin();

    filter_graph_.Destroy();

    if (dec_ctx_) { avcodec_free_context(&dec_ctx_); dec_ctx_ = nullptr; }
    if (adec_ctx_) { avcodec_free_context(&adec_ctx_); adec_ctx_ = nullptr; }
    if (swr_ctx_) { swr_free(&swr_ctx_); swr_ctx_ = nullptr; }
    if (fmt_ctx_) { avformat_close_input(&fmt_ctx_); fmt_ctx_ = nullptr; }
    vstream_ = nullptr; vstream_idx_ = -1;
    astream_ = nullptr; astream_idx_ = -1;

    path_.clear();
    info_ = {};

    hwaccel_.Reset();
}

int64_t Engine::CountFramesExact()
{
    if (!fmt_ctx_ || !dec_ctx_ || !vstream_) return -1;

    // Save decoder options we’ll restore later
    auto save_skip_frame = dec_ctx_->skip_frame;
    auto save_skip_idct = dec_ctx_->skip_idct;
    auto save_skip_loop_filter = dec_ctx_->skip_loop_filter;
    auto save_flags2 = dec_ctx_->flags2;

    // Make decode as cheap as possible while still emitting every frame
    dec_ctx_->skip_frame = AVDISCARD_NONE;      // must NOT drop B-frames
    dec_ctx_->skip_idct = AVDISCARD_ALL;       // don’t compute pixels
    dec_ctx_->skip_loop_filter = AVDISCARD_ALL;       // skip deblocking
    dec_ctx_->flags2 |= AV_CODEC_FLAG2_FAST;

    // Seek to the beginning and flush
    avformat_seek_file(fmt_ctx_, vstream_idx_, 0, 0, 0, AVSEEK_FLAG_BACKWARD);
    avcodec_flush_buffers(dec_ctx_);

    int64_t count = 0;
    AVPacket* pkt = av_packet_alloc();
    if (!pkt) return -1;

    for (;;)
    {
        int r = av_read_frame(fmt_ctx_, pkt);
        if (r < 0) {
            // Drain the decoder
            avcodec_send_packet(dec_ctx_, nullptr);
            for (;;) {
                r = avcodec_receive_frame(dec_ctx_, frame_);
                if (r == AVERROR(EAGAIN) || r == AVERROR_EOF) break;
                if (r < 0) break;
                ++count;
                av_frame_unref(frame_);
            }
            break;
        }

        if (pkt->stream_index == vstream_idx_) {
            // Feed video packets; do not run any filter/convert path here
            r = avcodec_send_packet(dec_ctx_, pkt);
            if (r >= 0 || r == AVERROR(EAGAIN)) {
                for (;;) {
                    r = avcodec_receive_frame(dec_ctx_, frame_);
                    if (r == AVERROR(EAGAIN) || r == AVERROR_EOF) break;
                    if (r < 0) break;
                    ++count;
                    av_frame_unref(frame_);
                }
            }
        }

        av_packet_unref(pkt);
    }

    av_packet_free(&pkt);

    // Restore decoder options
    dec_ctx_->skip_frame = save_skip_frame;
    dec_ctx_->skip_idct = save_skip_idct;
    dec_ctx_->skip_loop_filter = save_skip_loop_filter;
    dec_ctx_->flags2 = save_flags2;

    // Optionally, seek back to where you were if needed by your app.

    return count;
}

size_t Engine::GetKeyframeCount() { return keyframes_.GetKeyframeCount(); }
void   Engine::GetKeyframes(int64_t* pts_out, int32_t* frame_out) { keyframes_.GetKeyframePtsMappings(pts_out, frame_out); }

// ----------------------------- Public enqueue APIs -----------------------------

void Engine::RequestFrameRange(int32_t startFrame, int32_t count)
{
    if (count <= 0) return;
    StartWorkerIfNeeded();

    Request r;
    r.kind = RequestKind::Range;
    r.startFrame = startFrame;
    r.count = count;
    r.cancel = std::make_shared<std::atomic_bool>(false);

    EnqueueAndSignal(std::move(r));
}

void Engine::RequestKeyFrames(const int32_t* frameIndices, int32_t frameCount)
{
    if (frameCount <= 0) return;
    StartWorkerIfNeeded();

    Request r;
    r.kind = RequestKind::KeyFrames;
    r.frames.assign(frameIndices, frameIndices + frameCount);
    r.cancel = std::make_shared<std::atomic_bool>(false);

    EnqueueAndSignal(std::move(r));
}

void Engine::RequestSpecificFrames(const int32_t* frameIndices, int32_t frameCount)
{
    if (frameCount <= 0) return;
    StartWorkerIfNeeded();

    Request r;
    r.kind = RequestKind::SpecificFrames;
    r.frames.assign(frameIndices, frameIndices + frameCount);
    r.cancel = std::make_shared<std::atomic_bool>(false);

    EnqueueAndSignal(std::move(r));
}


void Engine::RequestAudioRange(int32_t startFrame, int32_t count)
{
    if (count <= 0) return;
    StartWorkerIfNeeded();

    Request r;
    r.kind = RequestKind::AudioRange;
    r.startFrame = startFrame;
    r.count = count;
    r.cancel = std::make_shared<std::atomic_bool>(false);

    EnqueueAndSignal(std::move(r));
}

// -------------------------- Worker/Queue implementation ------------------------


void Engine::SetPlaybackRate(double playbackRate)
{
    if (!std::isfinite(playbackRate) || playbackRate <= 0.0) {
        playbackRate = 1.0;
    }
    playback_rate_ = std::clamp(playbackRate, 0.1, 4.0);
}

void Engine::CancelPendingRequests()
{
    std::lock_guard<std::mutex> lk(q_mtx_);

    if (current_cancel_token_) current_cancel_token_->store(true, std::memory_order_release);

    for (auto& request : queue_)
    {
        if (request.cancel) request.cancel->store(true, std::memory_order_release);
    }

    queue_.clear();
    q_cv_.notify_all();
}

void Engine::StartWorkerIfNeeded() {
    if (!worker_.joinable()) {
        shutting_down_ = false;
        worker_ = std::thread(&Engine::WorkerLoop, this);
    }
}

void Engine::StopWorkerJoin() {
    // Cancel current token and stop the worker
    {
        std::lock_guard<std::mutex> lk(q_mtx_);
        if (current_cancel_token_) current_cancel_token_->store(true, std::memory_order_release);
        queue_.clear();
        shutting_down_ = true;
    }
    q_cv_.notify_all();
    if (worker_.joinable()) {
        worker_.join();
    }
    shutting_down_ = false;
    current_cancel_token_.reset();
}

void Engine::EnqueueAndSignal(Request&& r) {
    std::lock_guard<std::mutex> lk(q_mtx_);
    // Cancel the in-flight request (if any)
    if (current_cancel_token_) current_cancel_token_->store(true, std::memory_order_release);
    // Latest-wins: drop pending queued work; keep only the newest
    queue_.clear();
    queue_.push_back(std::move(r));

    q_cv_.notify_one();
}

void Engine::WorkerLoop() {

    for (;;) {
        Request job;

        {
            std::unique_lock<std::mutex> lk(q_mtx_);
            q_cv_.wait(lk, [this] {
                return shutting_down_ || !queue_.empty();
            });

            if (shutting_down_ && queue_.empty()) {
                break;
            }

            // Latest-wins: take the last request in the queue and drop any others
            job = std::move(queue_.back());
            queue_.clear();

            // Install this job's cancel token as the current one (visible to enqueue path)
            current_cancel_token_ = job.cancel;
        }

        // If contexts are not ready (e.g., Close() called in between), just skip safely.
        if (!fmt_ctx_ || !dec_ctx_ || !vstream_) {
            // Nothing to do; mark job cancelled (it won't be used again) and continue.
            if (job.cancel) job.cancel->store(true, std::memory_order_release);
            continue;
        }

        // Execute the job. All FFmpeg touching happens on this worker thread only.
        try {
            switch (job.kind) {
            case RequestKind::Range: {
                SkipFrameScope dropNonKey(dec_ctx_, AVDISCARD_DEFAULT);

                // Determine a seek point and decode a burst range
                const int32_t start = job.startFrame;
                const int32_t count = job.count;
                const int32_t seekKeyIdx = keyframes_.GetKeyFrameIndexForFrameIndex(start);
                const int64_t seekPts = keyframes_.KeyframeIndexToPtsExact(seekKeyIdx);

                KeyFrameBookends kfBook = keyframes_.GetKeyFrameBookendsForKeyFrameIndex(seekKeyIdx);

                PerformSeekToPts(seekKeyIdx, seekPts, kfBook, true);
                avcodec_flush_buffers(dec_ctx_);

                DecodePlanSpec plan = DecodePlanSpec::BurstRange(start, count);
                DecodePlan(plan, job.cancel, start);
            } break;

            case RequestKind::KeyFrames: {
                if (job.frames.empty()) break;

                // Drop non-key frames so the decoder only returns I-frames for this request.
                SkipFrameScope dropNonKey(dec_ctx_, AVDISCARD_NONKEY);

                // Build a plan that owns + sorts + uniquifies the list.
                std::vector<int32_t> keys = std::move(job.frames);
                const int32_t firstTarget = *std::min_element(keys.begin(), keys.end());

                // Seek near the first requested keyframe (same strategy you already use elsewhere).
                const int32_t seekKf = keyframes_.GetKeyFrameIndexForFrameIndex(firstTarget);
                const int64_t seekPts = keyframes_.KeyframeIndexToPtsExact(seekKf);
                const KeyFrameBookends book = keyframes_.GetKeyFrameBookendsForKeyFrameIndex(seekKf);
                PerformSeekToPts(seekKf, seekPts, book, true);
                avcodec_flush_buffers(dec_ctx_);

                DecodePlanSpec plan = DecodePlanSpec::PickSetForwardSortedUnique(std::move(keys));
                DecodePlan(plan, job.cancel, firstTarget);
            } break;

            case RequestKind::SpecificFrames: {
                SkipFrameScope dropNonKey(dec_ctx_, AVDISCARD_DEFAULT);

                if (job.frames.empty()) break;

                std::vector<int32_t> sorted = job.frames;
                std::sort(sorted.begin(), sorted.end());
                sorted.erase(std::unique(sorted.begin(), sorted.end()), sorted.end());
                const int32_t firstTarget = sorted.front();

                const int32_t seekKf = keyframes_.GetKeyFrameIndexForFrameIndex(firstTarget);
                const int64_t seekPts = keyframes_.KeyframeIndexToPtsExact(seekKf);
                const KeyFrameBookends book = keyframes_.GetKeyFrameBookendsForKeyFrameIndex(seekKf);

                PerformSeekToPts(seekKf, seekPts, book, true);
                avcodec_flush_buffers(dec_ctx_);

                DecodePlanSpec plan = DecodePlanSpec::PickSetForward(sorted.data(), static_cast<int32_t>(sorted.size()));
                DecodePlan(plan, job.cancel, firstTarget);
            } break;
            case RequestKind::AudioRange: {
                DecodeAudioRange(job.startFrame, job.count, job.cancel);
            } break;
            }
        }
        catch (const std::exception& ex) {
            // Swallow exceptions to keep worker alive.
            // (Decoding errors are expected for some content and shouldn't crash the app.)
            LOG(std::string("Decode request failed: ") + ex.what());
        }
        catch (...) {
            LOG("Decode request failed: unknown native exception");
        }

        // Job finished (naturally or by cancellation). Loop to next job (if any).
    }
}

// ----------------------------- Decode helpers ----------------------------------

void Engine::DecodePlan(DecodePlanSpec& plan,
    const std::shared_ptr<std::atomic_bool>& cancelToken,
    int32_t fallbackStartFrame)
{
    bool   sentNullFlush = false;
    int32_t lastIdx = -1;

    while (!plan.IsFinished())
    {
        if (IsCancelled(cancelToken)) break;

        auto np = NextPacket();
        if (np == NextPacketResult::BREAK) {
            if (!sentNullFlush) {
                avcodec_send_packet(dec_ctx_, nullptr);
                sentNullFlush = true;
            }
            else {
                break;
            }
        }
        if (np == NextPacketResult::CONTINUE) continue;

        // Drain decoder
        for (;;)
        {
            if (IsCancelled(cancelToken)) break;

            int r = avcodec_receive_frame(dec_ctx_, frame_);
            if (r == AVERROR(EAGAIN) || r == AVERROR_EOF) break;
            if (r < 0) break;

            int64_t pts = (frame_->best_effort_timestamp != AV_NOPTS_VALUE)
                ? frame_->best_effort_timestamp
                : (frame_->pts != AV_NOPTS_VALUE ? frame_->pts : frame_->pkt_dts);

            int32_t thisIdx = keyframes_.PtsToFrameIndex(pts);
            if (thisIdx < 0)
                thisIdx = (lastIdx < 0) ? fallbackStartFrame : (lastIdx + 1);
            lastIdx = thisIdx;

            if (plan.WantsFrame(thisIdx))
            {
                const bool sentGpuFrame = DispatchGpuResidentFrameIfPossible(thisIdx, pts);
                if (!sentGpuFrame || open_options_.require_cpu_readable_frames) {
                    hwaccel_.DownloadIfHW(frame_);

                    // iPhone Dolby Vision (profile 8.4) carries an RPU on top of a
                    // plain HLG base layer; drop the DV side data so downstream only
                    // ever sees the base layer's own colorimetry.
                    av_frame_remove_side_data(frame_, AV_FRAME_DATA_DOVI_RPU_BUFFER);
                    av_frame_remove_side_data(frame_, AV_FRAME_DATA_DOVI_METADATA);

                    filter_graph_.BuildForFrameIfNeeded(vstream_, frame_, out_fmt_, rotation_deg_);
                    AVFrame* filt = filter_graph_.ApplyRotationIfNeeded(frame_);
                    if (filt)
                    {
                        PackedFrame pf = filter_graph_.RenderToPackedFrameFreeFilterFrame(
                            filt, thisIdx, pts, out_fmt_);

                        if (!IsCancelled(cancelToken)) {
                            DispatchPacked(thisIdx, pf);
                        }
                        else {
                            FreePackedPlanes(pf); // prevent leak on cancel
                        }
                    }
                }
                plan.OnFrameEmitted(thisIdx);
            }

            av_frame_unref(frame_);

            if (plan.IsFinished() || IsCancelled(cancelToken)) break;
        }
    }
}

bool Engine::DispatchGpuResidentFrameIfPossible(int32_t frameIndex, int64_t /*pts*/)
{
    if (!gpu_frame_cb_ || !open_options_.prefer_gpu_resident_frames || !hwaccel_.IsHardwareFrame(frame_)) {
        return false;
    }

    AVFrame* retained = av_frame_clone(frame_);
    if (!retained) {
        return false;
    }

    // D3D11VA prototype: FFmpeg stores ID3D11Texture2D* in data[0] and the
    // texture-array index in data[1]. Other hardware backends still receive the
    // owned AVFrame handle and a null/opaque texture payload.
    void* textureHandle = nullptr;
    int32_t textureArrayIndex = -1;
    if (static_cast<AVPixelFormat>(frame_->format) == AV_PIX_FMT_D3D11) {
        textureHandle = frame_->data[0];
        textureArrayIndex = static_cast<int32_t>(reinterpret_cast<intptr_t>(frame_->data[1]));
    }

    gpu_frame_cb_(
        this,
        frameIndex,
        static_cast<int32_t>(frame_->format),
        frame_->width,
        frame_->height,
        retained,
        textureHandle,
        textureArrayIndex);
    return true;
}

void Engine::DispatchPacked(int32_t frameIndex, PackedFrame& pf)
{
    if (!frame_cb_) {
        FreePackedPlanes(pf);
        return;
    }

    frame_cb_(
        this,
        frameIndex,
        static_cast<int32_t>(pf.fmt),
        pf.width,
        pf.height,
        pf.stride,
        pf.plane0, pf.plane0Size,
        pf.plane1, pf.plane1Size,
        pf.plane2, pf.plane2Size
    );

    FreePackedPlanes(pf);
}

void Engine::PerformSeekToPts(int32_t frame_index, int64_t pts, KeyFrameBookends bookends, bool exact)
{
    int64_t min = pts;
    int64_t max = -1;
    if (exact == false) {
        min = keyframes_.KeyframeIndexToPtsExact(bookends.before);
        max = keyframes_.KeyframeIndexToPtsExact(bookends.after);
        int64_t maxMax = keyframes_.FrameToPtsEstimate(info_.frame_count);
        if (min < 0) min = 0;
        if (max > maxMax) max = maxMax;
    }

    int ret = avformat_seek_file(
        fmt_ctx_,
        vstream_idx_,
        min,
        pts,
        max,
        AVSEEK_FLAG_BACKWARD);
    if (ret < 0) {
        ret = av_seek_frame(fmt_ctx_, vstream_idx_, pts, AVSEEK_FLAG_BACKWARD);
        if (ret < 0) return;
    }

    avformat_flush(fmt_ctx_);

    /*LOG("Seeking done to key frame with index: " + std::to_string(frame_index) +
        " (pts: " + std::to_string(min) + " > " + std::to_string(pts) + " > " + std::to_string(max) + ")");*/
}

NextPacketResult Engine::NextPacket()
{
    int r = av_read_frame(fmt_ctx_, pkt_);
    if (r < 0) {
        return NextPacketResult::BREAK;
    }

    if (pkt_->stream_index != vstream_idx_) {
        av_packet_unref(pkt_);
        return NextPacketResult::CONTINUE;
    }

    r = avcodec_send_packet(dec_ctx_, pkt_);
    av_packet_unref(pkt_);
    if (r < 0 && r != AVERROR(EAGAIN)) {
        return NextPacketResult::CONTINUE;
    }

    return NextPacketResult::SUCCESS;
}

// ----------------------------- Audio decode -------------------------------------

// Decodes audio for video frames [startFrame, startFrame + count), emitting one
// EngineAudioReadyCb per frame index once that frame's PTS window is fully decoded.
// A single decoded/resampled audio chunk commonly spans exactly one video frame's
// worth of time, but at high video frame rates (or unusual audio frame sizes) it can
// straddle more than one - the inner loop below splits such chunks across bucket
// boundaries by sample offset so every frame index still gets exactly the audio that
// belongs to it.
void Engine::DecodeAudioRange(int32_t startFrame, int32_t count, const std::shared_ptr<std::atomic_bool>& cancelToken)
{
    if (astream_idx_ < 0 || !adec_ctx_ || !swr_ctx_ || count <= 0) return;

    const double fps = info_.fps > 0.0 ? info_.fps : 30.0;
    const AVRational atb = astream_->time_base;

    std::vector<int64_t> bucketStartPts(static_cast<size_t>(count) + 1);
    for (int32_t i = 0; i <= count; ++i) {
        bucketStartPts[i] = AudioFrameStartPts(startFrame + i, fps, atb);
    }

    if (av_seek_frame(fmt_ctx_, astream_idx_, bucketStartPts[0], AVSEEK_FLAG_BACKWARD) < 0) return;
    avformat_flush(fmt_ctx_);
    avcodec_flush_buffers(adec_ctx_);

    std::vector<uint8_t> bucketBuf;
    int32_t bucketIdx = 0;
    bool sentNullFlush = false;
    uint8_t* resampled = nullptr;

    auto flushBucket = [&]() {
        DispatchAudio(startFrame + bucketIdx, bucketBuf.empty() ? nullptr : bucketBuf.data(), static_cast<int32_t>(bucketBuf.size()));
        bucketBuf.clear();
        ++bucketIdx;
    };

    while (!IsCancelled(cancelToken) && bucketIdx < count) {
        int r = av_read_frame(fmt_ctx_, pkt_);
        if (r < 0) {
            if (!sentNullFlush) {
                avcodec_send_packet(adec_ctx_, nullptr);
                sentNullFlush = true;
            }
            else {
                break;
            }
        }
        else {
            if (pkt_->stream_index != astream_idx_) {
                av_packet_unref(pkt_);
                continue;
            }
            int sret = avcodec_send_packet(adec_ctx_, pkt_);
            av_packet_unref(pkt_);
            if (sret < 0 && sret != AVERROR(EAGAIN)) continue;
        }

        for (;;) {
            if (IsCancelled(cancelToken) || bucketIdx >= count) break;

            int rr = avcodec_receive_frame(adec_ctx_, aframe_);
            if (rr == AVERROR(EAGAIN) || rr == AVERROR_EOF) break;
            if (rr < 0) break;

            const int64_t inPts = (aframe_->best_effort_timestamp != AV_NOPTS_VALUE)
                ? aframe_->best_effort_timestamp
                : (aframe_->pts != AV_NOPTS_VALUE ? aframe_->pts : bucketStartPts[bucketIdx]);
            const int inSamples = aframe_->nb_samples;

            const int maxOutSamples = swr_get_out_samples(swr_ctx_, inSamples);
            if (maxOutSamples > 0) {
                resampled = static_cast<uint8_t*>(av_realloc(resampled, static_cast<size_t>(maxOutSamples) * kOutBytesPerFrame));
            }

            const int outSamples = resampled
                ? swr_convert(swr_ctx_, &resampled, maxOutSamples, (const uint8_t**)aframe_->extended_data, inSamples)
                : 0;
            av_frame_unref(aframe_);

            if (outSamples <= 0) continue;

            int64_t sampleCursor = 0;
            while (sampleCursor < outSamples && bucketIdx < count) {
                const int64_t bucketStartOffset = av_rescale_q(bucketStartPts[bucketIdx] - inPts, atb, AVRational{ 1, kOutSampleRate });
                if (sampleCursor < bucketStartOffset) {
                    sampleCursor = std::min<int64_t>(outSamples, bucketStartOffset);
                    continue;
                }

                const int64_t bucketEndOffset = av_rescale_q(bucketStartPts[bucketIdx + 1] - inPts, atb, AVRational{ 1, kOutSampleRate });
                if (sampleCursor >= bucketEndOffset) {
                    flushBucket();
                    continue;
                }

                const int64_t samplesToCopy = std::min<int64_t>(outSamples, bucketEndOffset) - sampleCursor;
                const uint8_t* src = resampled + sampleCursor * kOutBytesPerFrame;
                bucketBuf.insert(bucketBuf.end(), src, src + samplesToCopy * kOutBytesPerFrame);
                sampleCursor += samplesToCopy;
            }
        }
    }

    // Flush whatever's left (e.g. trailing frames past the last decoded audio sample get an
    // empty chunk) unless the request was cancelled, in which case we discard silently -
    // matching how cancelled video requests drop their in-flight packed frame instead of
    // dispatching it.
    if (!IsCancelled(cancelToken)) {
        while (bucketIdx < count) flushBucket();
    }

    if (resampled) av_freep(&resampled);
}

std::vector<uint8_t> Engine::ApplyAudioPlaybackRate(const uint8_t* pcm, int32_t pcmSize) const
{
    if (!pcm || pcmSize <= 0) return {};

    const int32_t bytesPerAudioFrame = kOutBytesPerFrame;
    const int32_t inFrames = pcmSize / bytesPerAudioFrame;
    if (inFrames <= 0) return {};

    const double rate = (!std::isfinite(playback_rate_) || playback_rate_ <= 0.0) ? 1.0 : playback_rate_;
    if (std::abs(rate - 1.0) < 0.0001) {
        return std::vector<uint8_t>(pcm, pcm + pcmSize);
    }

    const int32_t outFrames = std::max<int32_t>(1, static_cast<int32_t>(std::llround(inFrames / rate)));
    std::vector<uint8_t> adjusted(static_cast<size_t>(outFrames) * bytesPerAudioFrame);

    for (int32_t outFrame = 0; outFrame < outFrames; ++outFrame) {
        const int32_t srcFrame = std::clamp(static_cast<int32_t>(std::floor(outFrame * rate)), 0, inFrames - 1);
        std::memcpy(adjusted.data() + static_cast<size_t>(outFrame) * bytesPerAudioFrame,
            pcm + static_cast<size_t>(srcFrame) * bytesPerAudioFrame,
            bytesPerAudioFrame);
    }

    return adjusted;
}

void Engine::DispatchAudio(int32_t frameIndex, const uint8_t* pcm, int32_t pcmSize)
{
    if (!audio_cb_) return;

    auto adjusted = ApplyAudioPlaybackRate(pcm, pcmSize);
    uint8_t* tmp = nullptr;
    if (!adjusted.empty()) {
        tmp = static_cast<uint8_t*>(av_malloc(adjusted.size()));
        if (tmp) std::memcpy(tmp, adjusted.data(), adjusted.size());
    }

    audio_cb_(this, frameIndex, kOutSampleRate, kOutChannels, tmp, tmp ? static_cast<int32_t>(adjusted.size()) : 0);

    if (tmp) av_free(tmp);
}
