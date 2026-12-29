#pragma once
#include <cmath>
#include <cstdint>

enum class StepSurface { none, common, stone, ground, wood, snow, takeoff, stomp, landing, wall };

inline StepSurface step_surface(int idx) {
    if (idx >= 60 && idx <= 64) return StepSurface::common;
    if (idx >= 476 && idx <= 486) return StepSurface::stone;
    if (idx >= 553 && idx <= 556) return StepSurface::ground;
    if (idx >= 579 && idx <= 582) return StepSurface::wood;
    if (idx >= 629 && idx <= 632) return StepSurface::snow;
    return StepSurface::none;
}

// Driven by the 48 kHz haptic render clock. The caller serializes submit and mix.
class Footsteps {
    static constexpr unsigned pairFrames = 1680; // 35 ms
    static constexpr unsigned lateCommonFrames = 7200; // 150 ms
    struct Step {
        StepSurface surface = StepSurface::none;
        uint64_t arrival = 0, start = 0;
        float gain = 0;
        bool paired = false;
        bool left = false;
    };
    Step slots[16]{};
    uint64_t now = 0;
    uint64_t lastMaterial = 0;
    bool materialSeen = false;
    bool nextLeft = true;

public:
    void submit(StepSurface surface, float gain) {
        if (surface == StepSurface::none || gain <= 0) return;
        const bool foot = surface <= StepSurface::snow;
        if (surface == StepSurface::common && materialSeen && now - lastMaterial < lateCommonFrames) return;
        Step* freeSlot = nullptr;
        Step* partner = nullptr;
        for (Step& step : slots) {
            if (step.surface == StepSurface::none) {
                if (!freeSlot) freeSlot = &step;
            } else if (!step.paired && surface <= StepSurface::snow && step.surface <= StepSurface::snow &&
                       now - step.arrival <= pairFrames &&
                       (surface == StepSurface::common) != (step.surface == StepSurface::common) &&
                       (!partner || step.arrival < partner->arrival)) {
                partner = &step;
            }
        }
        if (partner) {
            partner->paired = true;
            if (surface != StepSurface::common) {
                partner->surface = surface;
                partner->gain = gain;
                partner->start = now;
            }
        } else if (freeSlot) {
            *freeSlot = {surface, now, now + (surface == StepSurface::common ? pairFrames : 0), gain, false, nextLeft};
            if (foot) nextLeft = !nextLeft;
        } else {
            return;
        }
        if (foot && surface != StepSurface::common) {
            materialSeen = true;
            lastMaterial = now;
        }
    }

    bool mix(float* left, float* right, unsigned count) {
        const uint64_t end = now + count;
        bool mixed = false;
        for (Step& step : slots) {
            if (step.surface == StepSurface::none) continue;
            unsigned frames = 1440;
            float hz = 132.0f, level = 0.31f;
            switch (step.surface) {
                case StepSurface::stone: frames = 1344; hz = 160; level = 0.46f; break;
                case StepSurface::ground: frames = 1536; hz = 138; level = 0.4f; break;
                case StepSurface::wood: frames = 1632; hz = 124; level = 0.39f; break;
                case StepSurface::snow: frames = 1920; hz = 96; level = 0.31f; break;
                case StepSurface::takeoff: frames = 2304; hz = 104; level = 0.37f; break;
                case StepSurface::stomp: frames = 6720; hz = 92; level = 1.25f; break;
                case StepSurface::landing: frames = 3840; hz = 73; level = 0.54f; break;
                case StepSurface::wall: frames = 2976; hz = 158; level = 0.79f; break;
                default: break;
            }
            const uint64_t finish = step.start + frames;
            const uint64_t from = now > step.start ? now : step.start;
            const uint64_t until = end < finish ? end : finish;
            for (uint64_t t = from; t < until; ++t) {
                float age = static_cast<float>(t - step.start);
                float length = static_cast<float>(frames), pitch = hz, amplitude = level;
                if (step.surface == StepSurface::stomp) {
                    length = 2880;
                    if (age >= 3552) {
                        age -= 3552;
                        length = 3168;
                        pitch = 136 + 18 * age / length;
                        amplitude = 0.55f;
                    } else if (age >= length) continue;
                }
                float attack = age < 48 ? age / 48 : 1.0f;
                float tail = 1.0f - age / length;
                float phase = age * pitch * (6.2831853f / 48000.0f);
                float value = 3.2f * step.gain * amplitude * attack * tail * tail *
                    (sinf(phase) + 0.25f * tail * sinf(2.0f * phase));
                // Round off just the impact peaks below 0.62, leaving room for 1.6x output gain.
                if (step.surface == StepSurface::stomp && t - step.start < 2880) {
                    float excess = fabsf(value) - 0.49f;
                    if (excess > 0) value = copysignf(0.49f + excess / (1 + excess / 0.13f), value);
                }
                bool foot = step.surface <= StepSurface::snow;
                left[t - now] += value * (foot && !step.left ? 0.14f : 1.0f);
                right[t - now] += value * (foot && step.left ? 0.14f : 1.0f);
            }
            mixed |= from < until;
            if (end >= finish) step = {};
        }
        now = end;
        return mixed;
    }
};
