using System.Text;
using Clikstp.Core;
using Clikstp.Core.Avionics;
using static Clikstp.DocGen.Data;

namespace Clikstp.DocGen;

/// <summary>reference/pad.md: what each key and encoder does, in the normal and FD layers.</summary>
public static class PadPage
{
    // Key numbers as the keymap counts them (firmware/qmk/keymaps/clikstp/keymap.c), four to a row.
    // True: key 1 is at the top left (rows 1-4, 5-8, 9-12, 13-16 from the top). Flip if the pad is the other way up.
    private static readonly bool KeyOneAtTop = true;

    public static string Write(ToolSet set, AvionicsCatalog catalog, IReadOnlyDictionary<string, string> docs)
    {
        var sb = new StringBuilder();
        sb.AppendLine(GeneratedNote);
        sb.AppendLine("# Pad keys and encoders");
        sb.AppendLine();
        sb.AppendLine("The DOIO KB16 rev2 has 16 keys and three encoders: two small ones (**left** and **right**) and the **big** one.");
        sb.AppendLine("The big encoder picks a tool; the small ones act on it (see [Tools](tools.md)). Key numbers are the");
        sb.AppendLine("ones the firmware uses.");
        sb.AppendLine();

        // ----- normal layer -----
        var keyLegend = catalog.Keys.ToDictionary(k => k.Key, k => k.Legend);
        sb.AppendLine("## Normal layer");
        sb.AppendLine();
        sb.AppendLine("The keys are GPS buttons for the selected GPS (or the aircraft's main one when the selected tool isn't a");
        sb.AppendLine("GPS). Key 1 is the RGB lighting layer and key 5 the FD layer: hold for as long as you need it, or");
        sb.AppendLine("double-tap to stay in it and double-tap again to leave.");
        sb.AppendLine();
        Grid(sb, n => n switch
        {
            1 => "RGB layer",
            5 => "FD layer",
            _ => keyLegend.TryGetValue(n, out var l) ? l : "",
        });

        sb.AppendLine("| Key | Legend | Does |");
        sb.AppendLine("|---|---|---|");
        foreach (var k in catalog.Keys.OrderBy(k => k.Key))
            sb.AppendLine($"| {k.Key} | {Cell(k.Legend)} | {Cell(Function(k.Function))} |");
        sb.AppendLine();
        sb.AppendLine("Hold keys 13 and 16 together for 3 seconds to put the pad in its bootloader, for flashing new firmware.");
        sb.AppendLine();

        // ----- GPS support per unit -----
        sb.AppendLine("### Which GPS keys each unit has");
        sb.AppendLine();
        sb.AppendLine("A ✓ means CLIKSTP knows how to press that button on that unit, in at least one aircraft's version of");
        sb.AppendLine("it. Which aircraft: [Avionics](avionics.md).");
        sb.AppendLine();
        var families = catalog.Families.Where(f => f.Bindings.Count > 0).ToList();
        sb.AppendLine("| Key | " + string.Join(" | ", families.Select(f =>
            Cell(f.Label) + (f.Id.StartsWith("xp-", StringComparison.OrdinalIgnoreCase) ? " (X-Plane)" : ""))) + " |");
        sb.AppendLine("|---|" + string.Concat(families.Select(_ => "---|")));
        foreach (var k in catalog.Keys.OrderBy(k => k.Key))
            sb.AppendLine($"| {k.Key} {Cell(k.Legend)} | " +
                string.Join(" | ", families.Select(f => f.Bindings.ContainsKey(k.Function) ? "✓" : "")) + " |");
        sb.AppendLine();

        // ----- FD layer -----
        var byKey = set.FdKeyList.GroupBy(k => k.Key).OrderBy(g => g.Key).ToList();
        sb.AppendLine("## FD layer");
        sb.AppendLine();
        sb.AppendLine("Double-tap (or hold) key 5: the screen shows **FD** on its top row, the keys select autopilot modes, and the");
        sb.AppendLine("big encoder visits the flight-director tools (heading, altitude, vertical speed, courses). Double-tap key 5");
        sb.AppendLine("again to go back.");
        sb.AppendLine();
        Grid(sb, n => n switch
        {
            1 => "RGB layer",
            5 => "FD layer",
            _ => string.Join(" / ", set.FdKeyList.Where(k => k.Key == n).Select(k => k.Label).Distinct(StringComparer.OrdinalIgnoreCase)),
        });

        var toolLabels = set.Tools.ToDictionary(t => t.Id, t => t.Label, StringComparer.OrdinalIgnoreCase);
        sb.AppendLine("| Key | Label | Sim | Press | Offered | Brings up |");
        sb.AppendLine("|---|---|---|---|---|---|");
        foreach (var g in byKey)
            foreach (var k in g)
            {
                var actions = new[] { k.Press, k.Release }.Where(a => a is not null).Cast<ActionSpec>().ToList();
                string press = Act(k.Press) + (k.Release is null ? "" : ", release " + Act(k.Release));
                var conditions = new List<string>();
                if (k.Requires is { Count: > 0 } req) conditions.Add("has " + string.Join(", ", req.Select(Requirement)));
                if (k.Aircraft is { Count: > 0 } ac) conditions.Add("aircraft " + string.Join(", ", ac.Select(AircraftPattern)));
                string offered = conditions.Count == 0 ? "always" : string.Join("; ", conditions);
                if (docs.TryGetValue(k.Id, out var doc)) offered += (offered.Length > 0 ? ". " : "") + Cell(doc);
                string select = k.Select is null ? "" : toolLabels.TryGetValue(k.Select, out var l)
                    ? $"[{Cell(l)}](tools.md#{ToolsPage.Anchor(k.Select)})" : Code(k.Select);
                sb.AppendLine($"| {k.Key} | {Cell(k.Label)} | {SimName(Sim(actions))} | {press} | {offered} | {select} |");
            }
        sb.AppendLine();
        sb.AppendLine("When a key has more than one entry for a sim, the first one the loaded aircraft can use is the one it does.");
        sb.AppendLine();

        // ----- encoders -----
        sb.AppendLine("## Encoders");
        sb.AppendLine();
        sb.AppendLine("| Encoder | Turn | Press |");
        sb.AppendLine("|---|---|---|");
        sb.AppendLine("| Big | picks the next or previous tool (the screen shows it; CLIKSTP can say its name) | depends on the tool |");
        sb.AppendLine("| Left | whatever the tool gives it: the MHz on a radio, the coarse step on most others | the tool's left press |");
        sb.AppendLine("| Right | the kHz on a radio, the fine step on most others | the tool's right press |");
        sb.AppendLine();
        sb.AppendLine("In the RGB layer the encoders change the pad's lighting instead.");
        return sb.ToString();
    }

    /// <summary>The 4×4 key grid, each key with its number and what it's for in this layer.</summary>
    private static void Grid(StringBuilder sb, Func<int, string> label)
    {
        sb.AppendLine("<table class=\"clikstp-pad\">");
        var rows = Enumerable.Range(0, 4).Select(r => Enumerable.Range(r * 4 + 1, 4).ToArray()).ToList();
        if (!KeyOneAtTop) rows.Reverse();
        foreach (var row in rows)
        {
            sb.Append("<tr>");
            foreach (int n in row)
            {
                string text = System.Net.WebUtility.HtmlEncode(label(n));
                sb.Append($"<td><span class=\"key-number\">{n}</span><br>{(text.Length > 0 ? text : "&nbsp;")}</td>");
            }
            sb.AppendLine("</tr>");
        }
        sb.AppendLine("</table>");
        sb.AppendLine();
    }

    /// <summary>A catalog key function in words.</summary>
    private static string Function(string f) => f switch
    {
        "range.out" => "Map range out (zoom out)",
        "range.in" => "Map range in (zoom in)",
        "dto" => "Direct-To",
        "menu" => "MENU (HOME on a GTN)",
        "msg" => "Messages",
        "clr" => "Clear (held as long as the key is)",
        "ent" => "Enter",
        "cdi" => "CDI source (GPS / VLOC)",
        "obs" => "OBS mode",
        "fpl" => "Flight plan page",
        "proc" => "Procedures page",
        _ => f,
    };
}
