// Writes the user guide's reference pages from the app's own data:
//   dotnet run --project tools/Clikstp.DocGen [-- --repo DIR] [--out DIR]
// --repo: the repository (default: found by walking up to CLIKSTP.sln); --out: default user-guide/reference.
// The pages are generated, not edited: change the data (tools.json, the avionics catalog, the settings template) or
// this generator instead. A tool or FD key can carry a "doc" line in tools.json, shown on the Tools page (the app
// ignores it).

using Clikstp.Core;
using Clikstp.Core.Avionics;
using Clikstp.DocGen;

string? repo = null, outDir = null;
for (int i = 0; i < args.Length; i++)
{
    if (args[i] == "--repo" && i + 1 < args.Length) repo = args[++i];
    else if (args[i] == "--out" && i + 1 < args.Length) outDir = args[++i];
    else { Console.Error.WriteLine($"Unknown argument {args[i]}. Usage: Clikstp.DocGen [--repo DIR] [--out DIR]"); return 2; }
}

repo ??= FindRepo(Directory.GetCurrentDirectory()) ?? FindRepo(AppContext.BaseDirectory);
if (repo is null) { Console.Error.WriteLine("Couldn't find the repository (CLIKSTP.sln). Pass --repo."); return 2; }
outDir ??= Path.Combine(repo, "user-guide", "reference");

string toolsFile = Path.Combine(repo, "src", "Clikstp.App", "defaults", "tools.json");
string catalogFile = Path.Combine(repo, "data", "avionics", "msfs.json");
string settingsFile = Path.Combine(repo, "src", "Clikstp.App", "defaults", "settings.json");
string coverageFile = Path.Combine(repo, "docs", "coverage", "coverage.csv");
string aliasesFile = Path.Combine(repo, "data", "avionics", "aircraft-aliases.json");

try
{
    string toolsJson = File.ReadAllText(toolsFile);
    var toolSet = ToolConfigLoader.Parse(toolsJson);
    var docs = Data.DocLines(toolsJson);
    var catalog = AvionicsCatalog.Parse(File.ReadAllText(catalogFile));

    Directory.CreateDirectory(outDir);
    var pages = new (string File, string Text)[]
    {
        ("tools.md", ToolsPage.Write(toolSet, catalog, docs)),
        ("pad.md", PadPage.Write(toolSet, catalog, docs)),
        ("avionics.md", AvionicsPage.Write(catalog,
            File.Exists(coverageFile) ? Data.ReadCsv(coverageFile) : null,
            File.Exists(aliasesFile) ? Data.Aliases(File.ReadAllText(aliasesFile)) : new Dictionary<string, string>())),
        ("settings.md", SettingsPage.Write(File.ReadAllText(settingsFile))),
    };
    foreach (var (file, text) in pages)
    {
        File.WriteAllText(Path.Combine(outDir, file), text.ReplaceLineEndings("\n"));
        Console.WriteLine($"wrote {Path.Combine(outDir, file)}");
    }
    return 0;
}
catch (Exception e) when (e is FormatException or IOException)
{
    Console.Error.WriteLine("DocGen failed: " + e.Message);
    return 1;
}

static string? FindRepo(string start)
{
    for (var d = new DirectoryInfo(start); d is not null; d = d.Parent)
        if (File.Exists(Path.Combine(d.FullName, "CLIKSTP.sln"))) return d.FullName;
    return null;
}
