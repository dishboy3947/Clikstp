using System.Text;
using Clikstp.Core;
using Clikstp.Core.Avionics;
using static Clikstp.DocGen.Data;

namespace Clikstp.DocGen;

/// <summary>reference/avionics.md: the avionics units CLIKSTP knows, and the aircraft it has been checked in.</summary>
public static class AvionicsPage
{
    public static string Write(AvionicsCatalog catalog, List<Dictionary<string, string>>? coverage, IReadOnlyDictionary<string, string> aliases)
    {
        var sb = new StringBuilder();
        sb.AppendLine(GeneratedNote);
        sb.AppendLine("# Avionics and aircraft");
        sb.AppendLine();
        sb.AppendLine("CLIKSTP recognizes these avionics units in whichever aircraft they're fitted to. Different aircraft spell");
        sb.AppendLine("the same unit's controls differently; each spelling CLIKSTP knows is a *version* below. When a unit is fitted");
        sb.AppendLine("and switched on, its tool appears on the big encoder and the GPS keys drive it. A new spelling is an");
        sb.AppendLine("entry in your own `avionics.json`: see [Customizing](../customizing.md#avionics).");
        sb.AppendLine();

        sb.AppendLine("## Units");
        sb.AppendLine();
        sb.AppendLine("| Unit | Sim | Versions known | GPS keys | Needs the bridge for |");
        sb.AppendLine("|---|---|---|---|---|");
        foreach (var f in catalog.Families)
        {
            var actions = f.Bindings.Values.SelectMany(c => c)
                .SelectMany(c => new[] { c.Press, c.Release })
                .Select(TryParse).Where(a => a is not null).Cast<ActionSpec>().ToList();
            string sim = f.Id.StartsWith("xp-", StringComparison.OrdinalIgnoreCase) ? "X-Plane 12"
                : actions.Count > 0 ? SimName(Sim(actions)) : "MSFS 2024";
            var legends = catalog.Keys.Where(k => f.Bindings.ContainsKey(k.Function)).Select(k => k.Legend).ToList();
            var bridge = catalog.Keys
                .Where(k => f.Bindings.TryGetValue(k.Function, out var cands)
                            && cands.All(c => TryParse(c.Press)?.NeedsBridge == true))
                .Select(k => k.Legend).ToList();
            sb.AppendLine($"| {Cell(f.Label)} | {sim} | {f.Variants.Count} | " +
                $"{(legends.Count == 0 ? "none (knobs only)" : Cell(string.Join(" ", legends)))} | {Cell(string.Join(" ", bridge))} |");
        }
        sb.AppendLine();
        sb.AppendLine("*Needs the bridge for*: keys that only work with CLIKSTP's WASM bridge installed in MSFS (the installer puts it");
        sb.AppendLine("in your Community folder).");
        sb.AppendLine();

        if (coverage is null || coverage.Count == 0) return sb.ToString();

        // ----- aircraft checked -----
        var labels = catalog.Families.ToDictionary(f => f.Id, f => f.Label, StringComparer.OrdinalIgnoreCase);
        var aircraft = coverage.GroupBy(r => r["aircraft"]).OrderBy(g => Name(g.Key, aliases), StringComparer.OrdinalIgnoreCase).ToList();
        sb.AppendLine("## Aircraft checked");
        sb.AppendLine();
        sb.AppendLine($"The GPS keys predicted for each of the {aircraft.Count} MSFS aircraft captured so far, and how many have been");
        sb.AppendLine("tried on the bench. *Tested*: pressed in the sim and it worked. *Untested*: worked out from the unit's");
        sb.AppendLine("version, not yet tried. *To check*: the test notes disagree, or nothing was found.");
        sb.AppendLine();
        sb.AppendLine("| Aircraft | Units (on / off at capture) | Tested | Untested | To check |");
        sb.AppendLine("|---|---|---|---|---|");
        foreach (var g in aircraft)
        {
            var units = g.GroupBy(r => r["family"])
                .Select(u => $"{(labels.TryGetValue(u.Key, out var l) ? l : u.Key)} ({(u.First()["unit_state"] == "active" ? "on" : u.First()["unit_state"])})");
            int Count(params string[] statuses) => g.Count(r => statuses.Contains(r["status"], StringComparer.OrdinalIgnoreCase));
            sb.AppendLine($"| {Cell(Name(g.Key, aliases))} | {Cell(string.Join(", ", units))} | {Count("verified")} | " +
                $"{Count("predicted", "match")} | {Count("differs", "missing", "csv-only")} |");
        }
        sb.AppendLine();
        return sb.ToString();
    }

    private static string Name(string folder, IReadOnlyDictionary<string, string> aliases) =>
        aliases.TryGetValue(folder, out var name) ? $"{name} ({folder})" : folder;

    private static ActionSpec? TryParse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        try { return ActionSpec.Parse(text); }
        catch (FormatException) { return null; }
    }
}
