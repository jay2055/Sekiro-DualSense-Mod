#pragma once
#include <cstdint>
#include "action_feedback.h"
#include "footsteps.h"

// Matches the six slider bytes and the priority flag in HapticsPanel.cs.
struct FeedbackProfile {
    uint64_t packed;
    enum Slider { Drink, Enhancement, Resurrection, Charge, Sen, Movement };
    float level(Slider slider) const {
        unsigned percent = (packed >> (8 * slider)) & 255;
        return percent > 100 ? 1.0f : percent / 100.0f;
    }
    float cueGain(unsigned cue) const {
        static constexpr Slider sliders[] = {Drink, Enhancement, Enhancement, Resurrection,
            Charge, Charge, Sen, Sen, Movement, Movement};
        return cue < 10 ? level(sliders[cue]) : 0;
    }
    float ambientGain(uint64_t now, uint64_t lastCombat) const {
        if (!(packed & (1ULL << 48)) || !lastCombat) return 1;
        uint64_t elapsed = now > lastCombat ? now - lastCombat : 0;
        if (elapsed < 320) return 0.35f;
        if (elapsed >= 580) return 1;
        return 0.35f + 0.65f * (elapsed - 320) / 260.0f;
    }
};

inline bool combat_cue(int idx) {
    return (idx >= 665 && idx <= 700) || idx == 408 || (idx >= 983 && idx <= 992) ||
        (idx >= 851 && idx <= 853) || idx == 330 || idx == 331 || idx == 401 || idx == 402;
}

// Both the game and standalone preview use the same one-shot renderer.
class FeedbackPreview {
    Footsteps steps;
    ActionFeedback actions;
    int cue = -1, elapsed = 0;
public:
    void start(int requested, float gain) {
        *this = {};
        if (requested < 0 || requested == LightningEnd || requested > 9 || gain <= 0) return;
        cue = requested;
        if (cue >= 8) steps.submit(cue == 8 ? StepSurface::stone : StepSurface::stomp, gain);
        else actions.start(cue, gain);
    }
    bool mix(float* left, float* right, int frames) {
        if (cue < 0) return false;
        if (cue == Lightning && elapsed >= 28800) {
            actions.start(LightningEnd, 1);
            cue = LightningEnd;
        }
        elapsed += frames;
        bool active = cue >= 8 ? steps.mix(left, right, frames) : actions.mix(left, right, frames);
        if (!active) cue = -1;
        return active;
    }
};
