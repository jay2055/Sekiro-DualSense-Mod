#include "../src/native/fmod_probe/footsteps.h"
#include "../src/native/fmod_probe/action_feedback.h"
#include "../src/native/fmod_probe/feedback_panel.h"
#include <array>
#include <algorithm>
#include <cmath>
#include <cstdio>

using Buffer = std::array<float, 6000>;

static Buffer render_pair(StepSurface first, StepSurface second, unsigned delay, float gain = 0.3f) {
    Footsteps steps;
    Buffer out{}, right{};
    steps.submit(first, gain);
    steps.mix(out.data(), right.data(), delay);
    steps.submit(second, gain);
    steps.mix(out.data() + delay, right.data() + delay, static_cast<unsigned>(out.size()) - delay);
    return out;
}

int main() {
    for (auto surface : {StepSurface::stone, StepSurface::ground, StepSurface::wood, StepSurface::snow}) {
        auto material = render_pair(surface, StepSurface::none, 600);
        if (material != render_pair(surface, StepSurface::common, 600)) return 1;
        if (render_pair(StepSurface::none, surface, 600) !=
            render_pair(StepSurface::common, surface, 600)) return 2;
        if (*std::max_element(material.begin(), material.end()) < 0.01f) return 3;
        if (material == render_pair(surface, surface, 1200)) return 4;
        if (material != render_pair(surface, StepSurface::common, 4800)) return 12;
    }
    auto generic = render_pair(StepSurface::common, StepSurface::none, 600);
    if (std::any_of(generic.begin(), generic.begin()+1680, [](float v){ return v != 0; })) return 5;
    if (*std::max_element(generic.begin(), generic.end()) < 0.01f) return 6;
    Footsteps muted;
    Buffer campfire{}, right{};
    campfire.fill(0.12f);
    auto before = campfire;
    muted.submit(StepSurface::wood, 0);
    if (muted.mix(campfire.data(), right.data(), static_cast<unsigned>(campfire.size())) || campfire != before) return 7;
    Footsteps stereo;
    Buffer left{};
    stereo.submit(StepSurface::stone, 0.3f);
    stereo.mix(left.data(), right.data(), 3000);
    stereo.submit(StepSurface::stone, 0.3f);
    stereo.mix(left.data()+3000, right.data()+3000, 3000);
    for (size_t i = 0; i < 3000; ++i)
        if (left[i] != right[i+3000] || right[i] != left[i+3000]) return 8;
    if (*std::max_element(left.begin(), left.begin()+3000) <
        5 * *std::max_element(right.begin(), right.begin()+3000)) return 9;
    auto takeoff = render_pair(StepSurface::takeoff, StepSurface::none, 0);
    auto stomp = render_pair(StepSurface::stomp, StepSurface::none, 0);
    auto landing = render_pair(StepSurface::landing, StepSurface::none, 0);
    if (takeoff == stomp || stomp == landing || takeoff == landing) return 10;
    auto wall = render_pair(StepSurface::wall, StepSurface::none, 0);
    if (wall == stomp || wall == landing) return 11;
    auto peak = [](const auto& s, int start, int end) {
        return *std::max_element(s.begin() + start, s.begin() + end);
    };
    if (peak(stomp, 2880, 3552) != 0 || peak(stomp, 3552, 5000) <= 0.05f ||
        peak(stomp, 3552, 5000) >= peak(stomp, 0, 2880)) return 20;
    // The impact must fit the final output stage even at full movement strength.
    for (float gain : {0.3f, 0.5f, 1.0f}) {
        auto wave = render_pair(StepSurface::stomp, StepSurface::none, 480, gain);
        float filtered = 0, outputPeak = 0;
        const float lpK = 1.0f - expf(-6.2831853f * 1200 / 48000);
        for (int i = 0; i < 2880; ++i) {
            filtered += (wave[i] - filtered) * lpK;
            outputPeak = std::max(outputPeak, fabsf(1.6f * filtered));
        }
        if (outputPeak < 0.9f || outputPeak >= 1.0f) return 28;
    }
    for (int id : {553, 554, 555, 556})
        if (step_surface(id) != StepSurface::ground) return 13;
    if (step_surface(67) != StepSurface::none) return 14;
    for (unsigned action = 0; action < 2; ++action) {
        const int lengths[] = {28800, 5520};
        std::array<float, 28800> l{}, r{};
        ActionFeedback feedback;
        feedback.start(action, 1);
        if (!feedback.mix(l.data(), r.data(), lengths[action]) || l != r) return 15;
        if (*std::max_element(l.begin(), l.end()) < 0.1f) return 16;
        if (feedback.mix(l.data(), r.data(), 1)) return 17;
        if (action == 0 && (*std::max_element(l.begin(), l.begin()+480) > 0.02f ||
            *std::max_element(l.begin()+9000, l.begin()+11600) < 0.50f ||
            *std::max_element(l.begin()+28000, l.end()) > 0.02f)) return 18;
        if (action == 1 && (*std::max_element(l.begin(), l.begin()+1200) < 0.58f ||
            std::any_of(l.begin()+1200, l.begin()+4320, [](float x){return x != 0.0f;}) ||
            !std::equal(l.begin(), l.begin()+1200, l.begin()+4320))) return 19;
    }
    for (auto cue : {Confetti, Revive, Lightning, Coin, Coins}) {
        std::array<float, 24576> l{}, r{};
        ActionFeedback feedback;
        feedback.start(cue, 1);
        feedback.mix(l.data(), r.data(), 4800);
        if (cue == Lightning) feedback.start(LightningEnd, 1);
        feedback.mix(l.data()+4800, r.data()+4800, 19776);
        if (peak(l, 0, 4800) <= 0.02f) return 21;
        if (cue == Confetti && (peak(l, 2000, 5000) <= peak(r, 2000, 5000) ||
            peak(r, 11500, 14500) <= peak(l, 11500, 14500))) return 22;
        if (cue == Revive && (peak(l, 5000, 17000) != 0 || 1.6f * peak(l, 17472, 24000) >= 1 ||
            peak(l, 17472, 24000) < peak(l, 0, 4800))) return 23;
        if (cue == Lightning && (peak(l, 0, 1000) <= peak(r, 0, 1000) ||
            peak(r, 4000, 4800) <= peak(l, 4000, 4800) || peak(l, 5184, 24576) != 0)) return 24;
        if (cue == Coin && peak(l, 1200, 24576) != 0) return 25;
        if (cue == Coins && (peak(l, 1200, 2208) != 0 || peak(l, 2208, 3408) < 0.1f ||
            peak(l, 4416, 5616) < 0.1f)) return 26;
        if (feedback.mix(l.data(), r.data(), 1)) return 27;
    }
    FeedbackProfile profile{0x00011e46505a6450ULL};
    if (profile.cueGain(Gourd) != 0.80f || profile.cueGain(Confetti) != profile.cueGain(Buff) ||
        profile.cueGain(Revive) != 0.90f || profile.cueGain(Lightning) != 0.80f ||
        profile.cueGain(Coin) != 0.70f || profile.cueGain(9) != 0.30f) return 29;
    if (!combat_cue(671) || !combat_cue(408) || combat_cue(428) || combat_cue(60) ||
        profile.ambientGain(500, 0) != 1 || profile.ambientGain(600, 500) != 0.35f ||
        profile.ambientGain(950, 500) <= 0.35f || profile.ambientGain(1080, 500) != 1 ||
        FeedbackProfile{0}.ambientGain(600, 500) != 1) return 30;
    for (int cue : {0, 1, 2, 3, 4, 6, 7, 8, 9}) {
        FeedbackPreview preview;
        preview.start(cue, profile.cueGain(cue));
        std::array<float, 480> l{}, r{};
        int blocks = 0;
        while (preview.mix(l.data(), r.data(), 480)) {
            if (++blocks > 65) return 31;
        }
        if (!blocks || (cue == Lightning && blocks != 61)) return 32;
        preview.start(cue, 0);
        if (preview.mix(l.data(), r.data(), 480)) return 33;
    }
    std::puts("Material, stereo, movement, actions, preview, settings and combat priority checks passed.");
    return 0;
}
