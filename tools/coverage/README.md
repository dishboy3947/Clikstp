# Avionics key coverage

Predicts what every pad key does in every aircraft recon has captured, and checks it against the hand-tested
key-mapping CSV. Uses the naming schemes in `data/avionics/msfs.json`.

```
python tools\coverage\coverage.py "%APPDATA%\CLIKSTP\recon" --csv keypad_layout_recon.csv --out docs\coverage
```

- Writes `coverage.md` (readable, per aircraft) and `coverage.csv` (for Excel).
- Status per key: verified, match, differs, csv-only, predicted, missing. See the top of `coverage.md`.
- Lists CSV mistakes it can spot: an event that doesn't exist on that aircraft, an `input:` with no `=value`.
- New aircraft names in the CSV go in `data/avionics/aircraft-aliases.json` (CSV name -> recon folder name).

Python 3, standard library only.
