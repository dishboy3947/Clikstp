#!/usr/bin/env python3
"""
Avionics key coverage: predicts what each pad key does in every captured aircraft, and checks the prediction
against the hand-tested key-mapping CSV.

    python coverage.py RECON_DIR [--csv keymap.csv] [--data ../../data/avionics] [--out DIR]

RECON_DIR is %APPDATA%\\CLIKSTP\\recon (the folder with index.csv and aircraft\\). Writes coverage.md and
coverage.csv to --out (default: current folder). Standard library only.

For each aircraft: which avionics families are present (their 'detect' input event exists), whether the unit was
switched off at capture time (its XMLVAR_GPS_DISABLED_* L-var read 1), and for each key the first candidate action
whose required input events all exist. The CSV's tested rows are then compared:
  verified   the CSV's action matches the prediction and is marked verified
  match      matches, not yet marked verified
  differs    the CSV uses another action (look at both)
  csv-only   the CSV has an action but no candidate resolved
  predicted  untested; the naming scheme predicts this action
  missing    no candidate resolved and nothing in the CSV
Also flags CSV actions whose input event doesn't exist on that aircraft (usually a typo).
"""

import argparse
import csv
import json
import os
import re
import sys


def load_json(path):
    with open(path, encoding="utf-8") as f:
        return json.load(f)


def read_csv_rows(path):
    with open(path, newline="", encoding="utf-8-sig") as f:
        return list(csv.reader(f))


def load_aircraft(recon_dir):
    """{slug: {"events": set(names), "lvars": {name: value}}}"""
    base = os.path.join(recon_dir, "aircraft")
    result = {}
    if not os.path.isdir(base):
        sys.exit(f"No aircraft folder in {recon_dir}")
    for slug in sorted(os.listdir(base)):
        folder = os.path.join(base, slug)
        ev_path = os.path.join(folder, "inputevents.csv")
        if not os.path.isfile(ev_path):
            continue
        rows = read_csv_rows(ev_path)
        events = {r[0] for r in rows[1:] if r}
        lvars = {}
        lv_path = os.path.join(folder, "lvars.csv")
        if os.path.isfile(lv_path):
            for r in read_csv_rows(lv_path)[1:]:
                if len(r) >= 2:
                    try:
                        lvars[r[0]] = float(r[1])
                    except ValueError:
                        pass
        result[slug] = {"events": events, "lvars": lvars, "upper": {e.upper() for e in events}}
    return result


def normalize_action(text):
    """'bvar X' -> 'bvar:X'; trims; '' stays ''."""
    t = (text or "").strip()
    if not t:
        return ""
    for verb in ("bvar", "hvar", "calc", "lvar"):
        if t.lower().startswith(verb + " "):
            return verb + ":" + t[len(verb) + 1:].strip()
    return t


def action_event(action):
    """The input event an input: action writes, or None."""
    if action.lower().startswith("input:"):
        body = action[6:]
        return body.split("=", 1)[0].strip()
    return None


def fill(template, variant):
    out = template
    for key in ("unit", "range"):
        if key in variant:
            out = out.replace("{" + key + "}", variant[key])
    for key, value in variant.get("vars", {}).items():
        out = out.replace("{" + key + "}", value)
    return out


def enabled_rule(variant):
    """A variant's "enabled" rule as (lvar, op, value): {"lvar", "bit"} or text like "L:G5 == 1"."""
    rule = variant.get("enabled")
    if not rule:
        return None
    if isinstance(rule, dict):
        return (rule["lvar"], "&", float(rule["bit"]))
    m = re.match(r"^(?:L:)?([^\s&=!]+)\s*(&|==|!=)\s*(-?[0-9.]+)$", rule.strip(), re.I)
    if not m:
        raise ValueError(f"bad enabled rule {rule!r}")
    return (m.group(1), m.group(2), float(m.group(3)))


def resolve(aircraft, data):
    """[(family, variant, active, {key: (press, release)})] for every family present on the aircraft."""
    found = []
    for fam_id, fam in data["families"].items():
        for variant in fam["variants"]:
            detect = variant["detect"] if isinstance(variant["detect"], list) else [variant["detect"]]
            def has(name):
                if name.startswith("!"):
                    return not has(name[1:])
                if name.startswith("L:"):
                    return name[2:] in aircraft["lvars"]
                return name in aircraft["events"]
            if not all(has(d) for d in detect):
                continue
            disabled = variant.get("disabled")
            active = not (disabled and aircraft["lvars"].get(disabled) == 1.0)
            rule = enabled_rule(variant)
            if rule:
                name, op, want = rule
                value = aircraft["lvars"].get(name)
                if value is None:
                    active = False   # an enabled rule that can't be read counts as not met, as in the app
                elif op == "&":
                    active = active and (int(value) & int(want)) != 0
                elif op == "==":
                    active = active and value == want
                else:
                    active = active and value != want
            keys = {}
            bindings = data["bindings"][fam["bindings"]] if fam.get("bindings") else {}
            for key, spec in data["keys"].items():
                if spec["function"] not in bindings:
                    continue   # the unit has no such button (a GTN has only HOME and Direct-To)
                choice = None
                for cand in bindings[spec["function"]]:
                    if "style" in cand and cand["style"] != variant.get("style"):
                        continue
                    needs = [fill(r, variant) for r in cand.get("requires", [])]
                    if all(n in aircraft["events"] for n in needs):
                        choice = (fill(cand["press"], variant), fill(cand.get("release", ""), variant))
                        break
                keys[key] = choice
            found.append((fam_id, variant, active, keys))
            break   # first matching variant per family
    return found


# Family names the CSV may use for the same thing.
FAMILY_ALIASES = {"as1000": "g1000", "g1000nxi": "g1000", "gns530w": "gns530", "gns430w": "gns430"}


def load_keymap(path, aliases):
    """{(slug, family, key): {"press", "release", "verified", "notes", "name"}} plus unknown aircraft names."""
    rows = read_csv_rows(path)
    start = next((i for i, r in enumerate(rows) if r and r[0].strip().lower() == "aircraft"), None)
    if start is None:
        sys.exit("No header row starting with 'aircraft' in the CSV")
    header = [h.strip().lower() for h in rows[start]]
    col = {name: header.index(name) for name in header if name}
    out, unknown = {}, set()
    for r in rows[start + 1:]:
        if not r or not r[0].strip():
            continue
        get = lambda name: r[col[name]].strip() if name in col and col[name] < len(r) else ""
        name = get("aircraft")
        slug = aliases.get(name)
        if not slug:
            unknown.add(name)
            continue
        family = FAMILY_ALIASES.get(get("family").lower(), get("family").lower())
        out[(slug, family, get("key"))] = {
            "name": name,
            "press": normalize_action(get("press")),
            "release": normalize_action(get("release")),
            "verified": get("verified").lower() in ("yes", "y", "true", "1"),
            "notes": get("notes"),
        }
    return out, unknown


def compare(pred, row):
    if row and row["press"]:
        if pred is None:
            return "csv-only"
        same = row["press"].lower() == pred[0].lower()
        if same:
            return "verified" if row["verified"] else "match"
        return "differs"
    return "predicted" if pred else "missing"


def main():
    here = os.path.dirname(os.path.abspath(__file__))
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("recon")
    ap.add_argument("--csv")
    ap.add_argument("--data", default=os.path.join(here, "..", "..", "data", "avionics"))
    ap.add_argument("--out", default=".")
    args = ap.parse_args()

    data = load_json(os.path.join(args.data, "msfs.json"))
    aliases = {k: v for k, v in load_json(os.path.join(args.data, "aircraft-aliases.json")).items() if not k.startswith("_")}
    fleet = load_aircraft(args.recon)
    keymap, unknown = load_keymap(args.csv, aliases) if args.csv else ({}, set())
    by_slug_name = {v: k for k, v in aliases.items()}

    md, rows, warnings = [], [], []
    totals = {}
    md.append("# Avionics key coverage\n")
    md.append(f"{len(fleet)} aircraft from the recon collection."
              + (f" Checked against `{os.path.basename(args.csv)}`." if args.csv else "") + "\n")
    md.append("Status: **verified** tested and matches · **match** matches, not marked verified · **differs** the CSV uses "
              "another action · **csv-only** only the CSV has one · **predicted** untested, from the naming scheme · "
              "**missing** nothing found.\n")

    for slug, aircraft in fleet.items():
        found = resolve(aircraft, data)
        title = slug + (f" ({by_slug_name[slug]})" if slug in by_slug_name else "")
        md.append(f"\n## {title}\n")
        if not found:
            md.append("No GNS or G1000 unit found.\n")
            continue
        for fam_id, variant, active, keys in found:
            rule = enabled_rule(variant)
            why = (f"`{rule[0]} {rule[1]} {rule[2]:g}` not met" if rule
                   else f"`{variant.get('disabled')}` = 1")
            state = "active" if active else f"**switched off at capture** ({why})"
            md.append(f"\n**{data['families'][fam_id]['label']}**, scheme `{variant['id']}`, {state}\n")
            md.append("| Key | Legend | Action | Status | Note |\n|---|---|---|---|---|")
            for key, spec in sorted(data["keys"].items(), key=lambda kv: int(kv[0])):
                if key not in keys:
                    continue   # no such button on this unit
                pred = keys[key]
                row = keymap.get((slug, fam_id, key))
                status = compare(pred, row)
                totals[status] = totals.get(status, 0) + 1
                shown = pred[0] + (f" / {pred[1]}" if pred and pred[1] else "") if pred else ""
                note = ""
                if status == "differs":
                    note = f"CSV: `{row['press']}`"
                elif status == "csv-only":
                    shown = row["press"] + (f" / {row['release']}" if row["release"] else "")
                if row and row["press"]:
                    ev = action_event(row["press"])
                    if ev and ev not in aircraft["events"]:
                        fix = f" (exists in other case?)" if ev.upper() in aircraft["upper"] else ""
                        msg = f"CSV event `{ev}` isn't on this aircraft{fix}"
                        note = (note + "; " if note else "") + msg
                        warnings.append(f"{title}, {fam_id} key {key}: {msg}")
                    if row["press"].lower().startswith("input:") and "=" not in row["press"]:
                        msg = "CSV action has no `=value`"
                        note = (note + "; " if note else "") + msg
                        warnings.append(f"{title}, {fam_id} key {key}: {msg}")
                    if row["notes"]:
                        note = (note + "; " if note else "") + row["notes"]
                md.append(f"| {key} | {spec['legend']} | `{shown}` | {status} | {note} |" if shown else
                          f"| {key} | {spec['legend']} |  | {status} | {note} |")
                rows.append([slug, fam_id, variant["id"], "active" if active else "off", key, spec["legend"],
                             pred[0] if pred else "", pred[1] if pred else "", status,
                             row["press"] if row else "", note])

    md.insert(3, "\n**Totals:** " + ", ".join(f"{k} {v}" for k, v in sorted(totals.items())) + "\n")
    if warnings or unknown:
        md.append("\n## Things to fix in the CSV\n")
        md.extend(f"- {w}" for w in warnings)
        md.extend(f"- Aircraft name `{u}` isn't in aircraft-aliases.json" for u in sorted(unknown))

    os.makedirs(args.out, exist_ok=True)
    with open(os.path.join(args.out, "coverage.md"), "w", encoding="utf-8") as f:
        f.write("\n".join(md) + "\n")
    with open(os.path.join(args.out, "coverage.csv"), "w", newline="", encoding="utf-8") as f:
        w = csv.writer(f)
        w.writerow(["aircraft", "family", "scheme", "unit_state", "key", "legend", "press", "release", "status",
                    "csv_press", "note"])
        w.writerows(rows)
    print(f"{len(fleet)} aircraft; " + ", ".join(f"{k} {v}" for k, v in sorted(totals.items())))
    for w_ in warnings:
        print("  ! " + w_)


if __name__ == "__main__":
    main()
