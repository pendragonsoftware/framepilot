#include "keyframes.hpp"
#include "engine.hpp"
#include "logger.hpp"
#include <algorithm>

Keyframes::Keyframes() {
    video_info_ = nullptr;
}
Keyframes::Keyframes(VFS_VideoInfo* video_info) {
    video_info_ = video_info;
}

Keyframes::~Keyframes() {

}

void Keyframes::BuildPtsToKeyframeMappings(AVFormatContext* fmt_ctx,
    int vstream_idx,
    AVStream* vstream,
    int max_keys)
{
    kf_pts_to_frame_.clear();
    kf_points_.clear();

    if (!fmt_ctx || vstream_idx < 0 || !vstream || video_info_->fps <= 0.0) return;

    av_seek_frame(fmt_ctx, vstream_idx, 0, AVSEEK_FLAG_BACKWARD);

    AVPacket* pkt = av_packet_alloc();
    if (!pkt) return;

    int keys = 0;
    AVRational tb = vstream->time_base;

    while (keys < max_keys) {
        int ret = av_read_frame(fmt_ctx, pkt);
        if (ret < 0) { av_packet_unref(pkt); break; }

        if (pkt->stream_index == vstream_idx) {
            if (pkt->flags & AV_PKT_FLAG_KEY) {
                int64_t ts = (pkt->pts != AV_NOPTS_VALUE) ? pkt->pts : pkt->dts;
                if (ts != AV_NOPTS_VALUE) {
                    double seconds = av_q2d(tb) * (ts - video_info_->start_time_pts);
                    int est_index = (int)std::llround(seconds * video_info_->fps);

                    kf_pts_to_frame_[ts] = est_index;
                    ++keys;
                }
            }
        }

        av_packet_unref(pkt);
    }

    av_packet_free(&pkt);

    // Rewind demuxer since we moved it
    av_seek_frame(fmt_ctx, vstream_idx, 0, AVSEEK_FLAG_BACKWARD);

    // Build sorted vector for interval math
    kf_points_.reserve(kf_pts_to_frame_.size());
    for (const auto& kv : kf_pts_to_frame_) {
        KFPoint p;
        p.pts = kv.first;
        p.frameIdx = kv.second;
        kf_points_.push_back(p);
    }

    std::sort(kf_points_.begin(), kf_points_.end(),
        [](const KFPoint& a, const KFPoint& b) {
        return a.pts < b.pts;
    });
}

size_t Keyframes::GetKeyframeCount() { return kf_pts_to_frame_.size(); }

void Keyframes::GetKeyframePtsMappings(int64_t* pts_out, int32_t* frame_out)
{
    if (!pts_out || !frame_out) return;

    std::vector<std::pair<int64_t, int32_t>> kv;
    kv.reserve(kf_pts_to_frame_.size());
    for (const auto& it : kf_pts_to_frame_) kv.emplace_back(it.first, it.second);

    std::sort(kv.begin(), kv.end(),
        [](auto& a, auto& b) { return a.first < b.first; });

    int i = 0;
    for (const auto& p : kv)
    {
        pts_out[i] = p.first;
        frame_out[i] = p.second;
        ++i;
    }
}

int32_t Keyframes::PtsToFrameIndex(int64_t pts) const
{
    if (pts == AV_NOPTS_VALUE || video_info_->fps <= 0.0) return -1;
    if (kf_points_.empty()) return -1;

    // 1. If there's only one keyframe known, fall back to simple time->frame
    if (kf_points_.size() == 1) {
        // frame ~= time_seconds * fps
        AVRational tb{ video_info_->timebase_num, video_info_->timebase_den };
        double sec = av_q2d(tb) * (pts - video_info_->start_time_pts);
        return (int32_t)std::llround(sec * video_info_->fps);
    }

    // 2. Binary search for the interval [i, i+1] such that
    //    kf_points_[i].pts <= pts <= kf_points_[i+1].pts
    // We'll do a manual lower_bound-like walk.

    // If before first keyframe pts, clamp to first
    if (pts <= kf_points_.front().pts) {
        return kf_points_.front().frameIdx;
    }

    // If after last keyframe pts, extrapolate from last segment
    if (pts >= kf_points_.back().pts) {
        const KFPoint& last = kf_points_[kf_points_.size() - 1];
        const KFPoint& prev = kf_points_[kf_points_.size() - 2];

        int64_t dPts = last.pts - prev.pts;
        int32_t dFrm = last.frameIdx - prev.frameIdx;

        if (dPts <= 0 || dFrm <= 0) {
            // fallback to naive time-based estimate
            AVRational tb{ video_info_->timebase_num, video_info_->timebase_den };
            double sec = av_q2d(tb) * (pts - video_info_->start_time_pts);
            return (int32_t)std::llround(sec * video_info_->fps);
        }

        // extrapolate using same slope
        double frac = double(pts - last.pts) / double(dPts);
        double est = double(last.frameIdx) + frac * double(dFrm);
        if (est < 0) est = 0;
        return (int32_t)std::llround(est);
    }

    // Otherwise, find the two bounding keyframes
    // We can do linear search for now since keyframe count is small.
    // (You can optimize to binary search later.)
    for (size_t i = 0; i + 1 < kf_points_.size(); ++i) {
        const KFPoint& a = kf_points_[i];
        const KFPoint& b = kf_points_[i + 1];

        if (pts >= a.pts && pts <= b.pts) {
            int64_t dPts = b.pts - a.pts;
            int32_t dFrm = b.frameIdx - a.frameIdx;

            if (dPts <= 0 || dFrm < 0) {
                // degenerate? fall back to nearest anchor
                // pick closer of a or b
                int64_t distA = std::llabs(pts - a.pts);
                int64_t distB = std::llabs(pts - b.pts);
                return (distA <= distB) ? a.frameIdx : b.frameIdx;
            }

            double frac = double(pts - a.pts) / double(dPts);
            double est = double(a.frameIdx) + frac * double(dFrm);

            // Safety clamp: can't go backwards relative to a.frameIdx
            if (est < a.frameIdx) est = (double)a.frameIdx;

            return (int32_t)std::llround(est);
        }
    }

    // If we somehow didn't return inside the loop, fallback to naive
    AVRational tb{ video_info_->timebase_num, video_info_->timebase_den };
    double sec = av_q2d(tb) * (pts - video_info_->start_time_pts);
    return (int32_t)std::llround(sec * video_info_->fps);
}

int64_t Keyframes::KeyframeIndexToPtsExact(int32_t keyIdx) const {
    for (const auto& kv : kf_pts_to_frame_) {
        if (kv.second == keyIdx) return kv.first; // kv.first is exact PTS in stream time_base
    }
    return -1;
}

int64_t Keyframes::FrameToPtsEstimate(int32_t frame_index) const {
    if (video_info_->fps <= 0) return AV_NOPTS_VALUE;
    double sec = frame_index / video_info_->fps;
    AVRational tb{ video_info_->timebase_num, video_info_->timebase_den };
    return (int64_t)std::llround(sec / av_q2d(tb)) + video_info_->start_time_pts;
}

int Keyframes::GetKeyFrameIndexForFrameIndex(int32_t frame_index) const {
    // Find a keyframe index <= target; fall back to estimate
    int best = 0;
    if (!kf_pts_to_frame_.empty()) {
        for (const auto& kv : kf_pts_to_frame_) {
            if (kv.second <= frame_index && kv.second >= best) best = kv.second;
        }
    }
    else {
        // Rough GOP of 60
        best = (frame_index / 60) * 60;
    }
    return best;
}

KeyFrameBookends Keyframes::GetKeyFrameBookendsForKeyFrameIndex(int32_t frame_index) const {
    if (kf_pts_to_frame_.empty())
        throw std::runtime_error("No keyframe data available");

    // Build a sorted list of (frame index, pts) from the unordered map.
    std::vector<std::pair<int32_t, int64_t>> sorted;
    sorted.reserve(kf_pts_to_frame_.size());
    for (const auto& kv : kf_pts_to_frame_) {
        sorted.emplace_back(kv.second, kv.first); // (frameIndex, pts)
    }

    std::sort(sorted.begin(), sorted.end(),
        [](const auto& a, const auto& b) { return a.first < b.first; });

    // Find the given keyframe index in the sorted list.
    auto it = std::find_if(sorted.begin(), sorted.end(),
        [frame_index](const auto& kv) { return kv.first == frame_index; });

    if (it == sorted.end()) {
        throw std::runtime_error("Frame index " + std::to_string(frame_index) +
            " is not a known keyframe index");
    }


    // If this is the first keyframe, return -1.
    int32_t prev = -1;
    int64_t prevPts = -1;
    if (it != sorted.begin()) {
        prev = std::prev(it)->first;
        prevPts = std::prev(it)->second;
    }

    // If this is the last keyframe, return -1.
    int32_t next = -1;
    int64_t nextPts = -1;
    auto nit = std::next(it);
    if (nit != sorted.end()) {
        next = std::next(it)->first;
        nextPts = std::next(it)->second;
    }

    return { prev, next, prevPts, nextPts };
}