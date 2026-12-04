using System.Security.Cryptography;
using System.Text;
using Clikstp.Core;

namespace Clikstp.Config;

/// <summary>The three files in the config folder that can be edited (by hand or through the web API).</summary>
public enum ConfigFile { Settings, Tools, Avionics }

/// <summary>One config file as it is on disk: its text (null when it doesn't exist) and a version tag for it.</summary>
public sealed record ConfigDocument(ConfigFile File, string Path, string? Text, string ETag);

public enum ConfigWriteStatus { Saved, Invalid, Conflict }

/// <summary>
/// What became of a write. <see cref="ConfigWriteStatus.Invalid"/>: the text was rejected (<see cref="Error"/> says
/// why) and the file left alone. <see cref="ConfigWriteStatus.Conflict"/>: the file changed since it was read
/// (<see cref="ETag"/> is its version now). <see cref="Warnings"/>: saved, but something looks off (a hidden tool id
/// that no tool has).
/// </summary>
public sealed record ConfigWriteResult(ConfigWriteStatus Status, string ETag, string? Error, IReadOnlyList<string> Warnings);

/// <summary>Every tool, hidden ones included, in order, and the version of tools.json it was read from.</summary>
/// <param name="Order">The ids tools.json pins in "order" (empty: the shipped order).</param>
public sealed record ToolLayout(IReadOnlyList<ToolLibrary.LayoutEntry> Tools, IReadOnlyList<string> Order, string ETag);

public sealed partial class ConfigStore
{
    /// <summary>The tag of a file that doesn't exist.</summary>
    public const string MissingETag = "\"none\"";

    private readonly object _writeGate = new();

    /// <summary>The user's file as it is on disk.</summary>
    public ConfigDocument Read(ConfigFile file)
    {
        string path = PathOf(file);
        string? text = ReadText(path);
        return new ConfigDocument(file, path, text, ETagOf(text));
    }

    /// <summary>
    /// What the app ships for this file: the settings template, or the tool or avionics library that the user's file
    /// adds to. Null when the defaults folder doesn't have it.
    /// </summary>
    public string? Shipped(ConfigFile file) => file switch
    {
        ConfigFile.Settings => ReadText(_paths.DefaultSettingsFile),
        ConfigFile.Tools => _toolLibrary ?? ReadText(_paths.DefaultToolsFile),
        _ => _avionicsLibrary ?? ReadText(_paths.DefaultAvionicsFile),
    };

    /// <summary>
    /// Checks a new text for a file without saving it: null when it would load, else the reason it wouldn't.
    /// The same checks a hand edit gets.
    /// </summary>
    public string? Validate(ConfigFile file, string text, out IReadOnlyList<string> warnings)
    {
        warnings = Array.Empty<string>();
        try
        {
            switch (file)
            {
                case ConfigFile.Settings:
                    SettingsLoader.Parse(text);
                    break;
                case ConfigFile.Tools:
                    if (!ToolLibrary.IsOverlay(text))
                        return "tools.json must be your changes on top of the shipped tools: an object with \"extends\": \"shipped\".";
                    ToolLibrary.Merge(_toolLibrary ?? """{ "tools": [] }""", text, out warnings);
                    break;
                case ConfigFile.Avionics:
                    MergeAvionics(text);
                    break;
            }
            return null;
        }
        catch (FormatException ex) { return ex.Message; }
    }

    /// <summary>
    /// Saves a new text for a file, if it is valid and the file hasn't changed since it was read, and applies it right
    /// away (the same live reload a saved hand edit gets). <paramref name="ifMatch"/>: the <see cref="ConfigDocument.ETag"/>
    /// it was read with, or null (or "*") to save whatever is there now. The file is replaced in one step, so the
    /// folder watcher never sees half a file.
    /// </summary>
    public ConfigWriteResult Write(ConfigFile file, string text, string? ifMatch = null)
    {
        lock (_writeGate)
        {
            string path = PathOf(file);
            string? current = ReadText(path);
            string currentTag = ETagOf(current);
            if (ifMatch is not null && ifMatch.Trim() != "*" && !SameTag(ifMatch, currentTag))
                return new ConfigWriteResult(ConfigWriteStatus.Conflict, currentTag,
                    $"{Path.GetFileName(path)} changed since you read it. Read it again and reapply your change.", Array.Empty<string>());

            if (Validate(file, text, out var warnings) is { } error)
                return new ConfigWriteResult(ConfigWriteStatus.Invalid, currentTag, error, Array.Empty<string>());

            Directory.CreateDirectory(_paths.Root);
            string temp = path + ".saving";
            File.WriteAllText(temp, text, new UTF8Encoding(false));
            File.Move(temp, path, overwrite: true);
            _log($"Saved {Path.GetFileName(path)} (web API).");

            ReloadNow();
            return new ConfigWriteResult(ConfigWriteStatus.Saved, ETagOf(text), null, warnings);
        }
    }

    /// <summary>The tool list the layout editor shows. Throws <see cref="FormatException"/> while tools.json is broken.</summary>
    public ToolLayout ReadToolLayout()
    {
        var doc = Read(ConfigFile.Tools);
        return new ToolLayout(ToolLibrary.Layout(_toolLibrary ?? """{ "tools": [] }""", doc.Text), ToolLibrary.Order(doc.Text), doc.ETag);
    }

    /// <summary>
    /// Saves which tools are hidden and their order into tools.json, leaving the rest of the file (comments, your own
    /// tools) as it is, and applies it live. Same checks and <paramref name="ifMatch"/> rule as <see cref="Write"/>.
    /// </summary>
    public ConfigWriteResult SaveToolLayout(IEnumerable<string> hide, IEnumerable<string> order, string? ifMatch)
    {
        lock (_writeGate)
        {
            var doc = Read(ConfigFile.Tools);
            string text;
            try { text = ToolLibrary.WithLayout(doc.Text ?? ToolLibrary.StarterOverlay, hide, order); }
            catch (FormatException ex)
            {
                return new ConfigWriteResult(ConfigWriteStatus.Invalid, doc.ETag,
                    $"tools.json can't be read ({ex.Message}). Fix it by hand first.", Array.Empty<string>());
            }
            return Write(ConfigFile.Tools, text, ifMatch ?? doc.ETag);   // Monitor locks are re-entrant
        }
    }

    // --- Sound -----------------------------------------------------------------------------------

    /// <summary>
    /// Saves the page's Sound checkboxes into settings.json's "audio" section, leaving the rest of the file (comments,
    /// other settings) as it is, and applies them live. Same checks and <paramref name="ifMatch"/> rule as <see cref="Write"/>.
    /// </summary>
    public ConfigWriteResult SaveAudio(AudioChoices choices, string? ifMatch)
    {
        lock (_writeGate)
        {
            var doc = Read(ConfigFile.Settings);
            string text;
            try { text = SettingsText.WithAudio(doc.Text ?? Shipped(ConfigFile.Settings) ?? "{}", choices); }
            catch (FormatException ex)
            {
                return new ConfigWriteResult(ConfigWriteStatus.Invalid, doc.ETag,
                    $"settings.json can't be read ({ex.Message}). Fix it by hand first.", Array.Empty<string>());
            }
            return Write(ConfigFile.Settings, text, ifMatch ?? doc.ETag);
        }
    }

    // --- Sims ------------------------------------------------------------------------------------

    /// <summary>
    /// Saves the page's "Sims you fly" checkboxes into settings.json (msfs.enabled, xplane.enabled), the rest of the
    /// file as it was, and applies them live. Same checks and <paramref name="ifMatch"/> rule as <see cref="Write"/>.
    /// </summary>
    public ConfigWriteResult SaveSims(SimChoices choices, string? ifMatch)
    {
        lock (_writeGate)
        {
            var doc = Read(ConfigFile.Settings);
            string text;
            try { text = SettingsText.WithSims(doc.Text ?? Shipped(ConfigFile.Settings) ?? "{}", choices); }
            catch (FormatException ex)
            {
                return new ConfigWriteResult(ConfigWriteStatus.Invalid, doc.ETag,
                    $"settings.json can't be read ({ex.Message}). Fix it by hand first.", Array.Empty<string>());
            }
            return Write(ConfigFile.Settings, text, ifMatch ?? doc.ETag);
        }
    }

    // --- Phones on this network --------------------------------------------------------------------

    /// <summary>
    /// Saves the page's "Phones on this network" switch into settings.json (web.lan), the rest of the file as it was.
    /// The web server restarts on the network or off it. Same checks and <paramref name="ifMatch"/> rule as <see cref="Write"/>.
    /// </summary>
    public ConfigWriteResult SaveLan(bool on, string? ifMatch)
    {
        lock (_writeGate)
        {
            var doc = Read(ConfigFile.Settings);
            string text;
            try
            {
                text = SettingsText.WithValues(doc.Text ?? Shipped(ConfigFile.Settings) ?? "{}", "web",
                    new List<(string, string)> { ("lan", on ? "true" : "false") });
            }
            catch (FormatException ex)
            {
                return new ConfigWriteResult(ConfigWriteStatus.Invalid, doc.ETag,
                    $"settings.json can't be read ({ex.Message}). Fix it by hand first.", Array.Empty<string>());
            }
            return Write(ConfigFile.Settings, text, ifMatch ?? doc.ETag);
        }
    }

    // --- One tool --------------------------------------------------------------------------------

    /// <summary>
    /// One tool's definition as JSON: yours if your tools.json has it, else the shipped one; null when no tool has
    /// that id. Throws <see cref="FormatException"/> while tools.json is broken.
    /// </summary>
    public (ToolLibrary.ToolSource? Tool, string ETag) ReadTool(string id)
    {
        var doc = Read(ConfigFile.Tools);
        return (ToolLibrary.FindTool(LibraryText, doc.Text, id), doc.ETag);
    }

    /// <summary>The shipped version of a tool, or null when it isn't a shipped tool.</summary>
    public System.Text.Json.Nodes.JsonObject? ShippedTool(string id) => ToolLibrary.ShippedTool(LibraryText, id);

    /// <summary>
    /// Saves a tool into tools.json's "tools" list (replacing yours with the same id, or overriding the shipped one)
    /// and applies it. <paramref name="create"/>: it's meant to be a new tool, so an id that's already taken is
    /// refused. Same checks and <paramref name="ifMatch"/> rule as <see cref="Write"/>.
    /// </summary>
    public ConfigWriteResult SaveTool(System.Text.Json.Nodes.JsonObject tool, bool create, string? ifMatch)
    {
        lock (_writeGate)
        {
            var doc = Read(ConfigFile.Tools);
            string id = (string?)tool["id"] ?? "";
            try
            {
                if (create && ToolLibrary.FindTool(LibraryText, doc.Text, id) is not null)
                    return Invalid(doc, $"There's already a tool with the id \"{id}\". Pick another id, or edit that tool instead.");
                if (id.Length == 0 || !id.All(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '.'))
                    return Invalid(doc, "A tool id is letters, digits, '-', '_' or '.', e.g. \"cowl-flaps\".");
                string text = ToolLibrary.WithTool(doc.Text ?? ToolLibrary.StarterOverlay, tool);
                return Write(ConfigFile.Tools, text, ifMatch ?? doc.ETag);
            }
            catch (FormatException ex) { return Invalid(doc, ex.Message); }
        }
    }

    /// <summary>
    /// Takes a tool out of tools.json's "tools" list: a shipped tool goes back to the shipped version, one of your own
    /// is deleted (and dropped from "hide" and "order" too). Applies it.
    /// </summary>
    public ConfigWriteResult RemoveTool(string id, string? ifMatch)
    {
        lock (_writeGate)
        {
            var doc = Read(ConfigFile.Tools);
            try
            {
                var found = ToolLibrary.FindTool(LibraryText, doc.Text, id);
                if (found is null || found.Source == "shipped")
                    return Invalid(doc, $"Your tools.json doesn't define \"{id}\", so there's nothing to remove.");
                string text = ToolLibrary.WithoutTool(doc.Text!, id);
                if (!found.Shipped)
                {
                    var layout = ToolLibrary.Layout(LibraryText, doc.Text);
                    var hide = layout.Where(e => e.Hidden && !e.Tool.Id.Equals(id, StringComparison.OrdinalIgnoreCase)).Select(e => e.Tool.Id);
                    var order = ToolLibrary.Order(doc.Text).Where(o => !o.Equals(id, StringComparison.OrdinalIgnoreCase));
                    text = ToolLibrary.WithLayout(text, hide.ToList(), order.ToList());
                }
                return Write(ConfigFile.Tools, text, ifMatch ?? doc.ETag);
            }
            catch (FormatException ex) { return Invalid(doc, ex.Message); }
        }
    }

    private string LibraryText => _toolLibrary ?? """{ "tools": [] }""";

    private static ConfigWriteResult Invalid(ConfigDocument doc, string error) =>
        new(ConfigWriteStatus.Invalid, doc.ETag, error, Array.Empty<string>());

    public string PathOf(ConfigFile file) => file switch
    {
        ConfigFile.Settings => _paths.SettingsFile,
        ConfigFile.Tools => _paths.ToolsFile,
        _ => _paths.AvionicsFile,
    };

    /// <summary>"settings", "tools" or "avionics" (any case) to the file; false for anything else.</summary>
    public static bool TryParseFile(string? name, out ConfigFile file) =>
        Enum.TryParse(name, ignoreCase: true, out file) && Enum.IsDefined(file) && !int.TryParse(name, out _);

    /// <summary>A short hash of the text, quoted as HTTP ETags are.</summary>
    public static string ETagOf(string? text) =>
        text is null ? MissingETag
        : "\"" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16].ToLowerInvariant() + "\"";

    // Tolerates a tag sent without its quotes or with a weak prefix (W/"...").
    private static bool SameTag(string a, string b)
    {
        static string Bare(string t) => t.Trim().Replace("W/", "", StringComparison.Ordinal).Trim('"');
        return string.Equals(Bare(a), Bare(b), StringComparison.Ordinal);
    }
}
