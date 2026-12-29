// Lautstärke angleichen: Der Player von Windows kann nur leiser stellen, leise Titel brauchen aber auch Anheben.
// Dieser Audioeffekt rechnet die Verstärkung in den Ton ein. Die App gibt ihm über ein PropertySet vor:
//   gain  Verstärkung in dB
//   title Zähler; ein neuer Titel springt auf seinen Wert, innerhalb eines Titels wird weich gewechselt
//   from  optional: von hier aus einblenden, wenn der Effekt mitten im Titel dazukommt
#include <windows.h>
#include <winstring.h>
#include <algorithm>
#include <cmath>
#include <winrt/Windows.Foundation.h>
#include <winrt/Windows.Foundation.Collections.h>
#include <winrt/Windows.Media.h>
#include <winrt/Windows.Media.Effects.h>
#include <winrt/Windows.Media.MediaProperties.h>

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

    void SetProperties(IPropertySet const& value) { settings = value; }
    bool UseInputFrameForOutput() const { return true; }
    void Close(MediaEffectClosedReason) {}
    void DiscardQueuedFrames() {}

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
            if (!started || number != title)
            {
                current = !started && settings && settings.HasKey(L"from") ? Factor(Read(L"from", 0)) : wanted;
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
            if (remaining == 0 && current == 1) return;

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
                for (uint32_t channel = 0; channel < width; channel++, samples++)
                    *samples = std::clamp(*samples * current, -1.0f, 1.0f);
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

extern "C" HRESULT __stdcall DllCanUnloadNow()
{
    return get_module_lock() ? S_FALSE : S_OK;
}
