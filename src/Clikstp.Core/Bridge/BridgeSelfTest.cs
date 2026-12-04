namespace Clikstp.Core.Bridge;

/// <summary>
/// A live check of the WASM bridge in the running sim (ClikstpRecon: "selftest"). It works the protocol the way a
/// client would, then sends deliberately bad commands and checks each one gets a clean error and the bridge keeps
/// answering. It only touches L:CLIKSTP_BRIDGE_TEST, a scratch L-var the bridge registers (version 4 and later),
/// and resets it to 0 at the end. The desktop tests (wasm/ClikstpBridge/tests) cover the same ground against a fake
/// sim; this is the half that only the real sim can answer.
/// </summary>
public static class BridgeSelfTest
{
    public const string TestLVar = "CLIKSTP_BRIDGE_TEST";

    /// <summary>Runs every check, reporting each as it goes. Returns the number that failed.</summary>
    public static async Task<int> RunAsync(BridgeClient bridge, Action<string> report)
    {
        int failed = 0, passed = 0;

        void Result(bool ok, string what, string? detail = null)
        {
            if (ok) passed++; else failed++;
            report($"  {(ok ? "ok  " : "FAIL")}  {what}{(detail is null ? "" : $"  ({detail})")}");
        }

        async Task<string?> Ok(string what, string verb, string args, Func<string, bool>? check = null)
        {
            try
            {
                var reply = await bridge.RequestAsync(verb, args).ConfigureAwait(false);
                bool good = check?.Invoke(reply.Payload) ?? true;
                Result(good, what, good ? null : $"got \"{reply.Payload}\"");
                return reply.Payload;
            }
            catch (Exception ex) { Result(false, what, ex.Message); return null; }
        }

        async Task Err(string what, string verb, string args, string expect)
        {
            try
            {
                var reply = await bridge.RequestAsync(verb, args).ConfigureAwait(false);
                Result(false, what, $"expected an error, got ok \"{reply.Payload}\"");
            }
            catch (BridgeException ex) { Result(ex.Message.Contains(expect, StringComparison.Ordinal), what, ex.Message); }
            catch (Exception ex) { Result(false, what, ex.Message); }
        }

        static Func<string, bool> Is(double expected) => p => Math.Abs(BridgeClient.Num(p) - expected) < 1e-9;

        report("Bridge self-test");

        string? version = await Ok("ping answers", "ping", "", p => p.StartsWith("clikstp-bridge ", StringComparison.Ordinal));
        if (version is null) { report("  The bridge isn't answering; nothing else to test."); return failed; }
        if (!int.TryParse(version.Split(' ').Last(), out int v) || v < 4)
            report($"  {version} predates the self-test L-var; the set/get/step checks need version 4.");

        report(" L-vars");
        await Ok("set the test L-var", "set", $"{TestLVar} 0.25", Is(0.25));
        await Ok("get reads it back", "get", TestLVar, Is(0.25));
        await Ok("get accepts L: and a unit", "get", $"L:{TestLVar}, number", Is(0.25));
        await Ok("step adds", "step", $"{TestLVar} 0.5", Is(0.75));
        await Ok("step clamps at 1", "step", $"{TestLVar} 1", Is(1));
        await Ok("set a baro-like value", "set", $"{TestLVar} 29.92", Is(29.92));
        await Ok("step within a range, rounded", "step", $"{TestLVar} 0.01 28 31", Is(29.93));
        if (v >= 6)
        {
            try
            {
                var many = await bridge.GetManyAsync(new[] { TestLVar, "CLIKSTP_NO_SUCH_LVAR", "CLIKSTP_BRIDGE_VERSION" }).ConfigureAwait(false);
                static string Show(IReadOnlyDictionary<string, double?> d, string k) =>
                    !d.TryGetValue(k, out var x) ? "absent" : x is { } n ? BridgeClient.N(n) : "-";
                bool readsIt = many.TryGetValue(TestLVar, out var t) && t is { } tv && Math.Abs(tv - 29.93) < 1e-9;
                bool missingIsNull = many.TryGetValue("CLIKSTP_NO_SUCH_LVAR", out var missing) && missing is null;
                Result(readsIt && missingIsNull, "getmany reads several L-vars in one go, null for a missing one",
                    readsIt && missingIsNull ? null
                        : $"{TestLVar}={Show(many, TestLVar)} CLIKSTP_NO_SUCH_LVAR={Show(many, "CLIKSTP_NO_SUCH_LVAR")}");
                // Flight loads reset L-vars; bridge 0.6.1 and later set the marker again after each one.
                report($"  note  L:CLIKSTP_BRIDGE_VERSION reads {Show(many, "CLIKSTP_BRIDGE_VERSION")}" +
                       (many.TryGetValue("CLIKSTP_BRIDGE_VERSION", out var mv) && mv >= 1 ? "" :
                        " (reset by a flight load; package 0.6.1 sets it again)"));
            }
            catch (Exception ex) { Result(false, "getmany", ex.Message); }
        }
        try
        {
            var all = await bridge.ListLVarsAsync().ConfigureAwait(false);
            Result(all.Any(l => l.Name == TestLVar) && all.Any(l => l.Name == "CLIKSTP_BRIDGE_VERSION"),
                $"lvars lists the bridge's own L-vars ({all.Count} in all)");
        }
        catch (Exception ex) { Result(false, "lvars", ex.Message); }

        report(" Calculator code");
        await Ok("calc does arithmetic", "calc", "2 3 +", Is(5));
        await Ok("calc reads an L-var", "calc", $"(L:{TestLVar})", Is(29.93));
        await Ok("calc writes an L-var", "calc", $"7 (>L:{TestLVar}) (L:{TestLVar})", Is(7));

        report(" Bad input (each should be a clean error)");
        await Err("unknown verb", "fly", "", "unknown command");
        await Err("get an L-var that doesn't exist", "get", "CLIKSTP_NO_SUCH_LVAR", "no L-var named");
        await Err("set with a bad number", "set", $"{TestLVar} lots", "usage");
        await Err("step with min above max", "step", $"{TestLVar} 1 5 2", "usage");
        await Err("hvar smuggling calculator code", "hvar", "X) (>L:FOO", "bad H-event name");
        await Err("calc with nothing to run", "calc", "", "usage");
        try
        {
            // How the API answers an unknown B: name decides whether B: events could ever be listed by probing.
            await bridge.RequestAsync("bvar", "AS530_CLR_Bogus").ConfigureAwait(false);
            report("  note  bvar on a made-up name says ok: fsVarsGetBVarId doesn't reject unknown names");
        }
        catch (BridgeException ex) { report($"  note  bvar on a made-up name: {ex.Message}"); }
        catch (Exception ex) { report($"  note  bvar on a made-up name: {ex.Message}"); }
        // Just under the 1 KB command area: "0 1 + 1 + ... " adds up to 250.
        await Ok("a command near the 1 KB limit", "calc", "0 " + string.Join(' ', Enumerable.Repeat("1 +", 250)), Is(250));

        report(" Still standing");
        await Ok("ping after all that", "ping", "", p => p.StartsWith("clikstp-bridge ", StringComparison.Ordinal));
        await Ok("reset the test L-var", "set", $"{TestLVar} 0", Is(0));

        report($"{passed} passed, {failed} failed.");
        return failed;
    }
}
