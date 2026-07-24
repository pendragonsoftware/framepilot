#pragma once
#include <cstdint>

extern "C" {
#include <libavutil/rational.h>
}

// Returns the PTS, in `timebase`, at which video frame `frameIndex` begins. Frame
// `frameIndex` owns the audio in [AudioFrameStartPts(idx, ...), AudioFrameStartPts(idx+1, ...)).
int64_t AudioFrameStartPts(int32_t frameIndex, double videoFps, AVRational timebase);
