using Clikstp.Core;
using Xunit;

namespace Clikstp.Core.Tests;

/// <summary>
/// LevelStepper turns step: clicks into absolute levels: it needs the current level first, adds the clicks up, clamps
/// to the range, and ignores the sim echoing back a value it just wrote.
/// </summary>
public class LevelStepperTests
{
    private static readonly ActionSpec Up = ActionSpec.Parse("step:L=0.1");
    private static readonly ActionSpec Down = ActionSpec.Parse("step:L=-0.1");
    private static readonly DateTime T0 = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime AfterEchoWindow = T0 + LevelStepper.EchoWindow + TimeSpan.FromMilliseconds(1);

    private readonly LevelStepper _stepper = new();

    // Levels are doubles: 0.1 + 0.2 isn't exactly 0.3, so compare to 9 decimal places.
    private static void Near(double expected, double? actual)
    {
        Assert.NotNull(actual);
        Assert.Equal(expected, actual!.Value, 9);
    }

    // Tell the stepper the sim's level for control 1, the way the first click's reading would.
    private void KnownLevel(double level, ulong control = 1, ActionSpec? action = null)
    {
        _stepper.Step(control, action ?? Up, T0);
        _stepper.OnReported(control, level, T0);
    }

    [Fact]
    public void unknown_level_the_first_click_asks_for_it()
    {
        var first = _stepper.Step(1, Up, T0);

        Assert.Null(first.Write);
        Assert.True(first.NeedsLevel);
    }

    [Fact]
    public void unknown_level_is_only_asked_for_once()
    {
        _stepper.Step(1, Up, T0);
        var second = _stepper.Step(1, Up, T0);

        Assert.Null(second.Write);
        Assert.False(second.NeedsLevel);
    }

    [Fact]
    public void waiting_clicks_apply_together_on_the_first_reading()
    {
        _stepper.Step(1, Up, T0);
        _stepper.Step(1, Up, T0);

        Near(0.7, _stepper.OnReported(1, 0.5, T0));   // 0.5 + two clicks of 0.1
    }

    [Fact]
    public void known_level_clamps_at_the_top_and_steps_back_down()
    {
        KnownLevel(0.85);

        Near(1.0, _stepper.Step(1, Up, T0).Write);
        Near(1.0, _stepper.Step(1, Up, T0).Write);    // stays at the top
        Near(0.9, _stepper.Step(1, Down, T0).Write);
    }

    [Fact]
    public void known_level_clamps_at_the_bottom()
    {
        KnownLevel(0.05, control: 2, action: Down);

        Near(0.0, _stepper.Step(2, Down, T0).Write);
    }

    [Fact]
    public void the_sims_late_echo_is_ignored_and_a_later_change_is_believed()
    {
        KnownLevel(0.5);                    // the first click wrote 0.6
        _stepper.Step(1, Up, T0);           // writes 0.7

        // 0.6 arriving now is the sim catching up with our first write, not a new level.
        Assert.Null(_stepper.OnReported(1, 0.6, T0 + TimeSpan.FromMilliseconds(100)));
        Near(0.8, _stepper.Step(1, Up, T0).Write);

        // After the echo window a report is a real change (someone turned the knob in the cockpit).
        Assert.Null(_stepper.OnReported(1, 0.2, AfterEchoWindow));
        Near(0.3, _stepper.Step(1, Up, AfterEchoWindow).Write);
    }

    [Fact]
    public void a_custom_range_clamps_at_its_own_max()
    {
        var percent = ActionSpec.Parse("step:P=5:0:100");
        KnownLevel(97, action: percent);

        Near(100, _stepper.Step(1, percent, T0).Write);
    }

    [Fact]
    public void many_small_steps_dont_drift()
    {
        var tiny = ActionSpec.Parse("step:L=0.01");
        KnownLevel(0.0, action: tiny);

        double? last = null;
        for (int i = 0; i < 30; i++) last = _stepper.Step(1, tiny, T0).Write;

        Near(0.31, last);
    }

    [Fact]
    public void a_level_reported_before_any_click_is_used_on_the_first_click()
    {
        Assert.False(_stepper.HasLevel(9));

        _stepper.OnReported(9, 0.4, T0);

        Assert.True(_stepper.HasLevel(9));
        Near(0.5, _stepper.Step(9, Up, T0).Write);
    }

    [Fact]
    public void a_click_count_keeps_counting_both_ways_from_zero()
    {
        // The G1000's FMS knob: its input event counts clicks. Each click the same way must write a new value
        // (writing the same value again is no change to the sim), and left from 0 must go below 0.
        var cw = ActionSpec.Parse("step:AS1000_FMS_LOWER_MFD=1:-1000000:1000000");
        var ccw = ActionSpec.Parse("step:AS1000_FMS_LOWER_MFD=-1:-1000000:1000000");
        KnownLevel(0, action: cw);                         // the first click writes 1

        Near(2, _stepper.Step(1, cw, T0).Write);
        Near(3, _stepper.Step(1, cw, T0).Write);
        for (int i = 0; i < 5; i++) _stepper.Step(1, ccw, T0);

        Near(-3, _stepper.Step(1, ccw, T0).Write);
    }

    [Fact]
    public void reset_forgets_the_levels()
    {
        KnownLevel(0.5);

        _stepper.Reset();
        var after = _stepper.Step(1, Up, T0);

        Assert.Null(after.Write);
        Assert.True(after.NeedsLevel);
    }
}
