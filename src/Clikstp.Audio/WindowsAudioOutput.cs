using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Clikstp.Audio;

/// <summary>
/// Windows sound with nothing to install: winmm PlaySound for the cue tones and the built-in SAPI voice for speech.
/// Both go to the default playback device, so with Virtual Desktop's audio streaming on they reach the headset.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsAudioOutput : IAudioOutput
{
    private const uint SndAsync = 0x0001, SndNoDefault = 0x0002, SndMemory = 0x0004;
    private const int SpeakAsync = 1, SpeakPurgeBeforeSpeak = 2, SpeakIsXml = 8;   // SAPI SpeechVoiceSpeakFlags

    [DllImport("winmm.dll", EntryPoint = "PlaySoundW", ExactSpelling = true)]
    private static extern bool PlaySound(IntPtr data, IntPtr module, uint flags);

    // PlaySound with SND_MEMORY keeps reading the buffer after it returns, so each WAV stays pinned for good.
    // There are only a dozen or so cue sounds, so this costs nothing.
    private readonly Dictionary<byte[], GCHandle> _pinned = new(ReferenceEqualityComparer.Instance);
    private readonly Action<string>? _onError;
    private readonly int _speechRate;
    private dynamic? _voice;
    private bool _voiceTried;

    /// <param name="onError">Where problems are reported. Passed in up front so start-up failures are not lost.</param>
    /// <param name="speechRate">-10 slowest .. 10 fastest; 1 is a touch brisk.</param>
    public WindowsAudioOutput(Action<string>? onError = null, int speechRate = 1)
    {
        _onError = onError;
        _speechRate = speechRate;
    }

    // The voice is created on first use, which is on the audio worker thread, so every call to it comes from
    // the thread that made it.
    private bool EnsureVoice()
    {
        if (_voiceTried) return _voice is not null;
        _voiceTried = true;

        try
        {
            var type = Type.GetTypeFromProgID("SAPI.SpVoice");
            if (type is null) throw new InvalidOperationException("the Windows speech voice (SAPI.SpVoice) is not registered");

            _voice = Activator.CreateInstance(type);
            _voice!.Volume = 100;
            _voice.Rate = _speechRate;
            _onError?.Invoke("Speech ready.");
        }
        catch (Exception ex)
        {
            _voice = null;
            _onError?.Invoke($"Speech is off: {ex.GetType().Name}: {ex.Message}");
        }
        return _voice is not null;
    }

    public void Play(byte[] wav)
    {
        try
        {
            if (!_pinned.TryGetValue(wav, out var handle))
                _pinned[wav] = handle = GCHandle.Alloc(wav, GCHandleType.Pinned);

            PlaySound(handle.AddrOfPinnedObject(), IntPtr.Zero, SndMemory | SndAsync | SndNoDefault);
        }
        catch (Exception ex) { _onError?.Invoke($"Tone failed: {ex.Message}"); }
    }

    public void Speak(string text)
    {
        if (!EnsureVoice()) return;
        // Text with a tag in it (<phoneme>, <say-as>, <break>) is sent as SSML, which every SAPI voice accepts.
        // SSML needs a <speak> root element, so it is added unless the text already starts with one.
        bool markup = text.Contains('<');
        if (markup && !text.TrimStart().StartsWith("<speak", StringComparison.OrdinalIgnoreCase))
            text = "<speak version='1.0' xmlns='http://www.w3.org/2001/10/synthesis' xml:lang='en-US'>" + text + "</speak>";

        int flags = SpeakAsync | SpeakPurgeBeforeSpeak | (markup ? SpeakIsXml : 0);
        try { _voice!.Speak(text, flags); }
        catch (Exception ex) { _onError?.Invoke($"Speech failed: {ex.GetType().Name}: {ex.Message}"); }
    }

    public void StopSpeech()
    {
        if (!EnsureVoice()) return;
        try { _voice!.Speak("", SpeakPurgeBeforeSpeak); }
        catch { }
    }
}
