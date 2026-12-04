using Clikstp.Core.Bridge;
using Xunit;

namespace Clikstp.Core.Tests;

/// <summary>
/// The app's side of the bridge protocol: one-line commands tagged with an id, replies matched back to their request,
/// long answers in numbered parts. The "bridge" here is the test: it reads what was sent and calls OnMessage.
/// </summary>
public class BridgeClientTests
{
    private readonly List<string> _sent = new();
    private readonly BridgeClient _client;

    public BridgeClientTests()
    {
        _client = new BridgeClient(_sent.Add, "t");
    }

    private string LastId => _sent[^1].Split(' ')[0];

    [Fact]
    public void format_is_id_verb_args()
    {
        Assert.Equal("t1 set FOO 1", BridgeClient.Format("t1", "set", "FOO 1"));
    }

    [Fact]
    public void a_newline_or_an_over_long_command_is_refused()
    {
        Assert.ThrowsAny<ArgumentException>(() => BridgeClient.Format("t1", "calc", "1\n(>L:X)"));
        Assert.ThrowsAny<ArgumentException>(() => BridgeClient.Format("t1", "calc", new string('x', 1100)));
    }

    [Fact]
    public void fire_and_forget_uses_id_dash()
    {
        _client.Fire("set", "FOO 1");

        Assert.Equal("- set FOO 1", _sent[^1]);
    }

    [Fact]
    public async Task a_reply_completes_its_request_and_someone_elses_is_ignored()
    {
        var ping = _client.RequestAsync("ping");
        Assert.StartsWith("t", _sent[^1]);
        Assert.EndsWith(" ping", _sent[^1]);

        _client.OnMessage("zz9 ok other client");
        Assert.False(ping.IsCompleted);

        _client.OnMessage($"{LastId} ok clikstp-bridge 1");
        Assert.Equal("clikstp-bridge 1", (await ping).Payload);
    }

    [Fact]
    public async Task an_err_reply_throws_with_its_message()
    {
        var request = _client.RequestAsync("get", "NOPE");
        _client.OnMessage($"{LastId} err no L-var named NOPE");

        var ex = await Assert.ThrowsAnyAsync<BridgeException>(() => request);
        Assert.Equal("no L-var named NOPE", ex.Message);
    }

    [Fact]
    public async Task lvars_arrive_in_parts()
    {
        var list = _client.ListLVarsAsync();
        string id = LastId;
        _client.OnMessage($"{id} part 0\nA\t1\nB\t0.25\n");
        _client.OnMessage($"{id} part 1\nC\tnan\n");
        _client.OnMessage($"{id} ok 3");

        var lvars = await list;

        Assert.Equal(3, lvars.Count);
        Assert.Equal("A", lvars[0].Name);
        Assert.Equal(1, lvars[0].Value);
        Assert.Equal(0.25, lvars[1].Value);
        Assert.True(double.IsNaN(lvars[2].Value));
    }

    [Fact]
    public async Task a_lost_part_is_reported()
    {
        var list = _client.ListLVarsAsync();
        string id = LastId;
        _client.OnMessage($"{id} part 0\nA\t1\n");
        _client.OnMessage($"{id} part 2\nC\t3\n");   // part 1 never came
        _client.OnMessage($"{id} ok 2");

        await Assert.ThrowsAnyAsync<BridgeException>(() => list);
    }

    [Fact]
    public async Task diff_parses_was_and_now()
    {
        var diff = _client.DiffAsync();
        _client.OnMessage($"{LastId} part 0\nKNOB\t0\t1\n");
        _client.OnMessage($"{LastId} ok 1");

        var change = Assert.Single(await diff);
        Assert.Equal("KNOB", change.Name);
        Assert.Equal(0, change.Was);
        Assert.Equal(1, change.Now);
    }

    [Fact]
    public async Task no_answer_times_out()
    {
        await Assert.ThrowsAnyAsync<TimeoutException>(() => _client.RequestAsync("ping", "", TimeSpan.FromMilliseconds(50)));
    }

    [Fact]
    public async Task reset_fails_the_pending_requests()
    {
        var pending = _client.RequestAsync("ping");

        _client.Reset("Disconnected");

        await Assert.ThrowsAnyAsync<BridgeException>(() => pending);
    }

    [Fact]
    public async Task ping_without_a_bridge_returns_null()
    {
        var noBridge = new BridgeClient(_ => { }, "n");

        Assert.Null(await noBridge.PingAsync(TimeSpan.FromMilliseconds(50)));
    }
}
