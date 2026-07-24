#pragma once
#include <string>
#include <vector>
#include <functional>
#include <limits>
#include <cmath>
extern "C" {
#include <libavformat/avformat.h>
#include <libavutil/imgutils.h>
#include <libavutil/display.h>
#include <libavutil/parseutils.h>
}

struct Timebase {
    int32_t num;
    int32_t den;
};

struct DeviceInfo {
    bool has_data = false;
    std::string make;
    std::string model;
}; 

struct FrameInfo {
    double frame_rate;
    int32_t frame_count;
    int64_t duration_ms;
};

struct LocationInfo
{
    bool valid = false;  // true if we successfully parsed at least lat & lon
    double latitude = std::numeric_limits<double>::quiet_NaN();
    double longitude = std::numeric_limits<double>::quiet_NaN();
    double altitude = std::numeric_limits<double>::quiet_NaN(); // may be NaN if not present
};

class MetadataExtractor {
public:
    static FrameInfo* retrieveFrameInfo(AVStream* stream, AVFormatContext* format);
    static Timebase* retrieveTimeBase(AVStream* stream);
    static DeviceInfo retrieveDeviceInfo(AVFormatContext* format);
    static int32_t retrieveRotation(AVStream* stream, AVFormatContext* format);
    static int64_t retrieveCreationTime(AVStream* stream, AVFormatContext* format);
    static LocationInfo  retrieveLocation(AVStream* stream, AVFormatContext* format);
};