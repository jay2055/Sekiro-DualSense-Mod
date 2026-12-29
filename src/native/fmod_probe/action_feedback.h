#pragma once
#include <cmath>

// Numeric values are the worker's ActionCue IPC channels. Render clock is 48 kHz.
enum ActionChannel : unsigned { Gourd, Buff, Confetti, Revive, Lightning, LightningEnd, Coin, Coins, ActionCount };

class ActionFeedback {
    struct Voice { int age = -1; float gain = 0; };
    Voice voices[ActionCount];
    int lightningFade = -1;
    static constexpr int gourdFrames = 28800; // 600 ms
    static constexpr int tapFrames = 1200, secondStart = 4320;

    // Smooth at both edges, including when a pulse ends inside a render block.
    static float pulse(int age, int length, int rise, float hz, float level) {
        if (age < 0 || age >= length) return 0;
        const float edge = age < rise ? float(age) / rise : float(length - age) / (length - rise);
        const float envelope = edge * edge * (3.0f - 2.0f * edge);
        return level * envelope * sinf(age * (6.2831853f / 48000.0f) * hz);
    }
public:
    void start(unsigned action, float gain) {
        if (action == LightningEnd) {
            if (voices[Lightning].age >= 0 && lightningFade < 0) lightningFade = 384;
            return;
        }
        if (action >= ActionCount || gain <= 0) return;
        if (action == Lightning) lightningFade = -1;
        // New deposits during an audible coin train are already represented by its taps.
        if (action == Coins && voices[Coins].age >= 0) return;
        voices[action] = {0, gain};
    }
    bool mix(float* left, float* right, int frames) {
        bool active = false;
        static constexpr int durations[] = {gourdFrames, secondStart + tapFrames, 16800, 24192, 96000, 0, 1200, 5616};
        for (unsigned action = 0; action < ActionCount; ++action) {
            Voice& v = voices[action];
            if (v.age < 0) continue;
            const int duration = durations[action];
            for (int i = 0; i < frames && v.age < duration; ++i, ++v.age) {
                float sample = 0.0f;
                float l = 1, r = 1;
                if (action == Gourd)
                    sample = pulse(v.age, duration, duration / 2, 58.0f, 0.61f);
                else if (action == Buff) {
                    const int age = v.age >= secondStart ? v.age - secondStart : v.age;
                    if (age < tapFrames) {
                        // A 1 ms edge avoids a click without softening the two distinct taps.
                        float edge = age < 48 ? age / 48.0f :
                            (age > tapFrames - 48 ? (tapFrames - age) / 48.0f : 1.0f);
                        sample = 0.61f * edge * sinf(age * (6.2831853f / 48000.0f) * 170.0f);
                    }
                } else if (action == Confetti) {
                    float pan = float(v.age) / duration;
                    l = 1.0f - 0.85f * pan;
                    r = 0.15f + 0.85f * pan;
                    sample = pulse(v.age, duration, duration / 2, 108, 0.63f);
                } else if (action == Revive) {
                    sample = pulse(v.age, 4800, 720, 64, 0.43f) +
                        pulse(v.age - 17472, 6720, 1104, 58, 0.62f);
                } else if (action == Lightning) {
                    float pan = 0.5f + 0.5f * cosf(v.age * (6.2831853f / 8640));
                    l = 0.2f + 0.8f * pan;
                    r = 1.0f - 0.8f * pan;
                    float edge = v.age < 384 ? v.age / 384.0f :
                        (duration - v.age < 384 ? (duration - v.age) / 384.0f : 1.0f);
                    if (lightningFade >= 0) {
                        if (lightningFade == 0) { v.age = duration; break; }
                        edge *= lightningFade-- / 384.0f;
                    }
                    sample = 0.42f * edge * sinf(v.age * (6.2831853f / 48000) * 90);
                } else {
                    sample = pulse(v.age, 1200, 96, 185, 0.28f);
                    if (action == Coins) sample += pulse(v.age - 2208, 1200, 96, 198, 0.24f) +
                        pulse(v.age - 4416, 1200, 96, 208, 0.20f);
                }
                sample *= v.gain;
                left[i] += sample * l;
                right[i] += sample * r;
                active = true;
            }
            if (v.age == duration) v.age = -1;
        }
        return active;
    }
};
