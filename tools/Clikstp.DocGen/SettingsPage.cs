using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Clikstp.Config;
using static Clikstp.DocGen.Data;

namespace Clikstp.DocGen;

/// <summary>
/// reference/settings.md: every setting in the shipped settings.json, with its default and the template's own comments;
/// then any the app reads (AppSettings) that the template leaves out.
/// </summary>
public static class SettingsPage
{
    private sealed record Setting(string Section, string Name, string Default, string About);

    private static readonly Regex Open = new(@"^""(?<name>[^""]+)""\s*:\s*\{\s*$");
    private static readonly Regex Value = new(@"^""(?<name>[^""]+)""\s*:\s*(?<value>.+?)\s*,?\s*$");

    public static string Write(string template)
    {
        var (settings, sectionAbout) = Parse(template);
        var sb = new StringBuilder();
        sb.AppendLine(GeneratedNote);
        sb.AppendLine("# Settings");
        sb.AppendLine();
        sb.AppendLine("`%APPDATA%\\CLIKSTP\\settings.json`, made from the shipped template on first run. CLIKSTP watches it: save,");
        sb.AppendLine("and a change applies within a second. A mistake is reported in the log and the previous settings stay in");
        sb.AppendLine("force. Most of these are also on the CLIKSTP page, which edits this file for you.");
        sb.AppendLine();

        foreach (var section in settings.GroupBy(s => s.Section))
        {
            string title = section.Key switch
            {
                "" => "General",
                "device" => "Pad (`device`)",
                "audio" => "Sound (`audio`)",
                "web" => "The CLIKSTP page (`web`)",
                "msfs" => "MSFS 2024 (`msfs`)",
                "xplane" => "X-Plane 12 (`xplane`)",
                _ => $"`{section.Key}`",
            };
            sb.AppendLine($"## {title}");
            sb.AppendLine();
            if (sectionAbout.TryGetValue(section.Key, out var about) && about.Length > 0) { sb.AppendLine(about); sb.AppendLine(); }
            sb.AppendLine("| Setting | Default | What it does |");
            sb.AppendLine("|---|---|---|");
            foreach (var s in section)
                sb.AppendLine($"| {Code(Path(s))} | {Code(s.Default)} | {Cell(s.About)} |");
            sb.AppendLine();
        }

        var missing = ModelOnly(settings);
        if (missing.Count > 0)
        {
            sb.AppendLine("## Not in the template");
            sb.AppendLine();
            sb.AppendLine("CLIKSTP also reads these. Add one to its section to change it.");
            sb.AppendLine();
            sb.AppendLine("| Setting | Default |");
            sb.AppendLine("|---|---|");
            foreach (var (path, value) in missing) sb.AppendLine($"| {Code(path)} | {Code(value)} |");
            sb.AppendLine();
        }
        return sb.ToString();
    }

    private static string Path(Setting s) => s.Section.Length == 0 ? s.Name : $"{s.Section}.{s.Name}";

    /// <summary>The template's settings, each with the comment lines above it and its trailing comment.</summary>
    private static (List<Setting>, Dictionary<string, string>) Parse(string template)
    {
        var settings = new List<Setting>();
        var sectionAbout = new Dictionary<string, string>();
        var stack = new Stack<string>();
        var pending = new List<string>();
        foreach (string raw in template.Split('\n'))
        {
            string line = raw.Trim();
            if (line.StartsWith("//")) { pending.Add(line[2..].Trim()); continue; }
            if (line.Length == 0) { continue; }
            var (code, trailing) = SplitComment(line);
            if (code == "{")
            {
                pending.Clear();
                continue;
            }
            if (code is "}" or "},") { if (stack.Count > 0) stack.Pop(); pending.Clear(); continue; }

            string section = string.Join(".", stack.Reverse());
            var open = Open.Match(code);
            if (open.Success)
            {
                string name = open.Groups["name"].Value;
                stack.Push(name);
                sectionAbout[string.Join(".", stack.Reverse())] = string.Join(" ", pending.Append(trailing ?? "").Where(x => x.Length > 0));
                pending.Clear();
                continue;
            }
            var value = Value.Match(code);
            if (value.Success && section.Length == 0 && value.Groups["name"].Value == "schema")
            {
                // The file's own header comment sits above "schema": it's about the file, not the setting.
                sectionAbout[""] = string.Join(" ", pending);
                settings.Add(new Setting(section, "schema", value.Groups["value"].Value.TrimEnd(','), "The file's format version. Leave it as it is."));
                pending.Clear();
                continue;
            }
            if (value.Success)
            {
                string about = string.Join(" ", pending.Append(trailing ?? "").Where(x => x.Length > 0));
                settings.Add(new Setting(section, value.Groups["name"].Value, value.Groups["value"].Value.TrimEnd(','), about));
                pending.Clear();
            }
        }
        return (settings, sectionAbout);
    }

    /// <summary>A line split into its code and a // comment after it (not one inside a string, like http://).</summary>
    private static (string Code, string? Comment) SplitComment(string line)
    {
        bool quoted = false;
        for (int i = 0; i < line.Length - 1; i++)
        {
            if (line[i] == '\\' && quoted) { i++; continue; }
            if (line[i] == '"') quoted = !quoted;
            else if (!quoted && line[i] == '/' && line[i + 1] == '/')
                return (line[..i].TrimEnd(), line[(i + 2)..].Trim());
        }
        return (line, null);
    }

    /// <summary>Settings AppSettings reads that the template doesn't mention, with their built-in defaults.</summary>
    private static List<(string Path, string Value)> ModelOnly(List<Setting> known)
    {
        var have = new HashSet<string>(known.Select(Path), StringComparer.OrdinalIgnoreCase);
        var result = new List<(string, string)>();
        var defaults = new AppSettings();
        foreach (var section in typeof(AppSettings).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            object? value = section.GetValue(defaults);
            if (value is null || section.PropertyType.IsPrimitive || section.PropertyType == typeof(string)) continue;
            foreach (var p in section.PropertyType.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (!p.CanWrite) continue;
                string path = $"{JsonNamingPolicy.CamelCase.ConvertName(section.Name)}.{JsonNamingPolicy.CamelCase.ConvertName(p.Name)}";
                if (have.Contains(path)) continue;
                object? v = p.GetValue(value);
                result.Add((path, v is null ? "(not set)" : JsonSerializer.Serialize(v)));
            }
        }
        return result;
    }
}
