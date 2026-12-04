using System.Text;
using System.Text.Json;

namespace Clikstp.Config;

/// <summary>The page's Sound checkboxes. All four off is Mute.</summary>
public sealed record AudioChoices(bool Tones, bool SpeakTool, bool SpeakActive, bool SpeakStandby)
{
    public bool Muted => !Tones && !SpeakTool && !SpeakActive && !SpeakStandby;

    /// <summary>What the loaded settings make the pad do. "enabled": false sounds like Mute, so it reads as Mute.</summary>
    public static AudioChoices From(AudioSettings a) => a.Enabled
        ? new(a.Tones, a.Speech, a.SpeaksActive, a.SpeaksStandby)
        : new(false, false, false, false);
}

/// <summary>The page's "Sims you fly" checkboxes: settings.json's msfs.enabled and xplane.enabled.</summary>
public sealed record SimChoices(bool Msfs, bool XPlane)
{
    public static SimChoices From(AppSettings s) => new(s.Msfs.Enabled, s.XPlane.Enabled);
}

/// <summary>
/// Changes a few values in settings.json's text and leaves everything else as it was: the comments, the layout, the
/// settings nobody touched. (Reading the file into objects and writing it back would lose the comments.)
/// </summary>
public static class SettingsText
{
    /// <summary>
    /// Sets <paramref name="values"/> (name, JSON text of the value) inside the top-level <paramref name="section"/>
    /// object: a value that's there is replaced where it stands, a missing one is added at the top of the section, and
    /// a missing section is added at the top of the file. Throws <see cref="FormatException"/> for text that isn't a
    /// JSON object, or whose section isn't one.
    /// </summary>
    public static string WithValues(string json, string section, IReadOnlyList<(string Name, string Json)> values)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        var found = new Dictionary<string, (int Start, int End)>(StringComparer.OrdinalIgnoreCase);
        int rootOpen, sectionOpen = -1;
        try
        {
            var reader = new Utf8JsonReader(bytes, new JsonReaderOptions
            {
                CommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true,
            });
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
                throw new FormatException("settings.json must be a JSON object.");
            rootOpen = (int)reader.TokenStartIndex;

            while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
            {
                string name = reader.GetString() ?? "";   // a property name at the top level
                reader.Read();
                if (sectionOpen >= 0 || !name.Equals(section, StringComparison.OrdinalIgnoreCase))
                {
                    reader.Skip();
                    continue;
                }
                if (reader.TokenType != JsonTokenType.StartObject)
                    throw new FormatException($"settings.json: \"{section}\" must be an object.");
                sectionOpen = (int)reader.TokenStartIndex;

                // The section's own members, one level down.
                while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                {
                    string member = reader.GetString() ?? "";
                    reader.Read();
                    int start = (int)reader.TokenStartIndex;
                    reader.Skip();
                    found[member] = (start, (int)reader.BytesConsumed);
                }
            }
        }
        catch (JsonException ex) { throw new FormatException($"Invalid JSON: {ex.Message}", ex); }

        var edits = new List<(int Start, int End, string Text)>();
        var added = new StringBuilder();
        foreach (var (name, value) in values)
        {
            if (found.TryGetValue(name, out var span)) edits.Add((span.Start, span.End, value));
            else added.Append($"\n    \"{name}\": {value},");   // trailing commas are fine in settings.json
        }
        if (added.Length > 0)
        {
            if (sectionOpen >= 0) edits.Add((sectionOpen + 1, sectionOpen + 1, added.ToString()));
            else edits.Add((rootOpen + 1, rootOpen + 1, $"\n  \"{section}\": {{{added.ToString().TrimEnd(',')}\n  }},"));
        }

        var result = new StringBuilder();
        int at = 0;
        foreach (var (start, end, text) in edits.OrderBy(e => e.Start))
        {
            result.Append(Encoding.UTF8.GetString(bytes, at, start - at)).Append(text);
            at = end;
        }
        result.Append(Encoding.UTF8.GetString(bytes, at, bytes.Length - at));
        return result.ToString();
    }

    /// <summary>settings.json with the "Sims you fly" checkboxes written into "msfs" and "xplane".</summary>
    public static string WithSims(string json, SimChoices c)
    {
        json = WithValues(json, "msfs", new List<(string, string)> { ("enabled", c.Msfs ? "true" : "false") });
        return WithValues(json, "xplane", new List<(string, string)> { ("enabled", c.XPlane ? "true" : "false") });
    }

    /// <summary>settings.json with the Sound checkboxes written into "audio".</summary>
    public static string WithAudio(string json, AudioChoices c)
    {
        static string B(bool b) => b ? "true" : "false";
        var values = new List<(string, string)>
        {
            ("tones", B(c.Tones)),
            ("speech", B(c.SpeakTool)),
            ("speakActive", B(c.SpeakActive)),
            ("speakStandby", B(c.SpeakStandby)),
        };
        // Turning anything on has to make a sound, so "enabled": false (the old way to silence it) gives way. Mute
        // leaves it alone: all four off is already silent.
        if (!c.Muted) values.Insert(0, ("enabled", "true"));
        return WithValues(json, "audio", values);
    }
}
