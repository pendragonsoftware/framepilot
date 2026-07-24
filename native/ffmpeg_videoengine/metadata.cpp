#include "metadata.hpp"

static inline int64_t ms_from_tb(int64_t ts, AVRational tb) {
    return av_rescale_q(ts, tb, AVRational{ 1,1000 });
}

// ---- helpers: metadata lookup across stream & container ----
static const char* dict_get_any(AVDictionary* d, const char* const* keys, int n) {
    for (int i = 0; i < n; ++i) {
        if (auto* e = av_dict_get(d, keys[i], nullptr, 0)) {
            if (e->value && *e->value) return e->value;
        }
    }
    return nullptr;
}

static inline time_t vfs_timegm(struct tm* tm_utc) {
#if defined(_WIN32)
    return _mkgmtime(tm_utc);
#else
    return timegm(tm_utc);
#endif
}

// Create multiple normalized candidates and try av_parse_time first.
// If that fails, use a strict ISO-8601 parser that supports fractional seconds and TZ offsets.
static int64_t try_parse_creation_ms(const std::string& raw) {
    if (raw.empty()) return -1;

    // 1) Try FFmpeg's parser first (accepts many forms; returns microseconds).
    {
        int64_t us = 0;
        if (av_parse_time(&us, raw.c_str(), 1) == 0) return us / 1000;
        // common normalizations for av_parse_time:
        std::string t = raw;
        for (auto& c : t) if (c == ' ') c = 'T';
        if (av_parse_time(&us, t.c_str(), 1) == 0) return us / 1000;
        // strip TZ colon + pad ±HH -> ±HH00
        auto fix_tz = [](std::string s) {
            size_t p = s.find_last_of("+-");
            if (p != std::string::npos) {
                if (p + 3 < s.size() && s[p + 3] == ':') s.erase(p + 3, 1); // +HH:MM -> +HHMM
                if (s.size() == p + 3) s += "00";                       // +HH -> +HH00
            }
            return s;
        };
        t = fix_tz(t);
        if (av_parse_time(&us, t.c_str(), 1) == 0) return us / 1000;
        if (t.find_first_of("Z+-") == std::string::npos) {
            t.push_back('Z');
            if (av_parse_time(&us, t.c_str(), 1) == 0) return us / 1000;
        }
    }

    // 2) Strict ISO-8601 fallback: "YYYY-MM-DDTHH:MM:SS[.fffffffff][Z|±HH(:?)MM]"
    //    Example you gave: 2025-03-08T11:17:11.000000Z
    const char* s = raw.c_str();
    size_t len = raw.size();

    // Replace space with 'T' for simplicity
    std::string z = raw;
    for (auto& c : z) if (c == ' ') c = 'T';

    // Split date/time and tz
    // Find 'T'
    size_t tpos = z.find('T');
    if (tpos == std::string::npos) return -1;

    // Parse date
    if (tpos < 10) return -1;
    auto to_int = [](const std::string& s, size_t pos, size_t cnt, int& out)->bool {
        if (pos + cnt > s.size()) return false;
        int v = 0;
        for (size_t i = 0; i < cnt; i++) {
            char c = s[pos + i];
            if (!std::isdigit((unsigned char)c)) return false;
            v = v * 10 + (c - '0');
        }
        out = v; return true;
    };

    int Y = 0, M = 0, D = 0, h = 0, m = 0; int sec = 0;
    if (!to_int(z, 0, 4, Y)) return -1;
    if (z[4] != '-') return -1;
    if (!to_int(z, 5, 2, M)) return -1;
    if (z[7] != '-') return -1;
    if (!to_int(z, 8, 2, D)) return -1;

    // Parse time
    size_t timepos = tpos + 1;
    if (timepos + 8 > z.size()) return -1;
    if (!to_int(z, timepos + 0, 2, h)) return -1;
    if (z[timepos + 2] != ':') return -1;
    if (!to_int(z, timepos + 3, 2, m)) return -1;
    if (z[timepos + 5] != ':') return -1;
    if (!to_int(z, timepos + 6, 2, sec)) return -1;

    // Optional .fraction
    size_t p = timepos + 8;
    int64_t sub_ns = 0; // nanoseconds
    if (p < z.size() && z[p] == '.') {
        size_t fstart = ++p;
        size_t fcnt = 0;
        while (p < z.size() && std::isdigit((unsigned char)z[p]) && fcnt < 9) { p++; fcnt++; }
        // Convert up to 9 digits to nanoseconds (pad right with zeros)
        if (fcnt > 0) {
            int64_t frac = 0;
            for (size_t i = 0; i < fcnt; i++) frac = frac * 10 + (z[fstart + i] - '0');
            for (size_t i = fcnt; i < 9; i++) frac *= 10; // scale to ns
            sub_ns = frac;
        }
    }

    // Timezone: 'Z' or ±HH[:?]MM or none
    int tz_sign = 0, tz_h = 0, tz_m = 0;
    if (p < z.size()) {
        char c = z[p];
        if (c == 'Z' || c == 'z') {
            tz_sign = 0; tz_h = tz_m = 0; p++;
        }
        else if (c == '+' || c == '-') {
            tz_sign = (c == '+') ? +1 : -1;
            p++;
            // parse HH
            if (!to_int(z, p, 2, tz_h)) return -1; p += 2;
            // optional colon
            if (p < z.size() && z[p] == ':') p++;
            // optional MM
            if (p + 2 <= z.size() && std::isdigit((unsigned char)z[p])) {
                if (!to_int(z, p, 2, tz_m)) tz_m = 0;
                else p += 2;
            }
        }
    }

    // Build UTC time_t from Y-M-D h:m:s **assuming the components are local to the stated TZ**
    // Then adjust **to UTC** by *subtracting* the offset minutes (because 12:00+02:00 is 10:00Z).
    std::tm tm_utc{};
    tm_utc.tm_year = Y - 1900;
    tm_utc.tm_mon = M - 1;
    tm_utc.tm_mday = D;
    tm_utc.tm_hour = h;
    tm_utc.tm_min = m;
    tm_utc.tm_sec = sec;
    tm_utc.tm_isdst = 0;

    time_t tt = vfs_timegm(&tm_utc);
    if (tt == (time_t)-1) return -1;

    int offset_minutes = tz_sign * (tz_h * 60 + tz_m);
    // Convert to milliseconds since epoch (UTC)
    int64_t ms = (int64_t)tt * 1000;

    // Apply timezone offset: local clock time minus offset -> UTC
    ms -= (int64_t)offset_minutes * 60 * 1000;

    // Add fractional seconds (ns -> ms, rounded)
    if (sub_ns != 0) {
        ms += (sub_ns + 500000) / 1000000; // round to nearest ms
    }
    return ms;
}

// ISO6709 parser e.g. "+37.331-122.030+012.3/"
static bool parse_iso6709(const char* s, double& lat, double& lon, double& alt) {
    if (!s || !*s) return false;
    // Very tolerant split by last slash and signs
    // Pattern: ±lat ±lon (±alt)? '/'
    std::string z = s;
    if (!z.empty() && z.back() == '/') z.pop_back();
    // find transitions of '+' or '-' excluding the first char
    std::vector<size_t> pos;
    for (size_t i = 1; i < z.size(); ++i) if (z[i] == '+' || z[i] == '-') pos.push_back(i);
    // We expect either 1 (lon starts) or 2 (lon starts, alt starts) sign positions
    if (pos.size() < 1) return false;
    size_t p1 = pos[0];
    size_t p2 = pos.size() >= 2 ? pos[1] : std::string::npos;
    try {
        lat = std::stod(z.substr(0, p1));
        if (p2 == std::string::npos) {
            lon = std::stod(z.substr(p1));
            alt = std::numeric_limits<double>::quiet_NaN();
        }
        else {
            lon = std::stod(z.substr(p1, p2 - p1));
            alt = std::stod(z.substr(p2));
        }
        return true;
    }
    catch (...) { return false; }
}

static inline const char* pf_name(AVPixelFormat pf) {
    const char* n = av_get_pix_fmt_name(pf);
    return n ? n : "bgra";
}

FrameInfo* MetadataExtractor::retrieveFrameInfo(AVStream* stream, AVFormatContext* format)
{
    FrameInfo* frame_info = new FrameInfo();

    AVRational fr = av_guess_frame_rate(format, stream, nullptr);
    double fps = (fr.num && fr.den) ? (double)fr.num / fr.den : 0.0;
    frame_info->frame_rate = fps;

    int64_t duration_ms = 0;
    if (format->duration > 0) duration_ms = (format->duration * 1000LL) / AV_TIME_BASE;
    frame_info->duration_ms = duration_ms;

    // Estimate frame count
    int32_t frame_count;
    if (stream->nb_frames > 0) {
        frame_count =(int)stream->nb_frames;
    }
    else if (fps > 0 && duration_ms > 0) {
        frame_count = (int)std::llround((duration_ms / 1000.0) * fps);
    }
    else {
        frame_count = 0; // unknown
    }
    frame_info->frame_count = frame_count;

    return frame_info;
}

Timebase* MetadataExtractor::retrieveTimeBase(AVStream* stream)
{
    AVRational r = stream->time_base;
    Timebase* tb = new Timebase();
    tb->num = r.num;
    tb->den = r.den;
    return tb;
}

DeviceInfo MetadataExtractor::retrieveDeviceInfo(AVFormatContext* format)
{
    DeviceInfo info;  // default constructed

    if (!format) {
        return info;  // empty, has_data == false
    }

    AVDictionaryEntry* tag = nullptr;

    // device (common quicktime tags)
    if ((tag = av_dict_get(format->metadata, "com.apple.quicktime.make", nullptr, 0))) {
        if (tag->value && *tag->value) {
            info.make = tag->value;   // copied into std::string
            info.has_data = true;
        }
    }

    if ((tag = av_dict_get(format->metadata, "com.apple.quicktime.model", nullptr, 0))) {
        if (tag->value && *tag->value) {
            info.model = tag->value;  // copied into std::string
            info.has_data = true;
        }
    }

    return info;
}

int32_t MetadataExtractor::retrieveRotation(AVStream* stream, AVFormatContext* format) {
    int32_t rotation_deg = 0;

    static const char* const ROT_KEYS[] = { "rotate", "rotation" };
    if (stream) {
        const AVPacketSideData* sd = nullptr;
        int nb = 0;

        // 1) New API: side data lives on AVCodecParameters
        if (stream->codecpar && stream->codecpar->coded_side_data && stream->codecpar->nb_coded_side_data > 0) {
            sd = av_packet_side_data_get(stream->codecpar->coded_side_data,
                stream->codecpar->nb_coded_side_data,
                AV_PKT_DATA_DISPLAYMATRIX);
        }

        if (sd && sd->data && sd->size >= 9 * (int)sizeof(int32_t)) {
            // av_display_rotation_get expects a 3x3 int32 matrix
            double deg = -av_display_rotation_get(reinterpret_cast<const int32_t*>(sd->data));
            int r = (int)std::lround(std::fmod(deg + 360.0, 360.0));
            rotation_deg = r == 360 ? 0 : r;
        }

        // 2) Stream-level "rotate" or "rotation"
        if (const char* v = dict_get_any(stream->metadata, ROT_KEYS, (int)std::size(ROT_KEYS))) {
            int val = std::atoi(v);
            val = ((val % 360) + 360) % 360;
            if (val >= 315 || val < 45)   rotation_deg = 0;
            else if (val < 135)           rotation_deg = 90;
            else if (val < 225)           rotation_deg = 180;
            else                          rotation_deg = 270;
        }
    }

    // 2) Container-level rotate
    if (format) {
        if (const char* v = dict_get_any(format->metadata, ROT_KEYS, (int)std::size(ROT_KEYS))) {
            int val = std::atoi(v);
            val = ((val % 360) + 360) % 360;
            if (val >= 315 || val < 45)   rotation_deg = 0;
            else if (val < 135)           rotation_deg = 90;
            else if (val < 225)           rotation_deg = 180;
            else                          rotation_deg = 270;
        }
    }

    return rotation_deg;
}

int64_t MetadataExtractor::retrieveCreationTime(AVStream* stream, AVFormatContext* format) {
    int64_t creation_time_unix_ms = -1;

    auto pick_first = [](AVDictionary* d) -> const char* {
        if (!d) return nullptr;
        static const char* const keys[] = {
            "creation_time",
            "com.apple.quicktime.creationdate",
            "date"
        };
        for (auto k : keys) {
            if (auto* e = av_dict_get(d, k, nullptr, 0)) {
                if (e->value && *e->value) return e->value;
            }
        }
        return nullptr;
    };

    // Prefer stream tag, then format tag
    const char* raw = nullptr;
    if (stream) raw = pick_first(stream->metadata);
    if (!raw && format) raw = pick_first(format->metadata);

    if (raw) {
        // Try to parse robustly; if it fails, leave unix_ms == -1 but keep raw
        int64_t ms = try_parse_creation_ms(raw);
        if (ms >= 0) creation_time_unix_ms = ms;
    }

    return creation_time_unix_ms;
}

LocationInfo MetadataExtractor::retrieveLocation(AVStream* stream, AVFormatContext* format) {
    static const char* const LOC_KEYS[] = {
        "com.apple.quicktime.location.ISO6709",
        "location-eng",
        "location"
    };

    LocationInfo loc;

    const char* v = nullptr;

    // 1) Prefer stream-level tags
    if (stream) {
        v = dict_get_any(stream->metadata, LOC_KEYS, (int)std::size(LOC_KEYS));
    }

    // 2) Fall back to container-level tags
    if (!v && format) {
        v = dict_get_any(format->metadata, LOC_KEYS, (int)std::size(LOC_KEYS));
    }

    if (!v) {
        // no location metadata
        return loc; // valid = false
    }

    double lat = 0.0, lon = 0.0, alt = std::numeric_limits<double>::quiet_NaN();
    if (!parse_iso6709(v, lat, lon, alt)) {
        // metadata present but not in ISO6709 / parseable format
        return loc; // valid = false
    }

    loc.valid = true;
    loc.latitude = lat;
    loc.longitude = lon;
    loc.altitude = alt; // may be NaN if not provided in tag

    return loc;
}