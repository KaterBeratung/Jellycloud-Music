// Equalizer wie in der iOS-App: je Band ein Glockenfilter (RBJ, Q 1,41), dahinter ein Begrenzer.
// Ohne Windows, damit die Tests ihn mit Testtönen nachmessen können.
#pragma once
#include <algorithm>
#include <cmath>
#include <cstdint>
#include <vector>

struct Equalizer
{
    static constexpr int Bands = 10;
    static constexpr double Centres[Bands] = { 32, 64, 125, 250, 500, 1000, 2000, 4000, 8000, 16000 };
    static constexpr double Q = 1.41;
    // Darüber regelt der Begrenzer sofort leiser. Zurück steigt die Verstärkung gleichmäßig, um 1,0 in dieser Zeit
    // in Sekunden, wie in der iPhone-App: Spätestens dann ist sie wieder voll.
    static constexpr double Ceiling = 0.98, Release = 0.5;
    // Höchstens so schnell folgen die Bänder einem neuen Wert (dB je Sekunde), sonst knackt es beim Ziehen.
    static constexpr double Glide = 60;
    // Nach so vielen Abtastwerten rücken die Bänder nach.
    static constexpr uint32_t Block = 32;

    // Transponierte Direktform II. Ohne Anhebung sind b und a gleich, dann kommt der Ton bitgenau wieder heraus.
    struct Section { double b0 = 1, b1 = 0, b2 = 0, a1 = 0, a2 = 0; };

    double wanted[Bands] = {}, current[Bands] = {};
    Section sections[Bands];
    std::vector<double> state;
    uint32_t rate = 48000, channels = 2, until = 0;
    double limit = 1, recovery = 0;

    void Format(uint32_t sampleRate, uint32_t count)
    {
        rate = sampleRate ? sampleRate : 48000;
        channels = count ? count : 1;
        state.assign(static_cast<size_t>(channels) * Bands * 2, 0.0);
        recovery = 1 / (Release * rate);
        limit = 1;
        until = 0;
        for (int band = 0; band < Bands; band++) Design(band);
    }

    void Want(int band, double decibels)
    {
        wanted[band] = std::isfinite(decibels) ? std::clamp(decibels, -12.0, 12.0) : 0;
    }

    // Ohne Übergang auf die gewünschten Werte, etwa vor dem ersten Ton eines Titels.
    void Jump()
    {
        for (int band = 0; band < Bands; band++) { current[band] = wanted[band]; Design(band); }
    }

    // Steht alles auf null, auch der Begrenzer, wird der Ton gar nicht angefasst.
    bool Active() const
    {
        for (int band = 0; band < Bands; band++)
            if (wanted[band] != 0 || current[band] != 0) return true;
        return limit < 1;
    }

    // Nach einem Sprung im Titel gehört der Nachhall der Filter nicht mehr dazu.
    void Forget() { std::fill(state.begin(), state.end(), 0.0); }

    void Design(int band)
    {
        sections[band] = {};
        // Nahe der halben Abtastrate taugt das Filter nicht; solche Bänder bleiben aus.
        if (Centres[band] > 0.45 * rate) return;
        auto amplitude = std::pow(10.0, current[band] / 40);
        auto angle = 2 * 3.14159265358979323846 * Centres[band] / rate;
        auto alpha = std::sin(angle) / (2 * Q);
        auto base = 1 + alpha / amplitude;
        auto middle = -2 * std::cos(angle) / base;
        sections[band] = { (1 + alpha * amplitude) / base, middle, (1 - alpha * amplitude) / base, middle, (1 - alpha / amplitude) / base };
    }

    void Follow()
    {
        auto step = Glide * Block / rate;
        for (int band = 0; band < Bands; band++)
        {
            if (current[band] == wanted[band]) continue;
            current[band] += std::clamp(wanted[band] - current[band], -step, step);
            Design(band);
        }
        // Winzige Reste in den Filtern kosten bei Stille viel Rechenzeit.
        for (auto& value : state) if (std::abs(value) < 1e-20) value = 0;
    }

    // Ein Abtastwert je Kanal, an Ort und Stelle.
    void Frame(float* samples)
    {
        if (until == 0) { until = Block; Follow(); }
        until--;
        double peak = 0;
        for (uint32_t channel = 0; channel < channels; channel++)
        {
            double value = samples[channel];
            auto memory = &state[static_cast<size_t>(channel) * Bands * 2];
            for (int band = 0; band < Bands; band++, memory += 2)
            {
                auto const& section = sections[band];
                auto out = section.b0 * value + memory[0];
                memory[0] = section.b1 * value - section.a1 * out + memory[1];
                memory[1] = section.b2 * value - section.a2 * out;
                value = out;
            }
            samples[channel] = static_cast<float>(value);
            peak = (std::max)(peak, std::abs(value));
        }
        limit = (std::min)(1.0, limit + recovery);
        if (peak * limit > Ceiling) limit = Ceiling / peak;
        if (limit < 1)
            for (uint32_t channel = 0; channel < channels; channel++)
                samples[channel] = static_cast<float>(samples[channel] * limit);
    }
};
