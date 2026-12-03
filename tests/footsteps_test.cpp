#include "../src/native/fmod_probe/footsteps.h"
#include <array>
#include <algorithm>
#include <cmath>
#include <cstdio>

using Buffer = std::array<float, 6000>;

static Buffer render_pair(StepSurface first, StepSurface second, unsigned delay) {
    Footsteps steps;
    Buffer out{};
    steps.submit(first, 0.3f);
    steps.mix(out.data(), delay);
    steps.submit(second, 0.3f);
    steps.mix(out.data() + delay, static_cast<unsigned>(out.size()) - delay);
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
    Buffer campfire{};
    campfire.fill(0.12f);
    auto before = campfire;
    muted.submit(StepSurface::wood, 0);
    if (muted.mix(campfire.data(), static_cast<unsigned>(campfire.size())) || campfire != before) return 7;
    std::puts("Footstep material, pairing, cadence and mute checks passed.");
    return 0;
}
