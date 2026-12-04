using Clikstp.Core;
using Clikstp.Core.Bridge;
using Xunit;

namespace Clikstp.Core.Tests;

/// <summary>
/// Actions that land together (a fast knob spin) are packed into as few bridge commands as possible, without changing
/// what they do or their order.
/// </summary>
public class BridgeBatchingTests
{
    // The commands a list of actions becomes, as "verb args | verb args".
    private static string Batch(params string[] actions) =>
        string.Join(" | ", BridgeBatcher.Batch(actions.Select(ActionSpec.Parse)).Select(c => $"{c.Verb} {c.Args}"));

    [Fact]
    public void a_gtn_spin_of_three_detents_is_one_calc_command()
    {
        Assert.Equal("calc (>H:GTN750_KnobLargeInc) (>H:GTN750_KnobLargeInc) (>H:GTN750_KnobLargeInc)",
            Batch("hvar:GTN750_KnobLargeInc", "hvar:GTN750_KnobLargeInc", "hvar:GTN750_KnobLargeInc"));
    }

    [Fact]
    public void steps_of_one_lvar_add_up_into_one()
    {
        Assert.Equal("step DIM 0.3 0 1", Batch("lvar-step:DIM=0.1", "lvar-step:DIM=0.1", "lvar-step:DIM=0.1"));
    }

    [Fact]
    public void steps_of_different_lvars_or_ranges_stay_apart_in_order()
    {
        Assert.Equal("step A 1 0 10 | step B 1 0 10 | step A 1 0 5", Batch("lvar-step:A=1:0:10", "lvar-step:B=1:0:10", "lvar-step:A=1:0:5"));
    }

    [Fact]
    public void repeated_sets_of_one_lvar_the_last_wins()
    {
        Assert.Equal("set X 2", Batch("lvar:X=1", "lvar:X=0", "lvar:X=2"));
    }

    [Fact]
    public void a_b_event_push_and_release_stay_two_commands()
    {
        Assert.Equal("bvar K_Push | bvar K_Release", Batch("bvar:K_Push", "bvar:K_Release"));
    }

    [Fact]
    public void nothing_is_reordered_across_kinds()
    {
        Assert.Equal("calc (>H:A) | bvar K_Push | calc (>H:B)", Batch("hvar:A", "bvar:K_Push", "hvar:B"));
    }

    [Fact]
    public void a_long_burst_splits_into_commands_that_fit_losing_none()
    {
        var commands = BridgeBatcher.Batch(Enumerable.Repeat(ActionSpec.Parse("hvar:GTN650_2_KnobSmallInc"), 100));

        Assert.True(commands.Count > 1);
        Assert.All(commands, c => Assert.True(c.Args.Length <= BridgeBatcher.MaxArgs));
        Assert.Equal(100, commands.Sum(c => c.Args.Split(' ').Length));
    }

    [Fact]
    public void a_non_bridge_action_is_refused()
    {
        Assert.ThrowsAny<ArgumentException>(() => BridgeBatcher.Batch(new[] { ActionSpec.Parse("event:X") }));
    }

    [Fact]
    public void getmany_name_groups_each_fit_one_command()
    {
        var groups = BridgeClient.ChunkNames(Enumerable.Range(0, 200).Select(i => $"SOME_FAIRLY_LONG_LVAR_{i}")).ToList();

        Assert.True(groups.Count > 1);
        Assert.All(groups, g => Assert.True(string.Join(' ', g).Length <= BridgeBatcher.MaxArgs));
        Assert.Equal(200, groups.Sum(g => g.Count));
    }

    [Theory]
    [InlineData("clikstp-bridge 6", 6)]
    [InlineData(null, 0)]
    public void bridge_version_number_from_the_ping_reply(string? reply, int version)
    {
        Assert.Equal(version, BridgeClient.VersionNumber(reply));
    }

    [Fact]
    public async Task getmany_values_and_null_for_a_missing_lvar()
    {
        // A scripted bridge: answers every request with two L-vars, the second one unknown ("-").
        BridgeClient? client = null;
        client = new BridgeClient(line =>
        {
            var id = line.Split(' ')[0];
            Task.Run(() => { client!.OnMessage($"{id} part 0\nAvionicsConfiguration\t24\nG5\t-\n"); client.OnMessage($"{id} ok 2"); });
        }, "t");

        var got = await client.GetManyAsync(new[] { "AvionicsConfiguration", "G5" });

        Assert.Equal(24, got["AvionicsConfiguration"]);
        Assert.True(got.ContainsKey("G5"));
        Assert.Null(got["G5"]);
    }
}
