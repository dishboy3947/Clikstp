using Clikstp.Core;

namespace Clikstp.Audio;

/// <summary>Turns tool names and sim readouts into phrases that a text-to-speech voice reads the way a pilot would.</summary>
public static class SpeechText
{
    private static readonly string[] DigitNames =
        { "zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine" };

    /// <summary>"121.500" -> "one two one point five". Anything that isn't a digit or a point is dropped.</summary>
    public static string Digits(string text)
    {
        var words = new List<string>();
        foreach (char c in text)
        {
            if (c is >= '0' and <= '9') words.Add(DigitNames[c - '0']);
            else if (c == '.') words.Add("point");
            else if (c == '-') words.Add("minus");   // a vertical speed target: "-500 fpm"
            else if (c == '+') words.Add("plus");
        }
        return string.Join(' ', words);
    }

    /// <summary>"118.000" -> "118.0": trailing zeros are noise when spoken, but keep one decimal.</summary>
    public static string TrimFrequency(string text)
    {
        int dot = text.IndexOf('.');
        if (dot < 0) return text;

        string trimmed = text.TrimEnd('0');
        if (trimmed.EndsWith('.')) trimmed += "0";
        return trimmed;
    }

    /// <summary>What to say when the tool is selected: its name (the "speak" field if it has one).</summary>
    public static string Name(Tool tool) => tool.Speak ?? tool.Label;

    /// <summary>
    /// The spoken form of a readout. With <paramref name="previous"/> it says only what changed
    /// ("standby one one eight point five"); without it, everything. Empty means nothing to say.
    /// <paramref name="active"/> / <paramref name="standby"/>: which half of an active / standby pair may be said. A
    /// readout that isn't a pair (squawk, altimeter) counts as standby: it's the value being set.
    /// </summary>
    public static string Readout(Tool tool, string text, string? previous, bool active = true, bool standby = true)
    {
        if (text == previous) return "";

        if (tool.Readout == "xpdr")
            return standby ? "squawk " + Digits(text) : "";

        var current = Split(text);
        if (current is null) return standby ? Digits(text) : "";

        var before = previous is null ? null : Split(previous);
        bool activeChanged = before is null || current.Value.Active != before.Value.Active;
        bool standbyChanged = before is null || current.Value.Standby != before.Value.Standby;

        var parts = new List<string>(2);
        if (active && activeChanged) parts.Add($"active {Frequency(current.Value.Active)}");
        if (standby && standbyChanged) parts.Add($"standby {Frequency(current.Value.Standby)}");
        return string.Join(", ", parts);
    }

    private static string Frequency(string text) => Digits(TrimFrequency(text));

    private static (string Active, string Standby)? Split(string text)
    {
        var parts = text.Split(" / ");
        return parts.Length == 2 ? (parts[0].Trim(), parts[1].Trim()) : null;
    }
}
