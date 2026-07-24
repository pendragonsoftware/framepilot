#include "decodeplan.hpp"
#include <algorithm>
#include <cmath>

DecodePlanSpec DecodePlanSpec::BurstRange(int32_t start_frame, int32_t burst_count)
{
    DecodePlanSpec spec = DecodePlanSpec();
    spec.mode = DecodeMode::BurstRange;
    spec.burstStartFrame = start_frame;
    spec.burstCount = burst_count;
    spec.burstFramesEmitted = 0;
    return spec;
}

DecodePlanSpec DecodePlanSpec::PickSetForward(const int32_t* pick_list, int32_t pick_list_count)
{
    DecodePlanSpec spec = DecodePlanSpec();
    spec.mode = DecodeMode::PickSetForward;
    spec.pickList = pick_list;
    spec.pickListCount = pick_list_count;
    spec.pickNextIdx = 0;
    return spec;
}

DecodePlanSpec DecodePlanSpec::PickSetForwardSortedUnique(std::vector<int32_t> picks) {
    std::sort(picks.begin(), picks.end());
    picks.erase(std::unique(picks.begin(), picks.end()), picks.end());

    DecodePlanSpec spec;
    spec.mode = DecodeMode::PickSetForward;
    spec.ownedPick = std::move(picks);
    spec.pickList = spec.ownedPick.data();
    spec.pickListCount = static_cast<int32_t>(spec.ownedPick.size());
    spec.pickNextIdx = 0;
    return spec;
}

DecodePlanSpec DecodePlanSpec::SingleExactFrame(int32_t target_frame)
{
    DecodePlanSpec spec = DecodePlanSpec();
    spec.mode = DecodeMode::SingleExactFrame;
    spec.singleTargetFrame = target_frame;
    spec.singleDone = false;
    return spec;
}

bool DecodePlanSpec::WantsFrame(int32_t decodedFrameIdx) const
{
    switch (mode)
    {
    case DecodeMode::BurstRange:
    {
        if (decodedFrameIdx < burstStartFrame) return false;
        int32_t maxWanted = burstStartFrame + burstCount - 1;
        if (decodedFrameIdx > maxWanted) return false;
        // We only want frames we haven't already emitted, but
        // we'll guard that with burstFramesEmitted logic outside.
        return true;
    }

    case DecodeMode::PickSetForward:
    {
        if (pickNextIdx >= pickListCount) return false; // nothing left
        int32_t desired = pickList[pickNextIdx];
        return decodedFrameIdx == desired;
    }

    case DecodeMode::SingleExactFrame:
        if (singleDone) return false;
        return decodedFrameIdx == singleTargetFrame;
    }

    return false;
}

void DecodePlanSpec::OnFrameEmitted(int32_t decodedFrameIdx)
{
    switch (mode)
    {
    case DecodeMode::BurstRange:
        burstFramesEmitted++;
        break;

    case DecodeMode::PickSetForward:
        // We only emit if decodedFrameIdx == pickList[pickNextIdx], so advance:
        if (pickNextIdx < pickListCount && pickList[pickNextIdx] == decodedFrameIdx)
            pickNextIdx++;
        break;

    case DecodeMode::SingleExactFrame:
        if (decodedFrameIdx == singleTargetFrame)
            singleDone = true;
        break;
    }
}

bool DecodePlanSpec::IsFinished() const
{
    switch (mode)
    {
    case DecodeMode::BurstRange:
        return burstFramesEmitted >= burstCount;

    case DecodeMode::PickSetForward:
        return pickNextIdx >= pickListCount;

    case DecodeMode::SingleExactFrame:
        return singleDone;

    default:
        return true;
    }
}

bool DecodePlanSpec::DidFindSingle() const
{
    return singleDone;
}