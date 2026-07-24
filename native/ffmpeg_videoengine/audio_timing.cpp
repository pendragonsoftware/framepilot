#include "audio_timing.hpp"
#include <cmath>

extern "C" {
#include <libavutil/avutil.h>
#include <libavutil/mathematics.h>
}

int64_t AudioFrameStartPts(int32_t frameIndex, double videoFps, AVRational timebase)
{
    if (videoFps <= 0.0 || timebase.den == 0) return 0;

    const double seconds = static_cast<double>(frameIndex) / videoFps;
    const int64_t microseconds = static_cast<int64_t>(llround(seconds * AV_TIME_BASE));
    return av_rescale_q(microseconds, AVRational{ 1, AV_TIME_BASE }, timebase);
}
