namespace Clikstp.Audio;

/// <summary>The platform side of audio: play a short WAV, speak a phrase. Kept tiny so the logic can be tested.</summary>
public interface IAudioOutput
{
    /// <summary>Play a WAV from memory without blocking. A new sound replaces one still playing.</summary>
    void Play(byte[] wav);

    /// <summary>Speak without blocking. Anything still being spoken is cut off first.</summary>
    void Speak(string text);

    /// <summary>Cut off any speech in progress.</summary>
    void StopSpeech();
}

/// <summary>Used where there is no audio (non-Windows, or --no-audio).</summary>
public sealed class NullAudioOutput : IAudioOutput
{
    public void Play(byte[] wav) { }
    public void Speak(string text) { }
    public void StopSpeech() { }
}
