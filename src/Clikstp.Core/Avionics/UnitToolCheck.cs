namespace Clikstp.Core.Avionics;

/// <summary>
/// Checks that every unit tool in tools.json fits the avionics catalog: its unit exists, and every placeholder its
/// actions leave open ({unit}, {h}...) is filled by every spelling of that unit. A gap would otherwise show up only as
/// a knob that does nothing in one aircraft. Run at start-up and on reload (problems are logged), and in the tests.
/// </summary>
public static class UnitToolCheck
{
    public static IReadOnlyList<string> Problems(ToolSet tools, AvionicsCatalog catalog)
    {
        var problems = new List<string>();
        foreach (var tool in tools.Tools)
        {
            if (tool.Unit is null) continue;
            var family = catalog.FindFamily(tool.Unit);
            if (family is null)
            {
                problems.Add($"Tool \"{tool.Id}\": no unit \"{tool.Unit}\" in the avionics catalog, so it never shows.");
                continue;
            }

            var actions = tool.Pages
                .SelectMany(p => new[] { p.Left, p.Right })
                .SelectMany(c => new[] { c.Cw, c.Ccw, c.Press, c.Release })
                .OfType<ActionSpec>()
                .Select(a => a.ToString())
                .ToList();

            foreach (var variant in family.Variants)
                foreach (var text in actions)
                {
                    var left = ToolConfigLoader.Placeholders(AvionicsCatalog.Fill(text, variant)).Distinct().ToList();
                    if (left.Count > 0)
                        problems.Add($"Tool \"{tool.Id}\": {string.Join(", ", left.Select(n => "{" + n + "}"))} isn't filled by " +
                                     $"{tool.Unit} spelling \"{variant.Id}\" (in {text}).");
                }
        }
        return problems;
    }
}
