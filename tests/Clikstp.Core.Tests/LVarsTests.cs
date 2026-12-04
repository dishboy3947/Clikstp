using Clikstp.Core;
using Xunit;

namespace Clikstp.Core.Tests;

/// <summary>
/// L-var values can come from SimConnect or from the bridge. Once the bridge has read one, its value wins (SimConnect
/// can be stale for some aircraft), and a disagreement is noted once for the log.
/// </summary>
public class LVarsTests
{
    private readonly LVarReadings _readings = new();

    [Fact]
    public void before_the_bridge_reads_it_simconnects_reading_counts()
    {
        Assert.Equal(1, _readings.FromSimConnect("G5", 1));
    }

    [Fact]
    public void the_bridge_disagreeing_is_noted_once_and_wins_from_then_on()
    {
        _readings.FromSimConnect("G5", 1);

        Assert.Equal(0, _readings.FromBridge("G5", 0, out var note));
        Assert.Contains("reported 1", note);

        Assert.Null(_readings.FromSimConnect("G5", 1));   // SimConnect is ignored for it now

        _readings.FromBridge("G5", 0, out var again);
        Assert.Null(again);                               // not repeated
    }

    [Fact]
    public void a_reading_simconnect_never_sent_is_noted_too()
    {
        _readings.FromBridge("AvionicsConfiguration", 24, out var note);

        Assert.Contains("reported nothing", note);
    }

    [Fact]
    public void agreeing_sources_say_nothing()
    {
        _readings.FromSimConnect("SAME", 3);
        _readings.FromBridge("SAME", 3, out var note);

        Assert.Null(note);
    }

    [Fact]
    public void after_a_disconnect_simconnect_counts_again()
    {
        _readings.FromSimConnect("G5", 1);
        _readings.FromBridge("G5", 0, out _);

        _readings.Clear();

        Assert.Equal(1, _readings.FromSimConnect("G5", 1));
    }
}
