# Avionics key coverage

17 aircraft from the recon collection. Checked against `keypad_layout_recon.csv`.

Status: **verified** tested and matches · **match** matches, not marked verified · **differs** the CSV uses another action · **csv-only** only the CSV has one · **predicted** untested, from the naming scheme · **missing** nothing found.


**Totals:** differs 2, match 27, predicted 228, verified 48


## at802_agricultural_sprayer


**GNS 430**, scheme `uid-as430`, active

| Key | Legend | Action | Status | Note |
|---|---|---|---|---|
| 3 | + | `input:INSTRUMENT_RANGE_ZOOM_OUT_[UID]=1` | predicted |  |
| 4 | - | `input:INSTRUMENT_RANGE_ZOOM_IN_[UID]=1` | predicted |  |
| 7 | D-> | `input:AS430_[UID]_DIRECTTO=1` | predicted |  |
| 8 | MENU | `input:AS430_[UID]_MENU=1` | predicted |  |
| 9 | MSG | `input:AS430_[UID]_MSG=1` | predicted |  |
| 11 | CLR | `bvar:AS430_[UID]_CLR_Push / bvar:AS430_[UID]_CLR_Release` | predicted |  |
| 12 | ENT | `input:AS430_[UID]_ENT=1` | predicted |  |
| 13 | CDI | `input:AS430_[UID]_CDI=1` | predicted |  |
| 14 | OBS | `input:AS430_[UID]_OBS=1` | predicted |  |
| 15 | FPL | `input:AS430_[UID]_FPL=1` | predicted |  |
| 16 | PROC | `input:AS430_[UID]_PROC=1` | predicted |  |

**GTN 750**, scheme `pms50-gtn750`, **switched off at capture** (`PMS50_GTN750_RUNNING & 1` not met)

| Key | Legend | Action | Status | Note |
|---|---|---|---|---|
| 7 | D-> | `hvar:GTN750_DirectToPush` | predicted |  |
| 8 | MENU | `hvar:GTN750_HomePush` | predicted |  |

**GTN 650**, scheme `pms50-gtn650`, **switched off at capture** (`PMS50_GTN650_RUNNING & 1` not met)

| Key | Legend | Action | Status | Note |
|---|---|---|---|---|
| 7 | D-> | `hvar:GTN650_2_DirectToPush` | predicted |  |
| 8 | MENU | `hvar:GTN650_2_HomePush` | predicted |  |

## bksq-aircraft-baronproturbo


**GNS 530**, scheme `wt-as530`, **switched off at capture** (`XMLVAR_GPS_DISABLED_AS530_1` = 1)

| Key | Legend | Action | Status | Note |
|---|---|---|---|---|
| 3 | + | `input:AS530_RANGE_ZOOM=0` | predicted |  |
| 4 | - | `input:AS530_RANGE_ZOOM=1` | predicted |  |
| 7 | D-> | `input:AS530_DIRECTTO=1` | predicted |  |
| 8 | MENU | `input:AS530_MENU=1` | predicted |  |
| 9 | MSG | `input:AS530_MSG=1` | predicted |  |
| 11 | CLR | `bvar:AS530_CLR_Push / bvar:AS530_CLR_Release` | predicted |  |
| 12 | ENT | `input:AS530_ENT=1` | predicted |  |
| 13 | CDI | `input:AS530_CDI=1` | predicted |  |
| 14 | OBS | `input:AS530_OBS=1` | predicted |  |
| 15 | FPL | `input:AS530_FPL=1` | predicted |  |
| 16 | PROC | `input:AS530_PROC=1` | predicted |  |

**GNS 430**, scheme `wt-as430`, **switched off at capture** (`XMLVAR_GPS_DISABLED_AS430_1` = 1)

| Key | Legend | Action | Status | Note |
|---|---|---|---|---|
| 3 | + | `input:AS430_RANGE_ZOOM=0` | predicted |  |
| 4 | - | `input:AS430_RANGE_ZOOM=1` | predicted |  |
| 7 | D-> | `input:AS430_DIRECTTO=1` | predicted |  |
| 8 | MENU | `input:AS430_MENU=1` | predicted |  |
| 9 | MSG | `input:AS430_MSG=1` | predicted |  |
| 11 | CLR | `bvar:AS430_CLR_Push / bvar:AS430_CLR_Release` | predicted |  |
| 12 | ENT | `input:AS430_ENT=1` | predicted |  |
| 13 | CDI | `input:AS430_CDI=1` | predicted |  |
| 14 | OBS | `input:AS430_OBS=1` | predicted |  |
| 15 | FPL | `input:AS430_FPL=1` | predicted |  |
| 16 | PROC | `input:AS430_PROC=1` | predicted |  |

**GTN 750**, scheme `pms50-gtn750`, **switched off at capture** (`PMS50_GTN750_RUNNING & 1` not met)

| Key | Legend | Action | Status | Note |
|---|---|---|---|---|
| 7 | D-> | `hvar:GTN750_DirectToPush` | predicted |  |
| 8 | MENU | `hvar:GTN750_HomePush` | predicted |  |

**GTN 650**, scheme `pms50-gtn650`, **switched off at capture** (`PMS50_GTN650_RUNNING & 1` not met)

| Key | Legend | Action | Status | Note |
|---|---|---|---|---|
| 7 | D-> | `hvar:GTN650_2_DirectToPush` | predicted |  |
| 8 | MENU | `hvar:GTN650_2_HomePush` | predicted |  |

## bksq-aircraft-bonanzapro


**GNS 530**, scheme `wt-as530`, **switched off at capture** (`XMLVAR_GPS_DISABLED_AS530_1` = 1)

| Key | Legend | Action | Status | Note |
|---|---|---|---|---|
| 3 | + | `input:AS530_RANGE_ZOOM=0` | predicted |  |
| 4 | - | `input:AS530_RANGE_ZOOM=1` | predicted |  |
| 7 | D-> | `input:AS530_DIRECTTO=1` | predicted |  |
| 8 | MENU | `input:AS530_MENU=1` | predicted |  |
| 9 | MSG | `input:AS530_MSG=1` | predicted |  |
| 11 | CLR | `bvar:AS530_CLR_Push / bvar:AS530_CLR_Release` | predicted |  |
| 12 | ENT | `input:AS530_ENT=1` | predicted |  |
| 13 | CDI | `input:AS530_CDI=1` | predicted |  |
| 14 | OBS | `input:AS530_OBS=1` | predicted |  |
| 15 | FPL | `input:AS530_FPL=1` | predicted |  |
| 16 | PROC | `input:AS530_PROC=1` | predicted |  |

**GNS 430**, scheme `wt-as430`, **switched off at capture** (`XMLVAR_GPS_DISABLED_AS430_1` = 1)

| Key | Legend | Action | Status | Note |
|---|---|---|---|---|
| 3 | + | `input:AS430_RANGE_ZOOM=0` | predicted |  |
| 4 | - | `input:AS430_RANGE_ZOOM=1` | predicted |  |
| 7 | D-> | `input:AS430_DIRECTTO=1` | predicted |  |
| 8 | MENU | `input:AS430_MENU=1` | predicted |  |
| 9 | MSG | `input:AS430_MSG=1` | predicted |  |
| 11 | CLR | `bvar:AS430_CLR_Push / bvar:AS430_CLR_Release` | predicted |  |
| 12 | ENT | `input:AS430_ENT=1` | predicted |  |
| 13 | CDI | `input:AS430_CDI=1` | predicted |  |
| 14 | OBS | `input:AS430_OBS=1` | predicted |  |
| 15 | FPL | `input:AS430_FPL=1` | predicted |  |
| 16 | PROC | `input:AS430_PROC=1` | predicted |  |

**GTN 750**, scheme `pms50-gtn750`, **switched off at capture** (`PMS50_GTN750_RUNNING & 1` not met)

| Key | Legend | Action | Status | Note |
|---|---|---|---|---|
| 7 | D-> | `hvar:GTN750_DirectToPush` | predicted |  |
| 8 | MENU | `hvar:GTN750_HomePush` | predicted |  |

**GTN 650**, scheme `pms50-gtn650`, **switched off at capture** (`PMS50_GTN650_RUNNING & 1` not met)

| Key | Legend | Action | Status | Note |
|---|---|---|---|---|
| 7 | D-> | `hvar:GTN650_2_DirectToPush` | predicted |  |
| 8 | MENU | `hvar:GTN650_2_HomePush` | predicted |  |

## bksq-aircraft-tbm850


**GNS 530**, scheme `wt-as530-2`, active

| Key | Legend | Action | Status | Note |
|---|---|---|---|---|
| 3 | + | `input:AS530_2_RANGE_ZOOM=0` | predicted |  |
| 4 | - | `input:AS530_2_RANGE_ZOOM=1` | predicted |  |
| 7 | D-> | `input:AS530_2_DIRECTTO=1` | predicted |  |
| 8 | MENU | `input:AS530_2_MENU=1` | predicted |  |
| 9 | MSG | `input:AS530_2_MSG=1` | predicted |  |
| 11 | CLR | `bvar:AS530_2_CLR_Push / bvar:AS530_2_CLR_Release` | predicted |  |
| 12 | ENT | `input:AS530_2_ENT=1` | predicted |  |
| 13 | CDI | `input:AS530_2_CDI=1` | predicted |  |
| 14 | OBS | `input:AS530_2_OBS=1` | predicted |  |
| 15 | FPL | `input:AS530_2_FPL=1` | predicted |  |
| 16 | PROC | `input:AS530_2_PROC=1` | predicted |  |

**GTN 750**, scheme `pms50-gtn750`, active

| Key | Legend | Action | Status | Note |
|---|---|---|---|---|
| 7 | D-> | `hvar:GTN750_DirectToPush` | predicted |  |
| 8 | MENU | `hvar:GTN750_HomePush` | predicted |  |

**GTN 650**, scheme `pms50-gtn650`, **switched off at capture** (`PMS50_GTN650_RUNNING & 1` not met)

| Key | Legend | Action | Status | Note |
|---|---|---|---|---|
| 7 | D-> | `hvar:GTN650_2_DirectToPush` | predicted |  |
| 8 | MENU | `hvar:GTN650_2_HomePush` | predicted |  |

## c172sp_classic_passengers (Asobo 172)


**GNS 530**, scheme `wt-as530`, active

| Key | Legend | Action | Status | Note |
|---|---|---|---|---|
| 3 | + | `input:INSTRUMENT_RANGE_ZOOM_OUT_GNS530=1` | verified |  |
| 4 | - | `input:INSTRUMENT_RANGE_ZOOM_IN_GNS530=1` | verified |  |
| 7 | D-> | `input:AS530_DIRECTTO=1` | verified |  |
| 8 | MENU | `input:AS530_MENU=1` | verified |  |
| 9 | MSG | `input:AS530_MSG=1` | verified |  |
| 11 | CLR | `bvar:AS530_CLR_Push / bvar:AS530_CLR_Release` | predicted |  |
| 12 | ENT | `input:AS530_ENT=1` | verified |  |
| 13 | CDI | `input:AS530_CDI=1` | verified |  |
| 14 | OBS | `input:AS530_OBS=1` | verified |  |
| 15 | FPL | `input:AS530_FPL=1` | verified |  |
| 16 | PROC | `input:AS530_PROC=1` | verified |  |

**GNS 430**, scheme `asobo-gns430`, active

| Key | Legend | Action | Status | Note |
|---|---|---|---|---|
| 3 | + | `input:INSTRUMENT_RANGE_ZOOM_OUT_GNS430=1` | verified |  |
| 4 | - | `input:INSTRUMENT_RANGE_ZOOM_IN_GNS430=1` | verified |  |
| 7 | D-> | `input:AS430_GNS430_DIRECTTO=1` | verified |  |
| 8 | MENU | `input:AS430_GNS430_MENU=1` | match |  |
| 9 | MSG | `input:AS430_GNS430_MSG=1` | differs | CSV: `input:AS430_GNS_430_MSG=1`; CSV event `AS430_GNS_430_MSG` isn't on this aircraft |
| 11 | CLR | `bvar:AS430_GNS430_CLR_Push / bvar:AS430_GNS430_CLR_Release` | verified |  |
| 12 | ENT | `input:AS430_GNS430_ENT=1` | verified |  |
| 13 | CDI | `input:AS430_GNS430_CDI=1` | verified |  |
| 14 | OBS | `input:AS430_GNS430_OBS=1` | verified |  |
| 15 | FPL | `input:AS430_GNS430_FPL=1` | verified |  |
| 16 | PROC | `input:AS430_GNS430_PROC=1` | verified |  |

**GTN 750**, scheme `pms50-gtn750`, **switched off at capture** (`PMS50_GTN750_RUNNING & 1` not met)

| Key | Legend | Action | Status | Note |
|---|---|---|---|---|
| 7 | D-> | `hvar:GTN750_DirectToPush` | predicted |  |
| 8 | MENU | `hvar:GTN750_HomePush` | predicted |  |

**GTN 650**, scheme `pms50-gtn650`, **switched off at capture** (`PMS50_GTN650_RUNNING & 1` not met)

| Key | Legend | Action | Status | Note |
|---|---|---|---|---|
| 7 | D-> | `hvar:GTN650_2_DirectToPush` | predicted |  |
| 8 | MENU | `hvar:GTN650_2_HomePush` | predicted |  |

## carenado_c182rg


**GNS 530**, scheme `wt-as530`, active

| Key | Legend | Action | Status | Note |
|---|---|---|---|---|
| 3 | + | `input:AS530_RANGE_ZOOM=0` | predicted |  |
| 4 | - | `input:AS530_RANGE_ZOOM=1` | predicted |  |
| 7 | D-> | `input:AS530_DIRECTTO=1` | predicted |  |
| 8 | MENU | `input:AS530_MENU=1` | predicted |  |
| 9 | MSG | `input:AS530_MSG=1` | predicted |  |
| 11 | CLR | `bvar:AS530_CLR_Push / bvar:AS530_CLR_Release` | predicted |  |
| 12 | ENT | `input:AS530_ENT=1` | predicted |  |
| 13 | CDI | `input:AS530_CDI=1` | predicted |  |
| 14 | OBS | `input:AS530_OBS=1` | predicted |  |
| 15 | FPL | `input:AS530_FPL=1` | predicted |  |
| 16 | PROC | `input:AS530_PROC=1` | predicted |  |

**GTN 750**, scheme `pms50-gtn750`, **switched off at capture** (`PMS50_GTN750_RUNNING & 1` not met)

| Key | Legend | Action | Status | Note |
|---|---|---|---|---|
| 7 | D-> | `hvar:GTN750_DirectToPush` | predicted |  |
| 8 | MENU | `hvar:GTN750_HomePush` | predicted |  |

**GTN 650**, scheme `pms50-gtn650`, **switched off at capture** (`PMS50_GTN650_RUNNING & 1` not met)

| Key | Legend | Action | Status | Note |
|---|---|---|---|---|
| 7 | D-> | `hvar:GTN650_2_DirectToPush` | predicted |  |
| 8 | MENU | `hvar:GTN650_2_HomePush` | predicted |  |

## carenado_pa28_archer_ii (Carenado PA28)


**GNS 430**, scheme `wt-as430`, active

| Key | Legend | Action | Status | Note |
|---|---|---|---|---|
| 3 | + | `input:AS430_RANGE_ZOOM=0` | match |  |
| 4 | - | `input:AS430_RANGE_ZOOM=1` | match |  |
| 7 | D-> | `input:AS430_DIRECTTO=1` | match |  |
| 8 | MENU | `input:AS430_MENU=1` | match |  |
| 9 | MSG | `input:AS430_MSG=1` | match |  |
| 11 | CLR | `bvar:AS430_CLR_Push / bvar:AS430_CLR_Release` | match |  |
| 12 | ENT | `input:AS430_ENT=1` | match |  |
| 13 | CDI | `input:AS430_CDI=1` | match |  |
| 14 | OBS | `input:AS430_OBS=1` | match |  |
| 15 | FPL | `input:AS430_FPL=1` | match |  |
| 16 | PROC | `input:AS430_PROC=1` | match |  |

## carenado_skylane_182q


**GNS 530**, scheme `wt-as530`, active

| Key | Legend | Action | Status | Note |
|---|---|---|---|---|
| 3 | + | `input:INSTRUMENT_RANGE_ZOOM_OUT_AS530=1` | predicted |  |
| 4 | - | `input:INSTRUMENT_RANGE_ZOOM_IN_AS530=1` | predicted |  |
| 7 | D-> | `input:AS530_DIRECTTO=1` | predicted |  |
| 8 | MENU | `input:AS530_MENU=1` | predicted |  |
| 9 | MSG | `input:AS530_MSG=1` | predicted |  |
| 11 | CLR | `bvar:AS530_CLR_Push / bvar:AS530_CLR_Release` | predicted |  |
| 12 | ENT | `input:AS530_ENT=1` | predicted |  |
| 13 | CDI | `input:AS530_CDI=1` | predicted |  |
| 14 | OBS | `input:AS530_OBS=1` | predicted |  |
| 15 | FPL | `input:AS530_FPL=1` | predicted |  |
| 16 | PROC | `input:AS530_PROC=1` | predicted |  |

**GNS 430**, scheme `carenado-as430`, active

| Key | Legend | Action | Status | Note |
|---|---|---|---|---|
| 3 | + | `input:INSTRUMENT_RANGE_ZOOM_OUT_AS430=1` | predicted |  |
| 4 | - | `input:INSTRUMENT_RANGE_ZOOM_IN_AS430=1` | predicted |  |
| 7 | D-> | `input:AS430_AS430_DIRECTTO=1` | predicted |  |
| 8 | MENU | `input:AS430_AS430_MENU=1` | predicted |  |
| 9 | MSG | `input:AS430_AS430_MSG=1` | predicted |  |
| 11 | CLR | `bvar:AS430_AS430_CLR_Push / bvar:AS430_AS430_CLR_Release` | predicted |  |
| 12 | ENT | `input:AS430_AS430_ENT=1` | predicted |  |
| 13 | CDI | `input:AS430_AS430_CDI=1` | predicted |  |
| 14 | OBS | `input:AS430_AS430_OBS=1` | predicted |  |
| 15 | FPL | `input:AS430_AS430_FPL=1` | predicted |  |
| 16 | PROC | `input:AS430_AS430_PROC=1` | predicted |  |

**GTN 750**, scheme `pms50-gtn750`, **switched off at capture** (`PMS50_GTN750_RUNNING & 1` not met)

| Key | Legend | Action | Status | Note |
|---|---|---|---|---|
| 7 | D-> | `hvar:GTN750_DirectToPush` | predicted |  |
| 8 | MENU | `hvar:GTN750_HomePush` | predicted |  |

**GTN 650**, scheme `pms50-gtn650`, **switched off at capture** (`PMS50_GTN650_RUNNING & 1` not met)

| Key | Legend | Action | Status | Note |
|---|---|---|---|---|
| 7 | D-> | `hvar:GTN650_2_DirectToPush` | predicted |  |
| 8 | MENU | `hvar:GTN650_2_HomePush` | predicted |  |

## cows_da40ng (COWS DA40)


**G1000**, scheme `wt-indexed`, active

| Key | Legend | Action | Status | Note |
|---|---|---|---|---|
| 3 | + | `input:AS1000_MFD_1_RANGE_ZOOM=0` | verified |  |
| 4 | - | `input:AS1000_MFD_1_RANGE_ZOOM=1` | verified |  |
| 7 | D-> | `input:AS1000_MFD_1_DIRECTTO=1` | verified |  |
| 8 | MENU | `input:AS1000_MFD_1_MENU=1` | verified |  |
| 9 | MSG | `input:AS1000_PFD_1_SOFTKEY_12=1` | verified |  |
| 11 | CLR | `bvar:AS1000_MFD_1_CLEAR_PUSH / bvar:AS1000_MFD_1_CLEAR_RELEASE` | verified |  |
| 12 | ENT | `input:AS1000_MFD_1_ENTER=1` | verified |  |
| 13 | CDI | `input:AS1000_PFD_1_SOFTKEY_6=1` | verified |  |
| 14 | OBS | `input:AS1000_PFD_1_SOFTKEY_5=1` | match |  |
| 15 | FPL | `input:AS1000_MFD_1_FLIGHTPLAN=1` | match |  |
| 16 | PROC | `input:AS1000_MFD_1_PROCEDURE=1` | match |  |

**GTN 750**, scheme `pms50-gtn750`, **switched off at capture** (`PMS50_GTN750_RUNNING & 1` not met)

| Key | Legend | Action | Status | Note |
|---|---|---|---|---|
| 7 | D-> | `hvar:GTN750_DirectToPush` | predicted |  |
| 8 | MENU | `hvar:GTN750_HomePush` | predicted |  |

## da40ng_private_charter (Asobo DA40)


**G1000**, scheme `asobo`, active

| Key | Legend | Action | Status | Note |
|---|---|---|---|---|
| 3 | + | `input:AS1000_RANGE_ZOOM_MFD=0` | verified |  |
| 4 | - | `input:AS1000_RANGE_ZOOM_MFD=1` | verified |  |
| 7 | D-> | `input:AS1000_DIRECTTO_MFD=1` | verified |  |
| 8 | MENU | `input:AS1000_MENU_PUSH_MFD=1` | verified |  |
| 9 | MSG | `input:AS1000_SOFTKEY_12_PFD=1` | verified |  |
| 11 | CLR | `input:AS1000_CLR_MFD=1` | differs | CSV: `input:AS1000_CLR_MFD`; CSV action has no `=value` |
| 12 | ENT | `input:AS1000_ENT_PUSH_MFD=1` | verified |  |
| 13 | CDI | `input:AS1000_SOFTKEY_6_PFD=1` | verified |  |
| 14 | OBS | `input:AS1000_SOFTKEY_5_PFD=1` | verified |  |
| 15 | FPL | `input:AS1000_FPL_PUSH_MFD=1` | verified |  |
| 16 | PROC | `input:AS1000_PROC_PUSH_MFD=1` | match |  |

## dhc-6-300_floats (DHC 6)


**GNS 530**, scheme `wt-as530`, active

| Key | Legend | Action | Status | Note |
|---|---|---|---|---|
| 3 | + | `input:AS530_RANGE_ZOOM=0` | match |  |
| 4 | - | `input:AS530_RANGE_ZOOM=1` | match |  |
| 7 | D-> | `input:AS530_DIRECTTO=1` | match |  |
| 8 | MENU | `input:AS530_MENU=1` | match |  |
| 9 | MSG | `input:AS530_MSG=1` | match |  |
| 11 | CLR | `bvar:AS530_CLR_Push / bvar:AS530_CLR_Release` | verified |  |
| 12 | ENT | `input:AS530_ENT=1` | match |  |
| 13 | CDI | `input:AS530_CDI=1` | match |  |
| 14 | OBS | `input:AS530_OBS=1` | match |  |
| 15 | FPL | `input:AS530_FPL=1` | match |  |
| 16 | PROC | `input:AS530_PROC=1` | match |  |

**GNS 430**, scheme `wt-as430`, active

| Key | Legend | Action | Status | Note |
|---|---|---|---|---|
| 3 | + | `input:AS430_RANGE_ZOOM=0` | verified |  |
| 4 | - | `input:AS430_RANGE_ZOOM=1` | verified |  |
| 7 | D-> | `input:AS430_DIRECTTO=1` | verified |  |
| 8 | MENU | `input:AS430_MENU=1` | verified |  |
| 9 | MSG | `input:AS430_MSG=1` | verified |  |
| 11 | CLR | `bvar:AS430_CLR_Push / bvar:AS430_CLR_Release` | verified |  |
| 12 | ENT | `input:AS430_ENT=1` | verified |  |
| 13 | CDI | `input:AS430_CDI=1` | verified | issue with the aircraft where it changes the CDI of the 530 only. |
| 14 | OBS | `input:AS430_OBS=1` | verified |  |
| 15 | FPL | `input:AS430_FPL=1` | verified |  |
| 16 | PROC | `input:AS430_PROC=1` | match |  |

## diamond_dv20 (Diamond DV20)


**GNS 430**, scheme `uid-as430`, active

| Key | Legend | Action | Status | Note |
|---|---|---|---|---|
| 3 | + | `input:INSTRUMENT_RANGE_ZOOM_OUT_[UID]=1` | predicted |  |
| 4 | - | `input:INSTRUMENT_RANGE_ZOOM_IN_[UID]=1` | predicted |  |
| 7 | D-> | `input:AS430_[UID]_DIRECTTO=1` | predicted |  |
| 8 | MENU | `input:AS430_[UID]_MENU=1` | predicted |  |
| 9 | MSG | `input:AS430_[UID]_MSG=1` | verified |  |
| 11 | CLR | `bvar:AS430_[UID]_CLR_Push / bvar:AS430_[UID]_CLR_Release` | predicted |  |
| 12 | ENT | `input:AS430_[UID]_ENT=1` | predicted |  |
| 13 | CDI | `input:AS430_[UID]_CDI=1` | predicted |  |
| 14 | OBS | `input:AS430_[UID]_OBS=1` | predicted |  |
| 15 | FPL | `input:AS430_[UID]_FPL=1` | predicted |  |
| 16 | PROC | `input:AS430_[UID]_PROC=1` | predicted |  |

## l39_reno


**GNS 530**, scheme `wt-as530`, active

| Key | Legend | Action | Status | Note |
|---|---|---|---|---|
| 3 | + | `input:INSTRUMENT_RANGE_ZOOM_OUT_[UID]=1` | predicted |  |
| 4 | - | `input:INSTRUMENT_RANGE_ZOOM_IN_[UID]=1` | predicted |  |
| 7 | D-> | `input:AS530_DIRECTTO=1` | predicted |  |
| 8 | MENU | `input:AS530_MENU=1` | predicted |  |
| 9 | MSG | `input:AS530_MSG=1` | predicted |  |
| 11 | CLR | `bvar:AS530_CLR_Push / bvar:AS530_CLR_Release` | predicted |  |
| 12 | ENT | `input:AS530_ENT=1` | predicted |  |
| 13 | CDI | `input:AS530_CDI=1` | predicted |  |
| 14 | OBS | `input:AS530_OBS=1` | predicted |  |
| 15 | FPL | `input:AS530_FPL=1` | predicted |  |
| 16 | PROC | `input:AS530_PROC=1` | predicted |  |

**GTN 750**, scheme `pms50-gtn750`, **switched off at capture** (`PMS50_GTN750_RUNNING & 1` not met)

| Key | Legend | Action | Status | Note |
|---|---|---|---|---|
| 7 | D-> | `hvar:GTN750_DirectToPush` | predicted |  |
| 8 | MENU | `hvar:GTN750_HomePush` | predicted |  |

**GTN 650**, scheme `pms50-gtn650`, **switched off at capture** (`PMS50_GTN650_RUNNING & 1` not met)

| Key | Legend | Action | Status | Note |
|---|---|---|---|---|
| 7 | D-> | `hvar:GTN650_2_DirectToPush` | predicted |  |
| 8 | MENU | `hvar:GTN650_2_HomePush` | predicted |  |

## milviz_310r


**GNS 530**, scheme `wt-as530`, **switched off at capture** (`XMLVAR_GPS_DISABLED_AS530_1` = 1)

| Key | Legend | Action | Status | Note |
|---|---|---|---|---|
| 3 | + | `input:AS530_RANGE_ZOOM=0` | predicted |  |
| 4 | - | `input:AS530_RANGE_ZOOM=1` | predicted |  |
| 7 | D-> | `input:AS530_DIRECTTO=1` | predicted |  |
| 8 | MENU | `input:AS530_MENU=1` | predicted |  |
| 9 | MSG | `input:AS530_MSG=1` | predicted |  |
| 11 | CLR | `bvar:AS530_CLR_Push / bvar:AS530_CLR_Release` | predicted |  |
| 12 | ENT | `input:AS530_ENT=1` | predicted |  |
| 13 | CDI | `input:AS530_CDI=1` | predicted |  |
| 14 | OBS | `input:AS530_OBS=1` | predicted |  |
| 15 | FPL | `input:AS530_FPL=1` | predicted |  |
| 16 | PROC | `input:AS530_PROC=1` | predicted |  |

**GNS 430**, scheme `wt-as430`, **switched off at capture** (`XMLVAR_GPS_DISABLED_AS430_1` = 1)

| Key | Legend | Action | Status | Note |
|---|---|---|---|---|
| 3 | + | `input:AS430_RANGE_ZOOM=0` | predicted |  |
| 4 | - | `input:AS430_RANGE_ZOOM=1` | predicted |  |
| 7 | D-> | `input:AS430_DIRECTTO=1` | predicted |  |
| 8 | MENU | `input:AS430_MENU=1` | predicted |  |
| 9 | MSG | `input:AS430_MSG=1` | predicted |  |
| 11 | CLR | `bvar:AS430_CLR_Push / bvar:AS430_CLR_Release` | predicted |  |
| 12 | ENT | `input:AS430_ENT=1` | predicted |  |
| 13 | CDI | `input:AS430_CDI=1` | predicted |  |
| 14 | OBS | `input:AS430_OBS=1` | predicted |  |
| 15 | FPL | `input:AS430_FPL=1` | predicted |  |
| 16 | PROC | `input:AS430_PROC=1` | predicted |  |

**GTN 750**, scheme `pms50-gtn750`, active

| Key | Legend | Action | Status | Note |
|---|---|---|---|---|
| 7 | D-> | `hvar:GTN750_DirectToPush` | predicted |  |
| 8 | MENU | `hvar:GTN750_HomePush` | predicted |  |

**GTN 650**, scheme `pms50-gtn650`, active

| Key | Legend | Action | Status | Note |
|---|---|---|---|---|
| 7 | D-> | `hvar:GTN650_2_DirectToPush` | predicted |  |
| 8 | MENU | `hvar:GTN650_2_HomePush` | predicted |  |

**G5 #1**, scheme `milviz-g5-1`, active

| Key | Legend | Action | Status | Note |
|---|---|---|---|---|

**G5 #2**, scheme `milviz-g5-2`, active

| Key | Legend | Action | Status | Note |
|---|---|---|---|---|

## mscarenado_v35_bonanza


**GNS 530**, scheme `wt-as530`, active

| Key | Legend | Action | Status | Note |
|---|---|---|---|---|
| 3 | + | `input:AS530_RANGE_ZOOM=0` | predicted |  |
| 4 | - | `input:AS530_RANGE_ZOOM=1` | predicted |  |
| 7 | D-> | `input:AS530_DIRECTTO=1` | predicted |  |
| 8 | MENU | `input:AS530_MENU=1` | predicted |  |
| 9 | MSG | `input:AS530_MSG=1` | predicted |  |
| 11 | CLR | `bvar:AS530_CLR_Push / bvar:AS530_CLR_Release` | predicted |  |
| 12 | ENT | `input:AS530_ENT=1` | predicted |  |
| 13 | CDI | `input:AS530_CDI=1` | predicted |  |
| 14 | OBS | `input:AS530_OBS=1` | predicted |  |
| 15 | FPL | `input:AS530_FPL=1` | predicted |  |
| 16 | PROC | `input:AS530_PROC=1` | predicted |  |

**GTN 750**, scheme `pms50-gtn750`, **switched off at capture** (`PMS50_GTN750_RUNNING & 1` not met)

| Key | Legend | Action | Status | Note |
|---|---|---|---|---|
| 7 | D-> | `hvar:GTN750_DirectToPush` | predicted |  |
| 8 | MENU | `hvar:GTN750_HomePush` | predicted |  |

**GTN 650**, scheme `pms50-gtn650`, **switched off at capture** (`PMS50_GTN650_RUNNING & 1` not met)

| Key | Legend | Action | Status | Note |
|---|---|---|---|---|
| 7 | D-> | `hvar:GTN650_2_DirectToPush` | predicted |  |
| 8 | MENU | `hvar:GTN650_2_HomePush` | predicted |  |

## p42_fox2_stage1


**G3X**, scheme `wt-g3x-1`, active

| Key | Legend | Action | Status | Note |
|---|---|---|---|---|
| 7 | D-> | `input:AS3X_TOUCH_1_DIRECTTO=1` | predicted |  |
| 8 | MENU | `input:AS3X_TOUCH_1_MENU=1` | predicted |  |
| 11 | CLR | `input:AS3X_TOUCH_1_BACK=1` | predicted |  |

**G3X 2**, scheme `wt-g3x-2`, active

| Key | Legend | Action | Status | Note |
|---|---|---|---|---|
| 7 | D-> | `input:AS3X_TOUCH_2_DIRECTTO=1` | predicted |  |
| 8 | MENU | `input:AS3X_TOUCH_2_MENU=1` | predicted |  |
| 11 | CLR | `input:AS3X_TOUCH_2_BACK=1` | predicted |  |

## pa24-250


**GNS 530**, scheme `a2a-as530`, **switched off at capture** (`AvionicsConfiguration & 4` not met)

| Key | Legend | Action | Status | Note |
|---|---|---|---|---|
| 3 | + | `input:AS530_RANGE_ZOOM=0` | predicted |  |
| 4 | - | `input:AS530_RANGE_ZOOM=1` | predicted |  |
| 7 | D-> | `input:AS530_DIRECTTO=1` | predicted |  |
| 8 | MENU | `input:AS530_MENU=1` | predicted |  |
| 9 | MSG | `input:AS530_MSG=1` | predicted |  |
| 11 | CLR | `bvar:AS530_CLR_Push / bvar:AS530_CLR_Release` | predicted |  |
| 12 | ENT | `input:AS530_ENT=1` | predicted |  |
| 13 | CDI | `input:AS530_CDI=1` | predicted |  |
| 14 | OBS | `input:AS530_OBS=1` | predicted |  |
| 15 | FPL | `input:AS530_FPL=1` | predicted |  |
| 16 | PROC | `input:AS530_PROC=1` | predicted |  |

**GNS 430**, scheme `a2a-as430`, **switched off at capture** (`AvionicsConfiguration & 2` not met)

| Key | Legend | Action | Status | Note |
|---|---|---|---|---|
| 3 | + | `input:AS430_RANGE_ZOOM=0` | predicted |  |
| 4 | - | `input:AS430_RANGE_ZOOM=1` | predicted |  |
| 7 | D-> | `input:AS430_DIRECTTO=1` | predicted |  |
| 8 | MENU | `input:AS430_MENU=1` | predicted |  |
| 9 | MSG | `input:AS430_MSG=1` | predicted |  |
| 11 | CLR | `bvar:AS430_CLR_Push / bvar:AS430_CLR_Release` | predicted |  |
| 12 | ENT | `input:AS430_ENT=1` | predicted |  |
| 13 | CDI | `input:AS430_CDI=1` | predicted |  |
| 14 | OBS | `input:AS430_OBS=1` | predicted |  |
| 15 | FPL | `input:AS430_FPL=1` | predicted |  |
| 16 | PROC | `input:AS430_PROC=1` | predicted |  |

**GTN 750**, scheme `a2a-gtn750`, active

| Key | Legend | Action | Status | Note |
|---|---|---|---|---|
| 7 | D-> | `hvar:GTN750_DirectToPush` | predicted |  |
| 8 | MENU | `hvar:GTN750_HomePush` | predicted |  |

**GTN 650**, scheme `a2a-gtn650`, active

| Key | Legend | Action | Status | Note |
|---|---|---|---|---|
| 7 | D-> | `hvar:GTN650_2_DirectToPush` | predicted |  |
| 8 | MENU | `hvar:GTN650_2_HomePush` | predicted |  |

**G5 #1**, scheme `a2a-g5-1`, active

| Key | Legend | Action | Status | Note |
|---|---|---|---|---|

**G5 #2**, scheme `a2a-g5-2`, active

| Key | Legend | Action | Status | Note |
|---|---|---|---|---|

## Things to fix in the CSV

- c172sp_classic_passengers (Asobo 172), gns430 key 9: CSV event `AS430_GNS_430_MSG` isn't on this aircraft
- da40ng_private_charter (Asobo DA40), g1000 key 11: CSV action has no `=value`
