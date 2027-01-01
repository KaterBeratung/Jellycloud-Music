// Lautstärke angleichen und Equalizer. Der Player von Windows kann nur leiser stellen und den Klang nicht ändern,
// deshalb rechnet dieser Audioeffekt beides in den Ton ein. Die App gibt ihm über ein PropertySet vor:
//   gain  Verstärkung in dB
//   title Zähler; ein neuer Titel springt auf seine Werte, innerhalb eines Titels wird weich gewechselt
//   from  optional: der Effekt kommt mitten im Titel dazu; die Verstärkung blendet von hier aus ein, der
//         Equalizer von null
//   eq0 … eq9  die Bänder des Equalizers in dB, siehe Equalizer.h
#include <windows.h>
#include <winstring.h>
#include <algorithm>
#include <cmath>
#include <winrt/Windows.Foundation.h>
#include <winrt/Windows.Foundation.Collections.h>
#include <winrt/Windows.Media.h>
#include <winrt/Windows.Media.Effects.h>
#include <winrt/Windows.Media.MediaProperties.h>
#include "Equalizer.h"

struct __declspec(uuid("5b0d3235-4dba-4d44-865e-8f1d0e4fd04d")) __declspec(novtable) IMemoryBufferByteAccess : ::IUnknown
{
    virtual HRESULT __stdcall GetBuffer(uint8_t** value, uint32_t* capacity) = 0;
};

using namespace winrt;
using namespace Windows::Foundation;
using namespace Windows::Foundation::Collections;
using namespace Windows::Media;
using namespace Windows::Media::Effects;
using namespace Windows::Media::MediaProperties;

struct LoudnessEffect : implements<LoudnessEffect, IBasicAudioEffect, IMediaExtension>
{
    IPropertySet settings{ nullptr };
    uint32_t rate = 48000, channels = 2;
    bool usable = true, started = false;
    int32_t title = 0, announced = -1;
    float current = 1, target = 1, step = 0;
    uint32_t remaining = 0;
    Equalizer equalizer;

    void SetProperties(IPropertySet const& value) { settings = value; }
    bool UseInputFrameForOutput() const { return true; }
    void Close(MediaEffectClosedReason) {}
    void DiscardQueuedFrames() { equalizer.Forget(); }

    // Gleitkommazahlen. Eine leere Liste nimmt Windows nicht an, und es nimmt die erste passende Abtastrate: deshalb
    // 48 kHz zuerst, so mischen die meisten Geräte ohnehin. Die Kanalzahl folgt der Quelle.
    IVectorView<AudioEncodingProperties> SupportedEncodingProperties() const
    {
        auto formats = single_threaded_vector<AudioEncodingProperties>();
        for (uint32_t sampleRate : { 48000u, 44100u })
            for (uint32_t count : { 2u, 1u, 6u, 8u })
            {
                auto format = AudioEncodingProperties::CreatePcm(sampleRate, count, 32);
                format.Subtype(L"Float");
                formats.Append(format);
            }
        return formats.GetView();
    }

    void SetEncodingProperties(AudioEncodingProperties const& format)
    {
        rate = format.SampleRate();
        channels = format.ChannelCount();
        usable = format.BitsPerSample() == 32;
        equalizer.Format(rate, channels);
    }

    double Read(wchar_t const* name, double otherwise) const
    {
        auto value = settings ? settings.TryLookup(name) : nullptr;
        return value ? unbox_value_or<double>(value, otherwise) : otherwise;
    }

    static float Factor(double decibels)
    {
        if (!std::isfinite(decibels)) return 1;
        return static_cast<float>(std::pow(10.0, std::clamp(decibels, -60.0, 12.0) / 20));
    }

    void ProcessFrame(ProcessAudioFrameContext const& context)
    {
        if (!usable) return;
        try
        {
            // Erst den Zähler lesen, dann den Wert: Die App schreibt in umgekehrter Reihenfolge.
            auto number = settings ? unbox_value_or<int32_t>(settings.TryLookup(L"title"), 0) : 0;
            auto wanted = Factor(Read(L"gain", 0));
            static constexpr wchar_t const* bands[Equalizer::Bands] = { L"eq0", L"eq1", L"eq2", L"eq3", L"eq4", L"eq5", L"eq6", L"eq7", L"eq8", L"eq9" };
            for (int band = 0; band < Equalizer::Bands; band++) equalizer.Want(band, Read(bands[band], 0));
            if (!started || number != title)
            {
                auto joining = !started && settings && settings.HasKey(L"from");
                if (!joining) equalizer.Jump();
                current = joining ? Factor(Read(L"from", 0)) : wanted;
                target = current;
                remaining = 0;
                started = true;
                title = number;
            }
            // Nur auf Wunsch (Testversion): melden, dass für diesen Titel wirklich Ton verarbeitet wird.
            if (announced != number && settings && settings.HasKey(L"report"))
            {
                announced = number;
                settings.Insert(L"heard", box_value(number));
            }
            if (wanted != target)
            {
                target = wanted;
                remaining = (std::max)(1u, rate / 2);
                step = (target - current) / remaining;
            }
            auto equalizing = equalizer.Active();
            if (remaining == 0 && current == 1 && !equalizing) return;

            auto buffer = context.InputFrame().LockBuffer(AudioBufferAccessMode::ReadWrite);
            auto reference = buffer.CreateReference();
            uint8_t* bytes = nullptr;
            uint32_t capacity = 0;
            check_hresult(reference.as<IMemoryBufferByteAccess>()->GetBuffer(&bytes, &capacity));
            auto samples = reinterpret_cast<float*>(bytes);
            auto width = (std::max)(1u, channels);
            auto frames = (std::min)(buffer.Length(), capacity) / sizeof(float) / width;
            for (size_t frame = 0; frame < frames; frame++)
            {
                if (remaining > 0)
                {
                    current += step;
                    if (--remaining == 0) current = target;
                }
                for (uint32_t channel = 0; channel < width; channel++)
                    samples[channel] *= current;
                // Mit Equalizer hält dessen Begrenzer die Spitzen, sonst wird hart begrenzt.
                if (equalizing) equalizer.Frame(samples);
                else
                    for (uint32_t channel = 0; channel < width; channel++)
                        samples[channel] = std::clamp(samples[channel], -1.0f, 1.0f);
                samples += width;
            }
        }
        // Lieber unverändert weiterspielen als die Wiedergabe abbrechen.
        catch (...) {}
    }
};

struct LoudnessFactory : implements<LoudnessFactory, IActivationFactory>
{
    Windows::Foundation::IInspectable ActivateInstance() const { return make<LoudnessEffect>().as<Windows::Foundation::IInspectable>(); }
};

// Windows findet die Klasse über den Eintrag in app.manifest.
extern "C" HRESULT __stdcall DllGetActivationFactory(HSTRING name, void** factory)
{
    *factory = nullptr;
    if (wcscmp(WindowsGetStringRawBuffer(name, nullptr), L"Jellycloud.LoudnessEffect") != 0) return CLASS_E_CLASSNOTAVAILABLE;
    try
    {
        *factory = detach_abi(make<LoudnessFactory>().as<IActivationFactory>());
        return S_OK;
    }
    catch (...) { return to_hresult(); }
}

// Nur für die Tests: der Equalizer allein, ohne Windows-Player.
extern "C" Equalizer* __cdecl JcEqualizerCreate(uint32_t rate, uint32_t channels)
{
    auto equalizer = new Equalizer();
    equalizer->Format(rate, channels);
    return equalizer;
}

extern "C" void __cdecl JcEqualizerSet(Equalizer* equalizer, const double* bands, int at_once)
{
    for (int band = 0; band < Equalizer::Bands; band++) equalizer->Want(band, bands[band]);
    if (at_once) equalizer->Jump();
}

extern "C" void __cdecl JcEqualizerProcess(Equalizer* equalizer, float* samples, uint32_t frames)
{
    if (!equalizer->Active()) return;
    for (uint32_t frame = 0; frame < frames; frame++, samples += equalizer->channels) equalizer->Frame(samples);
}

extern "C" double __cdecl JcEqualizerBand(Equalizer* equalizer, int band) { return equalizer->current[band]; }

extern "C" void __cdecl JcEqualizerDestroy(Equalizer* equalizer) { delete equalizer; }

extern "C" HRESULT __stdcall DllCanUnloadNow()
{
    return get_module_lock() ? S_FALSE : S_OK;
}
