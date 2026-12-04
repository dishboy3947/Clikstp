using System.Globalization;
using System.Text;
using Clikstp.Core.Bridge;
using Clikstp.Msfs;

namespace Clikstp.Recon;

/// <summary>
/// The on-disk collection:
///   &lt;root&gt;\index.csv                       one row per aircraft captured
///   &lt;root&gt;\aircraft\&lt;slug&gt;\aircraft.txt    the sim's path for it, when it was captured, counts
///   &lt;root&gt;\aircraft\&lt;slug&gt;\inputevents.csv name, type, value
///   &lt;root&gt;\aircraft\&lt;slug&gt;\lvars.csv       name, value (needs the WASM bridge)
///   &lt;root&gt;\aircraft\&lt;slug&gt;\watch.log       what changed while you clicked, with your notes
/// CSV so it opens straight in Excel for sorting and curating.
/// </summary>
public sealed class Collection(string root)
{
    public string Root { get; } = root;

    /// <summary>
    /// A folder name for an aircraft: the folder its aircraft.cfg lives in, made safe. MSFS 2024 aircraft keep it in
    /// ...\presets\&lt;vendor&gt;\&lt;preset&gt;\config\, so a trailing "config" folder is skipped in favour of the preset name.
    /// </summary>
    public static string Slug(string aircraftPath)
    {
        var p = aircraftPath.Trim().Replace('/', '\\').TrimEnd('\\');
        var dir = Path.GetExtension(p).Length > 0 ? DirName(p) : p;
        var name = LastPart(dir);
        if (name.Equals("config", StringComparison.OrdinalIgnoreCase)) name = LastPart(DirName(dir));
        if (name.Length == 0) name = "unknown";

        var sb = new StringBuilder();
        foreach (var c in name) sb.Append(char.IsLetterOrDigit(c) || c is '-' or '_' or '.' ? c : '_');
        return sb.ToString();

        static string DirName(string s) { int i = s.LastIndexOf('\\'); return i > 0 ? s[..i] : ""; }
        static string LastPart(string s) { int i = s.LastIndexOf('\\'); return i >= 0 ? s[(i + 1)..] : s; }
    }

    public string AircraftDir(string aircraftPath) => Path.Combine(Root, "aircraft", Slug(aircraftPath));

    public string Save(string aircraftPath, IReadOnlyList<InputEventInfo> inputs, IReadOnlyList<LVarValue>? lvars, DateTime capturedUtc)
    {
        var dir = AircraftDir(aircraftPath);
        Directory.CreateDirectory(dir);

        File.WriteAllLines(Path.Combine(dir, "aircraft.txt"),
        [
            $"path={aircraftPath}",
            $"captured={capturedUtc:yyyy-MM-dd HH:mm:ss}Z",
            $"inputevents={inputs.Count}",
            $"lvars={(lvars is null ? "unknown (no WASM bridge)" : lvars.Count.ToString(CultureInfo.InvariantCulture))}",
        ]);

        WriteCsv(Path.Combine(dir, "inputevents.csv"), ["name", "type", "value"],
            inputs.Select(i => new[] { i.Name, i.Type, i.Value is { } v ? Num(v) : "" }));

        if (lvars is not null)
            WriteCsv(Path.Combine(dir, "lvars.csv"), ["name", "value"],
                lvars.OrderBy(l => l.Name, StringComparer.OrdinalIgnoreCase).Select(l => new[] { l.Name, Num(l.Value) }));

        RebuildIndex();
        return dir;
    }

    public void AppendWatch(string aircraftPath, string line)
    {
        var dir = AircraftDir(aircraftPath);
        Directory.CreateDirectory(dir);
        File.AppendAllText(Path.Combine(dir, "watch.log"), line + Environment.NewLine);
    }

    /// <summary>index.csv from what's on disk, so it stays right however many runs or machines added to it.</summary>
    public void RebuildIndex()
    {
        var rows = new List<string[]>();
        var aircraft = Path.Combine(Root, "aircraft");
        if (Directory.Exists(aircraft))
        {
            foreach (var dir in Directory.GetDirectories(aircraft).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
            {
                var info = Path.Combine(dir, "aircraft.txt");
                if (!File.Exists(info)) continue;
                var kv = File.ReadAllLines(info).Select(l => l.Split('=', 2)).Where(p => p.Length == 2)
                    .ToDictionary(p => p[0], p => p[1]);
                rows.Add([Path.GetFileName(dir), kv.GetValueOrDefault("path", ""), kv.GetValueOrDefault("captured", ""),
                    kv.GetValueOrDefault("inputevents", ""), kv.GetValueOrDefault("lvars", "")]);
            }
        }
        Directory.CreateDirectory(Root);
        WriteCsv(Path.Combine(Root, "index.csv"), ["slug", "path", "captured", "inputevents", "lvars"], rows);
    }

    public static string Num(double v) => v.ToString("G10", CultureInfo.InvariantCulture);

    public static string Csv(string field) =>
        field.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + field.Replace("\"", "\"\"") + "\"" : field;

    private static void WriteCsv(string path, string[] header, IEnumerable<string[]> rows)
    {
        var lines = new List<string> { string.Join(',', header.Select(Csv)) };
        lines.AddRange(rows.Select(r => string.Join(',', r.Select(Csv))));
        File.WriteAllLines(path, lines);
    }
}
