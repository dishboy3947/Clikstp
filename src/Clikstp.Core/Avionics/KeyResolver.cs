namespace Clikstp.Core.Avionics;

/// <summary>What one key does for a unit on this aircraft.</summary>
public sealed record KeyBinding(int Key, string Legend, ActionSpec Press, ActionSpec? Release);

/// <summary>A family found on the loaded aircraft: which spelling it uses, whether it's switched on, and its keys.</summary>
public sealed record ResolvedFamily(Family Family, UnitVariant Variant, bool Active, IReadOnlyDictionary<int, KeyBinding> Keys)
{
    public string Label => Family.Label;
}

/// <summary>
/// Works out, for the loaded aircraft, which avionics are present and what every pad key does for each. Pure: it only
/// asks whether input events exist and what an L-var reads, so it's cheap to rerun whenever either changes.
/// </summary>
public static class KeyResolver
{
    /// <param name="hasEvent">True when the aircraft has this input event.</param>
    /// <param name="lvar">An L-var's current value, or null if unknown (treated as 0: not disabled).</param>
    public static IReadOnlyList<ResolvedFamily> Resolve(AvionicsCatalog catalog, Func<string, bool> hasEvent, Func<string, double?> lvar)
    {
        var result = new List<ResolvedFamily>();

        foreach (var family in catalog.Families)
        {
            // The spelling this aircraft uses: the first variant whose detect events exist and that's switched on, or
            // else the first that exists. "Switched on" matters when one aircraft has two spellings of a unit (the
            // Black Square TBM 850 has AS530_1_ and AS530_2_ events; only the second is fitted).
            var present = family.Variants.Where(v => v.DetectAll.All(d => d.StartsWith('!') ? !hasEvent(d[1..]) : hasEvent(d))).ToList();
            if (present.Count == 0) continue;
            var variant = present.FirstOrDefault(v => IsActive(v, lvar)) ?? present[0];

            bool active = IsActive(variant, lvar);

            var keys = new Dictionary<int, KeyBinding>();
            foreach (var spec in catalog.Keys)
            {
                if (!family.Bindings.TryGetValue(spec.Function, out var candidates)) continue;
                foreach (var c in candidates)
                {
                    if (c.Style is not null && c.Style != variant.Style) continue;
                    if (!c.Requires.All(r => hasEvent(AvionicsCatalog.Fill(r, variant)))) continue;

                    var press = ActionSpec.Parse(AvionicsCatalog.Fill(c.Press, variant));
                    var release = c.Release is null ? null : ActionSpec.Parse(AvionicsCatalog.Fill(c.Release, variant));
                    keys[spec.Key] = new KeyBinding(spec.Key, spec.Legend, press, release);
                    break;
                }
            }

            result.Add(new ResolvedFamily(family, variant, active, keys));
        }

        return result;
    }

    /// <summary>
    /// Switched on unless the disabled L-var reads 1, or the enabled rule isn't met. Unread L-vars: a disabled flag
    /// that hasn't been read counts as "not disabled" (keys work before the first report); an enabled rule that hasn't
    /// been read counts as "not enabled", since L-var names outlive their aircraft and an unproven unit would
    /// otherwise appear in every later aircraft.
    /// </summary>
    public static bool IsActive(UnitVariant variant, Func<string, double?> lvar)
    {
        if (variant.Disabled is not null && lvar(variant.Disabled) == 1) return false;
        if (variant.EnabledLVar is not null)
        {
            if (lvar(variant.EnabledLVar) is not { } v) return false;
            bool met = variant.EnabledOp switch
            {
                EnabledOp.HasBit => ((long)v & (long)variant.EnabledValue) != 0,
                EnabledOp.Equals => v == variant.EnabledValue,
                _ => v != variant.EnabledValue,
            };
            if (!met) return false;
        }
        return true;
    }

    /// <summary>The L-vars that decide whether units are switched on (disabled and enabled ones); the sim should watch these.</summary>
    public static IEnumerable<string> DisabledVariables(AvionicsCatalog catalog) =>
        catalog.Families.SelectMany(f => f.Variants).SelectMany(v => new[] { v.Disabled, v.EnabledLVar })
            .OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase);
}
