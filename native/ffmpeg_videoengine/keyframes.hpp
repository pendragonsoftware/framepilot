#pragma once
#include <string>
#include <functional>
extern "C" {
#include <libavformat/avformat.h>
}

struct VFS_VideoInfo;
struct KFPoint {
    int64_t pts;       // keyframe pts (stream time_base)
    int32_t frameIdx;  // estimated frame index at that pts
};
struct KeyFrameBookends {
    int32_t before;
    int32_t after;
    int64_t beforePts;
    int64_t afterPts;
};

class Keyframes {
public:
    Keyframes();
    Keyframes(VFS_VideoInfo* video_info);
    ~Keyframes();
    void BuildPtsToKeyframeMappings(AVFormatContext* fmt_ctx,
        int vstream_idx,
        AVStream* vstream,
        int max_keys = 5000);
    size_t GetKeyframeCount();
    void GetKeyframePtsMappings(int64_t* pts_out, int32_t* frame_out);
    int32_t PtsToFrameIndex(int64_t pts) const;
    int64_t KeyframeIndexToPtsExact(int32_t keyIdx) const;
    int64_t FrameToPtsEstimate(int32_t frame_index) const;
    int GetKeyFrameIndexForFrameIndex(int32_t frame_index) const;
    KeyFrameBookends GetKeyFrameBookendsForKeyFrameIndex(int32_t frame_index) const;
private:
    std::vector<KFPoint> kf_points_; // sorted by pts
    std::unordered_map<int64_t, int32_t> kf_pts_to_frame_;
    VFS_VideoInfo*    video_info_;
};