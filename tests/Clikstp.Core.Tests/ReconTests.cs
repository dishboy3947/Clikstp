using Clikstp.Recon;
using Xunit;
using Verdict = Clikstp.Recon.ChangeFilter.Verdict;

namespace Clikstp.Core.Tests;

/// <summary>
/// Recon's (and learn mode's) noise filter: anything that changes during the hands-off moment is muted, and so is
/// anything that changes in bursts (animations, timers), so what's left is what you touched.
/// </summary>
public class ReconTests
{
    private static readonly DateTime T0 = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    private readonly ChangeFilter _filter = new() { BurstLimit = 3, BurstWindow = TimeSpan.FromSeconds(2) };

    public ReconTests()
    {
        _filter.StartCalibration(T0, TimeSpan.FromSeconds(5));   // hands off for the first 5 seconds
    }

    private Verdict At(string name, double seconds) => _filter.Judge(name, T0.AddSeconds(seconds));

    [Fact]
    public void a_change_while_hands_off_is_ignored_and_stays_muted()
    {
        Assert.Equal(Verdict.Ignore, At("L:TIMER", 1));
        Assert.Equal(Verdict.Ignore, At("L:TIMER", 10));
    }

    [Fact]
    public void a_new_change_after_hands_off_shows()
    {
        Assert.Equal(Verdict.Show, At("L:KNOB", 10));
    }

    [Fact]
    public void a_burst_gets_muted_and_stays_muted_until_unmuted()
    {
        var verdict = Verdict.Show;
        for (int k = 1; k <= 4; k++) verdict = At("L:ANIM", 10 + k * 0.1);

        Assert.Equal(Verdict.JustMuted, verdict);
        Assert.Equal(Verdict.Ignore, At("L:ANIM", 20));

        Assert.True(_filter.Unmute("L:ANIM"));
        Assert.Equal(Verdict.Show, At("L:ANIM", 30));
    }

    [Fact]
    public void spread_out_changes_are_not_a_burst()
    {
        var verdict = Verdict.Show;
        for (int k = 0; k < 3; k++) verdict = At("L:SLOW", 40 + k * 3);

        Assert.Equal(Verdict.Show, verdict);
    }
}
