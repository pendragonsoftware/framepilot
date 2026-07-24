#pragma once
#include <atomic>
#include <vector>

enum class DecodeMode {
    BurstRange,        // emit [startFrame .. startFrame+count-1], in order
    PickSetForward,    // emit only a known ascending set of frames
    SingleExactFrame   // emit exactly targetFrame and then stop
};

class DecodePlanSpec {
public:
    static DecodePlanSpec BurstRange(int32_t start_frame, int32_t burst_count);
    static DecodePlanSpec PickSetForward(const int32_t* pick_list, int32_t pick_list_count);
    static DecodePlanSpec PickSetForwardSortedUnique(std::vector<int32_t> picks);
    static DecodePlanSpec SingleExactFrame(int32_t target_frame);
    bool WantsFrame(int32_t decodedFrameIdx) const;
    void OnFrameEmitted(int32_t decodedFrameIdx);
    bool IsFinished() const;
    bool DidFindSingle() const;
private:
    DecodeMode mode;

    // For BurstRange:
    int32_t burstStartFrame = -1;
    int32_t burstCount = 0;
    int32_t burstFramesEmitted = 0; // internal state we update in the loop

    // For PickSetForward:
    // sorted unique ascending list of target frames we still want
    const int32_t* pickList = nullptr;
    int32_t pickListCount = 0;
    int32_t pickNextIdx = 0; // internal cursor into pickList

    std::vector<int32_t> ownedPick;

    // For SingleExactFrame:
    int32_t singleTargetFrame = -1;
    bool singleDone = false; // internal state we update in the loop
};