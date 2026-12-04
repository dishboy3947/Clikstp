using System.Collections.Concurrent;
using System.Globalization;
using Clikstp.Core.Bridge;
using Clikstp.Msfs;
using Clikstp.Recon;

// ClikstpRecon: capture what the loaded aircraft exposes, then watch what changes as you click around.
//
//   ClikstpRecon [--out DIR] [--once] [--quiet-seconds N] [--simconnect DIR]
//
//   --out DIR          where the collection lives (default %APPDATA%\CLIKSTP\recon)
//   --once             capture the current aircraft and exit; no watching
//   --quiet-seconds N  length of the hands-off period that mutes self-moving values (default 6)
//   --simconnect DIR   an MSFS 2024 SDK whose SimConnect to use instead of the one next to the exe

string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CLIKSTP", "recon");
// Before the rename the collection lived in %APPDATA%\MegalodonSim\recon: keep using it until the app has copied it.
string oldRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MegalodonSim", "recon");
if (!Directory.Exists(root) && Directory.Exists(oldRoot)) root = oldRoot;
bool once = false;
int quietSeconds = 6;
string? simConnect = null;

for (int i = 0; i < args.Length; i++)
{
    switch (args[i].ToLowerInvariant())
    {
        case "--out" when i + 1 < args.Length: root = args[++i]; break;
        case "--once": once = true; break;
        case "--quiet-seconds" when i + 1 < args.Length && int.TryParse(args[i + 1], out var q) && q >= 0: quietSeconds = q; i++; break;
        case "--simconnect" when i + 1 < args.Length: simConnect = args[++i]; break;
        case "-h" or "--help" or "/?":
            Console.WriteLine("ClikstpRecon [--out DIR] [--once] [--quiet-seconds N] [--simconnect DIR]");
            return 0;
        default:
            Console.Error.WriteLine($"Unknown option {args[i]} (try --help)");
            return 2;
    }
}

// SimConnect (shipped next to the exe, or from an MSFS 2024 SDK) has to be loaded before anything uses it.
if (!SimConnectLibrary.TryLoad(simConnect))
{
    Console.Error.WriteLine(SimConnectLibrary.Problem ?? "MSFS needs SimConnect.dll and Microsoft.FlightSimulator.SimConnect.dll next to ClikstpRecon (they come with CLIKSTP), or an MSFS 2024 SDK: if it isn't in C:\\MSFS 2024 SDK, pass its folder with --simconnect.");
    Console.Error.WriteLine("Looked in: " + string.Join("; ", SimConnectLibrary.Searched));
    return 3;
}

var recon = new Recon(new Collection(root), once, TimeSpan.FromSeconds(quietSeconds));
return await recon.RunAsync();

namespace Clikstp.Recon
{
    internal sealed class Recon(Collection collection, bool once, TimeSpan quiet)
    {
        private readonly object _console = new();
        private readonly ConcurrentQueue<(string Name, double Value)> _inputChanges = new();
        private readonly ConcurrentQueue<string> _typed = new();
        private readonly Dictionary<string, double> _lastInput = new(StringComparer.OrdinalIgnoreCase);
        private readonly ChangeFilter _filter = new();

        private MsfsAdapter _sim = null!;
        private DateTime _inputsChangedAt = DateTime.MinValue;
        private DateTime _aircraftChangedAt = DateTime.MinValue;
        private DateTime? _connectedAt;
        private string? _captured;            // aircraft path of the last capture
        private bool _diffPending;

        public async Task<int> RunAsync()
        {
            Say($"Collection: {collection.Root}");
            Say("Waiting for MSFS... (start the sim and load an aircraft)");

            using var sim = new MsfsAdapter { DumpDirectory = collection.Root };
            _sim = sim;
            sim.LogMessage += m => Say($"[msfs] {m}");
            sim.InputEventsChanged += () => _inputsChangedAt = DateTime.UtcNow;
            sim.ConnectionChanged += () => _connectedAt = sim.IsConnected ? DateTime.UtcNow : null;
            sim.InputValueChanged += (n, v) => _inputChanges.Enqueue((n, v));
            sim.AircraftChanged += _ => _aircraftChangedAt = DateTime.UtcNow;
            sim.Start();

            if (!once) StartReader();

            while (true)
            {
                await Task.Delay(250);
                var now = DateTime.UtcNow;

                if (!HandleTyped(now)) return 0;
                if (!sim.IsConnected) continue;

                string? path = sim.AircraftPath;
                if (path is not null && path != _captured && ReadyToCapture(now))
                {
                    await CaptureAsync(path, now);
                    if (once) return 0;
                    BeginWatch(DateTime.UtcNow);
                }

                if (_captured is not null && !once)
                {
                    DrainInputChanges(now);
                    await PollLVarsAsync(now);
                }
            }
        }

        // Wait until input events have stopped arriving for a few seconds (avionics register late), and give the
        // bridge a moment to answer its ping so the L-vars make it into the same capture.
        private bool ReadyToCapture(DateTime now)
        {
            if (_sim.SnapshotInputEvents().Count == 0) return false;
            if (now - _inputsChangedAt < TimeSpan.FromSeconds(4)) return false;
            // The adapter re-lists input events about 4 s after a load; until then the list is the previous aircraft's.
            if (now - _aircraftChangedAt < TimeSpan.FromSeconds(10)) return false;
            bool bridgeDecided = _sim.BridgeVersion is not null || (_connectedAt is { } c && now - c > TimeSpan.FromSeconds(6));
            return bridgeDecided;
        }

        private async Task CaptureAsync(string path, DateTime now)
        {
            var inputs = _sim.SnapshotInputEvents();
            IReadOnlyList<LVarValue>? lvars = null;
            if (_sim.Bridge is { } bridge)
            {
                try { lvars = await bridge.ListLVarsAsync(); }
                catch (Exception ex) { Say($"Could not list L-vars: {ex.Message}"); }
            }

            string dir = collection.Save(path, inputs, lvars, now);
            _captured = path;
            _lastInput.Clear();
            foreach (var i in inputs) if (i.Value is { } v) _lastInput[i.Name] = v;

            Say("");
            Say($"Captured {Collection.Slug(path)}: {inputs.Count} input events, " +
                $"{(lvars is null ? "no L-vars (WASM bridge not installed)" : $"{lvars.Count} L-vars")}.");
            Say($"  -> {dir}");
        }

        private void BeginWatch(DateTime now)
        {
            _filter.StartCalibration(now, quiet);
            while (_inputChanges.TryDequeue(out _)) { }
            _diffPending = false;
            _ = TakeBaselineAsync();

            Say("");
            Say($"Hands off for {quiet.TotalSeconds:0} seconds: muting anything that moves on its own...");
            Say("Then click, turn and press things in the cockpit. Each change prints here and goes into watch.log.");
            Say("Type a note and press Enter to mark what you just did (\"turned G5 knob\").");
            Say("Commands: c = capture again, h = hands-off again, m = list muted, u NAME = unmute, q = quit.");
            Say("With the bridge: bvar NAME, hvar NAME, calc CODE, get NAME, set NAME VALUE (e.g. bvar AS5_a2amod_1_Knob_Button_Push),");
            Say("and selftest to check the bridge itself.");
            Say("Any tool action works too: input:AS430_GNS430_MENU=1, event:XPNDR_IDENT_ON, step:NAME=0.1, ...");
            collection.AppendWatch(_captured!, $"=== watch started {now:yyyy-MM-dd HH:mm:ss}Z ===");
        }

        private async Task TakeBaselineAsync()
        {
            if (_sim.Bridge is not { } bridge) return;
            try { await bridge.DiffAsync(); } catch { /* the next poll retries */ }
        }

        private void DrainInputChanges(DateTime now)
        {
            while (_inputChanges.TryDequeue(out var c))
            {
                bool had = _lastInput.TryGetValue(c.Name, out var was);
                _lastInput[c.Name] = c.Value;
                if (had && was.Equals(c.Value)) continue;
                Report("B:" + c.Name, had ? Collection.Num(was) : "?", Collection.Num(c.Value), now);
            }
        }

        private async Task PollLVarsAsync(DateTime now)
        {
            if (_diffPending || _sim.Bridge is not { } bridge) return;
            _diffPending = true;
            try
            {
                foreach (var ch in await bridge.DiffAsync())
                    Report("L:" + ch.Name, Collection.Num(ch.Was), Collection.Num(ch.Now), now);
            }
            catch (Exception ex) { Say($"(L-var poll failed: {ex.Message})"); }
            finally { _diffPending = false; }
        }

        private void Report(string name, string was, string now, DateTime at)
        {
            switch (_filter.Judge(name, at))
            {
                case ChangeFilter.Verdict.Show:
                    string line = $"{at.ToLocalTime():HH:mm:ss.f}  {name,-50} {was} -> {now}";
                    Say(line);
                    collection.AppendWatch(_captured!, line);
                    break;
                case ChangeFilter.Verdict.JustMuted:
                    Say($"(muted {name}: it keeps changing on its own)");
                    break;
            }
        }

        // --- Typed commands and notes ---------------------------------------------------------------

        private void StartReader()
        {
            var t = new Thread(() =>
            {
                while (Console.ReadLine() is { } line) _typed.Enqueue(line);
                _typed.Enqueue("q");   // input closed
            }) { IsBackground = true, Name = "ReconInput" };
            t.Start();
        }

        /// <returns>false to quit.</returns>
        private bool HandleTyped(DateTime now)
        {
            while (_typed.TryDequeue(out var raw))
            {
                var line = raw.Trim();
                if (line.Length == 0) continue;

                switch (line.ToLowerInvariant())
                {
                    case "q":
                        Say("Bye.");
                        return false;
                    case "c":
                        _captured = null;   // the loop captures again when ready
                        Say("Capturing again...");
                        continue;
                    case "h":
                        if (_captured is not null) BeginWatch(now);
                        continue;
                    case "m":
                        Say(_filter.Muted.Count == 0 ? "Nothing muted." : "Muted: " + string.Join(", ", _filter.Muted.Order()));
                        continue;
                }

                // A live check of the bridge: the protocol, then deliberately bad input (Clikstp.Core BridgeSelfTest).
                if (line.Equals("selftest", StringComparison.OrdinalIgnoreCase))
                {
                    if (_sim.Bridge is not { } b) Say("(the WASM bridge isn't available, so there's nothing to test)");
                    else _ = Task.Run(async () =>
                    {
                        int failed = await Clikstp.Core.Bridge.BridgeSelfTest.RunAsync(b, Say);
                        if (_captured is not null) collection.AppendWatch(_captured, $"{DateTime.Now:HH:mm:ss.f}  --- bridge selftest: {failed} failed");
                    });
                    continue;
                }

                // Try things out: "bvar AS5_a2amod_1_Knob_Button_Push", "hvar AS530_CLR_Push", "calc CODE", "get NAME", "set NAME 1".
                if (TryBridgeCommand(line)) continue;

                // Any action string the tools use, typed as-is: input:AS430_GNS430_MENU=1, event:XPNDR_IDENT_ON,
                // step:..., lvar:..., bvar:..., hvar:..., calc:... It goes through the same path as the pad.
                if (TryAction(line)) continue;

                if (line.StartsWith("u ", StringComparison.OrdinalIgnoreCase))
                {
                    var name = line[2..].Trim();
                    Say(_filter.Unmute(name) ? $"Unmuted {name}." : $"{name} wasn't muted (use the full name with B: or L:).");
                    continue;
                }

                if (_captured is null) { Say("(no aircraft captured yet; note not saved)"); continue; }
                var note = $"{now.ToLocalTime():HH:mm:ss.f}  --- {line}";
                Say(note);
                collection.AppendWatch(_captured, note);
            }
            return true;
        }

        private bool TryAction(string line)
        {
            int colon = line.IndexOf(':');
            if (colon <= 0 || line[..colon].Contains(' ')) return false;

            Clikstp.Core.ActionSpec action;
            try { action = Clikstp.Core.ActionSpec.Parse(line); }
            catch (FormatException) { return false; }   // not an action; treat the line as a note
            if (action.Kind == Clikstp.Core.ActionKind.PageNext) return false;

            _sim.Execute(action);
            Say($"  sent {action}");
            if (_captured is not null) collection.AppendWatch(_captured, $"{DateTime.Now:HH:mm:ss.f}  >>> {action}");
            return true;
        }

        private bool TryBridgeCommand(string line)
        {
            var parts = line.Split(' ', 2, StringSplitOptions.TrimEntries);
            string verb = parts[0].ToLowerInvariant();
            if (verb is not ("calc" or "hvar" or "bvar" or "get" or "set") || parts.Length < 2) return false;

            if (_sim.Bridge is not { } bridge)
            {
                Say("(the WASM bridge isn't available, so that can't run)");
                return true;
            }

            string args = parts[1];

            // Fire H-events as calculator code, the way the app does: the bridge's own hvar verb (fsEventsHEventCall)
            // did nothing on the bench, while "(>H:NAME)" works.
            if (verb == "hvar")
            {
                string name = args.StartsWith("H:", StringComparison.OrdinalIgnoreCase) ? args[2..] : args;
                verb = "calc";
                args = $"(>H:{name})";
            }

            if (_captured is not null) collection.AppendWatch(_captured, $"{DateTime.Now:HH:mm:ss.f}  >>> {verb} {args}");
            _ = RunBridgeCommandAsync(bridge, verb, args);
            return true;
        }

        private async Task RunBridgeCommandAsync(BridgeClient bridge, string verb, string args)
        {
            try
            {
                var reply = await bridge.RequestAsync(verb, args);
                Say($"  {verb} {args} -> ok {reply.Payload}");
            }
            catch (Exception ex) { Say($"  {verb} {args} -> failed: {ex.Message}"); }
        }

        private void Say(string text)
        {
            lock (_console) Console.WriteLine(text);
        }
    }
}
