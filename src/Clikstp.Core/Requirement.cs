using System.Globalization;

namespace Clikstp.Core;

/// <summary>Parsing for the value form of a tool requirement: "L:NAME==1" or "L:NAME!=1".</summary>
public static class Requirement
{
    public static bool TryParseValue(string text, out string name, out bool equals, out double value)
    {
        name = "";
        equals = false;
        value = 0;

        var s = text.Trim();
        if (s.Length < 3 || char.ToUpperInvariant(s[0]) != 'L' || s[1] != ':') return false;

        int at = s.IndexOf("!=", StringComparison.Ordinal);
        int len = 2;
        if (at < 0) { at = s.IndexOf("==", StringComparison.Ordinal); equals = true; }
        if (at < 0) return false;

        name = s[2..at].Trim();
        return name.Length > 0 &&
               double.TryParse(s[(at + len)..].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }

    /// <summary>
    /// A requirement with a * in it is a pattern: some input event (or, in X-Plane, command or dataref) must match it,
    /// or, with "!", none may. "*FLC*" means the cockpit has an FLC button, whatever the aircraft calls it.
    /// </summary>
    public static bool IsPattern(string text) => text.Contains('*');

    /// <summary>Whether a name matches a pattern: * stands for anything, case doesn't matter.</summary>
    public static bool Matches(string pattern, string name)
    {
        var re = "^" + string.Join(".*", pattern.Split('*').Select(System.Text.RegularExpressions.Regex.Escape)) + "$";
        return System.Text.RegularExpressions.Regex.IsMatch(name, re, System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
    }
}
