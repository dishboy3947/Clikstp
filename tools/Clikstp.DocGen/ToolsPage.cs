using System.Text;
using Clikstp.Core;
using Clikstp.Core.Avionics;
using static Clikstp.DocGen.Data;

namespace Clikstp.DocGen;

/// <summary>reference/tools.md: every shipped tool, by sim and layer, in the big encoder's order.</summary>
public static class ToolsPage
{
    public static string Write(ToolSet set, AvionicsCatalog catalog, IReadOnlyDictionary<string, string> docs)
    {
        var sb = new StringBuilder();
        sb.AppendLine(GeneratedNote);
        sb.AppendLine("# Tools");
        sb.AppendLine();
        sb.AppendLine("Every tool CLIKSTP ships, in the order the big encoder visits them. A tool appears only when the loaded");
        sb.AppendLine("aircraft can use it (the *Offered* line), so most aircraft show a handful, not all of these. Your own");
        sb.AppendLine("`tools.json` can hide, reorder, change or add tools: see [Customizing](../customizing.md).");
        sb.AppendLine();
        sb.AppendLine("Actions are written as in `tools.json` ([what they mean](../customizing.md#actions)).");
        sb.AppendLine("*Turn →* is clockwise, *Turn ←* counter-clockwise.");
        sb.AppendLine();

        var groups = set.Tools
            .Select(t => (Tool: t, Sim: Sim(ToolController.ToolActions(t))))
            .GroupBy(x => (x.Sim, x.Tool.Layer))
            .OrderBy(g => g.Key.Sim == "msfs" ? 0 : g.Key.Sim == "xplane" ? 1 : 2)
            .ThenBy(g => g.Key.Layer);

        foreach (var g in groups)
        {
            string layer = g.Key.Layer == PadLayer.FlightDirector ? "FD layer" : "normal layer";
            sb.AppendLine($"## {SimName(g.Key.Sim)}: {layer}");
            sb.AppendLine();
            sb.AppendLine(g.Key.Layer == PadLayer.FlightDirector
                ? "In the FD layer (double-tap or hold key 5) the big encoder visits only these."
                : "The big encoder visits these in the normal layer.");
            sb.AppendLine();
            foreach (var (tool, _) in g) WriteTool(sb, tool, catalog, docs);
        }
        return sb.ToString();
    }

    private static void WriteTool(StringBuilder sb, Tool t, AvionicsCatalog catalog, IReadOnlyDictionary<string, string> docs)
    {
        sb.AppendLine($"### {t.Label} {{ #{Anchor(t.Id)} }}");
        sb.AppendLine();
        if (docs.TryGetValue(t.Id, out var doc)) { sb.AppendLine(doc); sb.AppendLine(); }

        var facts = new List<string> { $"Id {Code(t.Id)}" };
        if (t.Display is not null && t.Display != t.Label) facts.Add($"screen shows {Code(t.Display)}");
        if (t.Readout is not null) facts.Add($"readout {Code(t.Readout)}");
        if (t.Pages.Count > 1) facts.Add($"{t.Pages.Count} pages");
        if (ToolController.ToolActions(t).Any(a => a.NeedsBridge) || t.Requires.Any(r => r.TrimStart('!').StartsWith("L:", StringComparison.OrdinalIgnoreCase)))
            facts.Add("**needs the CLIKSTP WASM bridge**");
        sb.AppendLine(string.Join(" · ", facts) + "  ");
        sb.AppendLine("**Offered:** " + Offered(t, catalog));
        sb.AppendLine();

        sb.AppendLine("| | Turn → | Turn ← | Press |");
        sb.AppendLine("|---|---|---|---|");
        for (int p = 0; p < t.Pages.Count; p++)
        {
            string page = t.Pages.Count > 1 ? $" (page {p + 1})" : "";
            Row(sb, "Left" + page, t.Pages[p].Left);
            Row(sb, "Right" + page, t.Pages[p].Right);
        }
        sb.AppendLine();
    }

    private static void Row(StringBuilder sb, string name, BoundControl c)
    {
        string press = Act(c.Press);
        if (c.Release is not null) press += (press.Length > 0 ? ", release " : "release ") + Act(c.Release);
        sb.AppendLine($"| {name} | {Act(c.Cw)} | {Act(c.Ccw)} | {press} |");
    }

    public static string Offered(Tool t, AvionicsCatalog catalog)
    {
        var parts = new List<string>();
        if (t.Unit is not null)
        {
            string label = catalog.FindFamily(t.Unit)?.Label ?? t.Unit;
            parts.Add($"when the aircraft has a {label}, switched on");
        }
        if (t.Requires.Count > 0)
            parts.Add("when the aircraft has " + string.Join(", ", t.Requires.Select(Requirement)));
        if (t.Aircraft is { Count: > 0 } aircraft)
        {
            var only = aircraft.Where(a => !a.StartsWith('!')).ToList();
            var not = aircraft.Where(a => a.StartsWith('!')).ToList();
            if (only.Count > 0) parts.Add("only in aircraft matching " + string.Join(" or ", only.Select(AircraftPattern)));
            if (not.Count > 0) parts.Add("not in " + string.Join(", ", not.Select(a => Code(a[1..]))));
        }
        return parts.Count == 0 ? "in every aircraft" : string.Join("; ", parts);
    }

    public static string Anchor(string id) => "tool-" + new string(id.Select(c => char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : '-').ToArray());
}
