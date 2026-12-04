# Avionics findings: 13 aircraft, 2026-10-23

From recon collection and `keypad_layout_recon.csv`. The per-key, per-aircraft detail is in
[coverage/coverage.md](coverage/coverage.md); the naming schemes are in [../data/avionics/msfs.json](../data/avionics/msfs.json).

## Headline

All 11 GPS keys resolve on all 13 aircraft from just **6 naming schemes**. 75 key mappings are confirmed (48 marked
verified, 27 matching but not yet marked), 125 are predicted (4 of them the Comanche GTN keys) by the schemes and still untested, and **none are
missing**. The only mismatches are two typos in the CSV.

## Naming schemes

| Scheme | Unit prefix | Aircraft | Range +/- | Disabled L-var |
|---|---|---|---|---|
| `wt-as530` | `AS530_` | Asobo 172, Baron, Bonanza, C182RG, DHC-6, L-39, V35, PA-24 | `AS530_RANGE_ZOOM` =0/=1, else `INSTRUMENT_RANGE_ZOOM_OUT/IN_GNS530` or `_[UID]` | `XMLVAR_GPS_DISABLED_AS530_1` |
| `wt-as430` | `AS430_` | Baron, Bonanza, PA-28, DHC-6, PA-24 | `AS430_RANGE_ZOOM` =0/=1 | `XMLVAR_GPS_DISABLED_AS430_1` |
| `asobo-gns430` | `AS430_GNS430_` | Asobo 172 | `INSTRUMENT_RANGE_ZOOM_OUT/IN_GNS430` | `XMLVAR_GPS_DISABLED_AS430_1` |
| `uid-as430` | `AS430_[UID]_` | DV20, AT-802 | `INSTRUMENT_RANGE_ZOOM_OUT/IN_[UID]` | `XMLVAR_GPS_DISABLED_AS430_1` |
| G1000 `wt-indexed` | `AS1000_MFD_1_…` / `AS1000_PFD_1_…` | COWS DA40 | `AS1000_MFD_1_RANGE_ZOOM` =0/=1 | – |
| G1000 `asobo` | `AS1000_…_MFD` / `…_PFD` | Asobo DA40 | `AS1000_RANGE_ZOOM_MFD` =0/=1 | – |

Within a GNS scheme the button names are identical: `{unit}_DIRECTTO`, `_MENU`, `_MSG`, `_ENT`, `_CDI`, `_OBS`,
`_FPL`, `_PROC`, and CLR is `bvar:{unit}_CLR_Push` / `_Release` (the B: name isn't case-sensitive: `_PUSH` worked
too). The only extra variation is range zoom, which has three spellings handled as fallbacks in order.

G1000 keys that aren't on the bezel use PFD softkeys: MSG = softkey 12, CDI = 6, OBS = 5. That held on both DA40s,
but softkey positions depend on the G1000 version, so check one other G1000 aircraft (a G1000 NXi 172, say)
before trusting it everywhere.

## Which unit is installed

Confirmed: the PA-28's tablet swap from GNS to GTN flipped `XMLVAR_GPS_DISABLED_AS430_1` 0 → 1 and
`XMLVAR_GPS_DISABLED_GTN750` 1 → 0 in the same instant (watch.log 09:59:17), and back again at 10:01:43. So:

- A unit's keys are offered when its events exist **and** its `XMLVAR_GPS_DISABLED_*` L-var isn't 1.
- The app watches those L-vars, so a tablet swap mid-flight switches the tools without reloading.
- The GTN variable has no `_1` suffix in Carenado aircraft (`XMLVAR_GPS_DISABLED_GTN750`) but has one elsewhere
  (`_GTN750_1`, `_GTN650_2`); detection should accept both.

**Caveat: L-vars outlive the aircraft.** Once registered they stay for the whole sim session, so a later aircraft's
list includes earlier aircraft's L-vars with stale values (the L-39, AT-802 and V35 show PMS50/TDS/KLN variables they
don't use). Only read a unit's disabled variable when that unit's own events exist; the WT GNS sets it on load.

## Aircraft that need a decision

| Aircraft | At capture | Question |
|---|---|---|
| A2A PA-24 Comanche | GNS 530 and 430 **off**, PMS50 GTN 650 + 750 **running** | Configured with GTNs, so the GNS keys correctly go dark. A GTN family is needed for this aircraft. |
| Black Square Bonanza | GNS 530/430 **off**, `GTN750_1` / `GTN650_2` disabled = 0, PMS50 installed but not running, TDS inactive | Which GPS was in the panel? Probably the WT GTN (`XMLVAR_GPS_DISABLED_WTT` = 0). |
| Black Square Baron | GNS 530/430 **off**, and every GTN / WTT / KLN / TDS variable = 1 | Which avionics were selected? Nothing reads as active. |

## CSV fixes

- Asobo 172, GNS 430, key 9 (MSG): `AS430_GNS_430_MSG` → `AS430_GNS430_MSG` (extra underscore; that event doesn't
  exist).
- Asobo DA40, G1000, key 11 (CLR): `input:AS1000_CLR_MFD` → `input:AS1000_CLR_MFD=1`.
- DHC-6, GNS 430, key 13 (CDI): your note says it changes the 530's CDI. That's the aircraft's own wiring; leave as is
  unless it proves to be our bug.

## Still to test

The schemes predict these; one or two button presses each would confirm them.

- **CLR on the Asobo 172's 530** (`bvar:AS530_CLR_Push` / `_Release`).
- **DV20** everything except MSG, especially range zoom (`INSTRUMENT_RANGE_ZOOM_OUT/IN_[UID]`).
- **One `wt-as530`-only aircraft** (C182RG or V35) to confirm `AS530_RANGE_ZOOM` there.
- **L-39**: its 530 uses the `[UID]` range zoom, an unusual pairing worth one press.
- **AT-802**: same scheme as the DV20, so the DV20 test covers it.
- **Black Square** aircraft after setting them to GNS in the tablet.

## Next families

1. **A2A Comanche panel (Recon watch, 2026-10-23):** the tablet's choice is in `L:AvionicsConfiguration`, a bitmask:
   2 = GNS 430, 4 = GNS 530, 8 = GTN 750, 16 = GTN 650 (0 = NO GPS, 6 = 530 + 430, 24 = both GTNs). The 430's
   disabled L-var is `XMLVAR_GPS_DISABLED_AS430_2` (`_1` stays 1), and switching the GTN 650 off changes no disabled
   L-var at all, so the catalog has A2A variants (detected by `GTN*_HOMEPUSH_TOGGLE`) that use the bitmask. All GNS
   input events exist in every configuration, so presence alone can't tell what's in the panel.
   **Done for the Comanche (2026-10-23):** families `gtn750` / `gtn650` in `msfs.json`. HOME and Direct-To are the only
   bezel buttons; they're H-events (`H:GTN750_HomePush`, `H:GTN750_DirectToPush`, same for 650), fired as calculator
   code, on the MENU and D-> keys.
   **2026-11-07, from PMS50's own events list (`events.pdf` in its documentation folder):** the touch-screen buttons
   have H-events too, so the GTN now has MSG, CLR (= BACK), ENT (= ENTER), CDI, OBS and + / − (ZOOM_OUT / ZOOM_IN);
   those only act while that button is on the current page. FPL and PROC jump to the Flight Plan and Procedures pages
   (`GoToPage-HOME-PageFlighPlan`, PMS50's spelling; `GoToPage-HOME-PageProcs`) and need PMS50 premium. Not yet
   bench-tested. The prefix rule from the list: `GTN750` / `GTN650` for the unit on COM1/NAV1, `GTN750_2` / `GTN650_2`
   on COM2/NAV2, so an aircraft with a lone GTN 650 on COM1 needs `GTN650`, not the catalog's `GTN650_2`. Also in the
   list: `L:GTN750_CURRENT_PAGE_x` (premium) gives the page on screen, a possible readout. Detected by `GTN750/650_HOMEPUSH_TOGGLE`; the 750 is switched off by
   `XMLVAR_GPS_DISABLED_GTN750`, the 650 has no known disabled L-var. Original note:
   **GTN 650/750 (PMS50, and TDS GTNxi).** The Comanche exposes only `GTN650/750_HOMEPUSH_TOGGLE`, `_KNOBLARGE_DRAG`
   and `_VOL_*` as input events; the rest of the GTN is touch-screen and probably reached through PMS50's own
   H-events. Next recon: in the Comanche with GTNs, press GTN buttons on screen with watch mode on.
2. **Black Square TBM 850 (recon 2026-10-26):** GNS 530 as unit 2 (`AS530_2_` events; `AS530_1_` events exist too,
   switched off by `XMLVAR_GPS_DISABLED_AS530_1` = 1) and a PMS50 GTN 750 with **no input events**: found by
   `L:PMS50_GTN750_INSTALLED` + `L:PMS50_GTN750_RUNNING`, on while RUNNING is 1, driven by PMS50's H-events (same names
   as in the Comanche). L-var names outlive their aircraft (other captures list PMS50 L-vars at 0), so both must exist
   and the unit stays off until RUNNING has been read. Confirmed in the sim (TBM 850, 310R, 2026-10-26).
3. **Milviz 310R (recon 2026-10-26):** GNS 530/430 input events present but switched off by
   `XMLVAR_GPS_DISABLED_AS530_1` / `AS430_1` = 1, with PMS50 GTN 750 + 650 running (found by their L-vars, as in the
   TBM). Dual G5s as plain numbered events: `AS5_1_KNOB`, `AS5_2_KNOB` (+ `_KNOB_BUTTON`); push assumed to be
   `B:AS5_n_Knob_Button_Push` / `_Release`, untested. `L:C310_TAB_G5` = 1 puts the G5s in the panel (confirmed); the G5 tools follow it. GTNs confirmed working.
4. **Carenado 182Q (recon 2026-10-26):** GNS 430 spelled `AS430_AS430_` (new variant `carenado-as430`), 530 plain
   `AS530_`; map zoom for both through `INSTRUMENT_RANGE_ZOOM_IN/OUT_AS430` / `_AS530` (bench: works for the 430).
   CLR is `B:AS430_AS430_CLR_Push` / `_Release` (bench, 2026-10-27). Also has Carenado's own PMS / TDS GTN input events (`RADIO_HOME_PMS_GTN750` ...), not used yet.
5. **G3X / G5**: G5 knob and push work. G3X Touch (WT; Parallel 42 Kitfox, two displays, recon 2026-10-26):
   input events `AS3X_TOUCH_n_` + `BACK`, `DIRECTTO`, `MENU`, `NEAREST`, `KNOB_INNER_L/R`, `KNOB_OUTER_L/R`,
   `KNOB_INNER_BUTTON_L/R`. Families `g3x1` / `g3x2` (D->, MENU, BACK on CLR) and four knob tools added, not yet
   bench-tested. NEAREST has no key.

## A2A PA-24 Comanche: lights (2026-10-29)

L-vars, so they need the bridge. Tools `pa24-lights` ("Lights") and `pa24-spotlight` ("Portable spotlight") are
offered only in the Comanche. Each tool needs the L-var **and** one of the Comanche's own input events
(`SWITCH_LIGHT_RED_TOGGLE`, `PORTABLELAMP_DIMMER_DRAG`). The L-var alone wasn't enough: the sim keeps L-var names for
the whole session, so after the Comanche the tools showed, dead, in the next aircraft (2026-10-29). Input
events are listed afresh for each aircraft, and these two appear in no other captured aircraft.

**Rule for aircraft-specific tools:** pin them with an input event of that aircraft, never with an L-var alone.
Per-aircraft profiles (#11) will make this a matter of the aircraft's folder instead.

| L-var | What it is | Tool |
|---|---|---|
| `CabinRedLightSwitch` | Red cabin light, 0 / 1 | Lights, left press toggles |
| `CabinFlood1LightSwitch` | Cabin flood light, 0 / 1 | Lights, right press toggles |
| `PortableLamp_Dimmer` | Portable spotlight brightness, 0..100 | Spotlight, either encoder, 5 a click |
| `PortableLamp_ColourSwitch` | Spotlight red / white (seen at 0) | Spotlight, left press toggles |
| `PortableLamp_Mode` | Spotlight narrow / wide (seen at 1) | Spotlight, right press toggles |

The toggles are `calc:(L:X) ! (>L:X)`, which flips 0 and 1 in one step inside the sim. That assumes each switch is
only ever 0 or 1. If one turns out to use other values (1 and 2, say), the Explorer will show it, and its press
becomes two explicit values instead.

## G1000 knobs (Pilatus PC-6 G950 2026-10-29)

The G1000 family had keys but no tool, so the encoders did nothing on a G1000 in any aircraft. Tool `g1000` now
gives them to the MFD's FMS knob: left = outer, right = inner, right press = the knob's push. The catalog's G1000
spellings carry the knob names as `{outer}`, `{inner}`, `{push}`:

| Spelling | Outer | Inner | Push | Seen in |
|---|---|---|---|---|
| `wt-indexed` | `AS1000_MFD_1_FMS_OUTER` | `AS1000_MFD_1_FMS_INNER` | `AS1000_MFD_1_FMS_INNER_BUTTON` | PC-6 G950, COWS DA40 |
| `asobo` | `AS1000_FMS_LOWER_MFD` | `AS1000_FMS_UPPER_MFD` | `AS1000_FMS_UPPER_PUSH_MFD` | Asobo DA40 |

**Settled (2026-11-17, G1000 172):** not `=1` / `=-1` as on the GNS knobs. The FMS knobs' input events are a running
count of clicks, and the sim acts when the count changes. Writing `=1` twice is no change, so the knob moved once and
then only on a reversal. Learn mode, turning the 172's outer knob: `step:AS1000_FMS_LOWER_MFD=1`. The tool now steps
the count, `step:{outer}=1:-1000000:1000000`, with a range so wide no spin reaches it. Learn mode's own guess was
0–100, which would have stopped left turns at 0. Checked in the 172's `asobo` spelling; the `wt-indexed` one (PC-6,
COWS DA40) got the same change, still to check there. Still to check: the knob **push** (`input:{push}=1`), which
may have the same once-only behaviour.
