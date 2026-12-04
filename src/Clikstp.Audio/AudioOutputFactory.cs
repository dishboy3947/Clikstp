namespace Clikstp.Audio;

public static class AudioOutputFactory
{
    /// <summary>The real Windows output, or silence on any other platform.</summary>
    public static IAudioOutput Create(Action<string>? onError = null, int speechRate = 1)
    {
        if (!OperatingSystem.IsWindows()) return new NullAudioOutput();

        return new WindowsAudioOutput(onError, speechRate);
    }
}
