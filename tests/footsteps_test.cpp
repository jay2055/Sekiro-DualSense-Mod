#include "../src/native/fmod_probe/footsteps.h"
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
    for (auto surface : {StepSurface::stone, StepSurface::wood, StepSurface::snow}) {
        auto material = render_pair(surface, StepSurface::none, 600);
        if (material != render_pair(surface, StepSurface::common, 600)) return 1;
        if (render_pair(StepSurface::none, surface, 600) !=
            render_pair(StepSurface::common, surface, 600)) return 2;
        if (*std::max_element(material.begin(), material.end()) < 0.01f) return 3;
        if (material == render_pair(surface, surface, 1200)) return 4;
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
    Footsteps fallback;
    Buffer fallbackL{}, fallbackR{};
    fallback.fallback(0.3f);
    fallback.submit(StepSurface::stone, 0.3f);
    fallback.mix(fallbackL.data(), fallbackR.data(), 6000);
    if (fallbackL != render_pair(StepSurface::common, StepSurface::none, 0, 0.3f * 1.5f)) return 12;
    Footsteps audioFirst;
    fallbackL.fill(0); fallbackR.fill(0);
    audioFirst.submit(StepSurface::stone, 0.3f);
    audioFirst.fallback(0.3f);
    audioFirst.mix(fallbackL.data(), fallbackR.data(), 6000);
    if (fallbackL != render_pair(StepSurface::stone, StepSurface::none, 0)) return 13;
    audioFirst.mix(fallbackL.data(), fallbackR.data(), 6000);
    if (!audioFirst.fallback(0.3f)) return 14;
    std::puts("Material, pairing, stereo, movement and mute checks passed.");
    return 0;
}
