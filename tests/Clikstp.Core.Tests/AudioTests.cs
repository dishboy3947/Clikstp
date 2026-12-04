using Clikstp.Audio;
using Clikstp.Core;
using Xunit;

namespace Clikstp.Core.Tests;

/// <summary>How readouts are put into words. Plain functions: no timing involved.</summary>
public class SpeechTextTests
{
    private static readonly Tool Com = AudioTools.Com;
    private static readonly Tool Xpdr = AudioTools.Xpdr;
    private static readonly Tool Nav = AudioTools.Nav;

    [Fact]
    public void digits_are_spoken_one_by_one()
    {
        Assert.Equal("one two one point five zero zero", SpeechText.Digits("121.500"));
    }

    [Theory]
    [InlineData("121.500", "121.5")]
    [InlineData("118.000", "118.0")]     // one decimal is kept
    [InlineData("118.025", "118.025")]
    public void trailing_zeros_are_trimmed(string frequency, string trimmed)
    {
        Assert.Equal(trimmed, SpeechText.TrimFrequency(frequency));
    }

    [Fact]
    public void the_speak_field_wins_over_the_label()
    {
        Assert.Equal("Com one", SpeechText.Name(Com));
        Assert.Equal("NAV 1", SpeechText.Name(Nav));     // no speak field: the label
    }

    [Theory]
    [InlineData("121.500 / 118.000", null, "active one two one point five, standby one one eight point zero")]   // nothing before: all of it
    [InlineData("121.500 / 118.025", "121.500 / 118.000", "standby one one eight point zero two five")]       // only what changed
    [InlineData("118.000 / 121.500", "121.500 / 118.000", "active one one eight point zero, standby one two one point five")]   // a swap: both
    [InlineData("121.500 / 118.000", "121.500 / 118.000", "")]                                                // no change: nothing
    public void a_radio_readout_says_what_changed(string text, string? previous, string spoken)
    {
        Assert.Equal(spoken, SpeechText.Readout(Com, text, previous));
    }

    [Fact]
    public void the_transponder_is_a_squawk()
    {
        Assert.Equal("squawk one two zero zero", SpeechText.Readout(Xpdr, "1200", null));
    }
}

/// <summary>The tones are generated, not loaded from files: check the WAV bytes.</summary>
public class ToneGeneratorTests
{
    private readonly byte[] _wav = ToneGenerator.Click(440, 70);

    private string Text(int at) => System.Text.Encoding.ASCII.GetString(_wav, at, 4);

    [Fact]
    public void wav_length_is_the_header_plus_the_samples()
    {
        Assert.Equal(44 + 70 * ToneGenerator.SampleRate / 1000 * 2, _wav.Length);   // 16-bit mono
    }

    [Fact]
    public void wav_header_and_sizes()
    {
        Assert.Equal("RIFF", Text(0));
        Assert.Equal("WAVE", Text(8));
        Assert.Equal("data", Text(36));
        Assert.Equal(_wav.Length - 8, BitConverter.ToInt32(_wav, 4));
        Assert.Equal(_wav.Length - 44, BitConverter.ToInt32(_wav, 40));
    }

    [Fact]
    public void pitch_rises_with_tool_order()
    {
        Assert.True(ToneGenerator.ToolPitch(0) < ToneGenerator.ToolPitch(1));
        Assert.True(ToneGenerator.ToolPitch(4) < ToneGenerator.ToolPitch(5));
    }

    [Fact]
    public void a_rest_is_silent()
    {
        Assert.All(ToneGenerator.Sequence((0, 50)).Skip(44), b => Assert.Equal(0, b));
    }
}

/// <summary>
/// What the pad plays and says as tools change and frequencies move, including the page's Sound checkboxes: tool
/// change tone, speak selected tool, speak active frequency, speak standby frequency. The audio runs on its own
/// thread with short delays, so these tests wait for it (Settle) and run in the "Timing" collection.
/// </summary>
[Collection("Timing")]
public class AudioFeedbackTests
{
    private static readonly Tool Com = AudioTools.Com;
    private static readonly Tool Xpdr = AudioTools.Xpdr;
    private static readonly Tool Nav = AudioTools.Nav;

    private readonly FakeOutput _out = new();

    private AudioFeedback Audio(bool tone = false, bool tool = false, bool active = false, bool standby = false) =>
        new(AudioTools.Set, _out, new AudioFeedback.Options
        {
            Tones = tone, SpeakTool = tool, SpeakActive = active, SpeakStandby = standby,
            SelectDelay = TimeSpan.FromMilliseconds(30), ReadoutDelay = TimeSpan.FromMilliseconds(30),
        });

    private static void Settle(int ms = 200) => Thread.Sleep(ms);

    // Select COM 1 (121.500 active, 118.000 standby), tune the standby, then swap.
    private static void SelectTuneSwap(AudioFeedback a)
    {
        a.ToolSelected(Com, "121.500 / 118.000");
        Settle();
        a.ReadoutChanged(Com, "121.500 / 118.025");
        Settle();
        a.ReadoutChanged(Com, "118.025 / 121.500");
        Settle();
    }

    // --- The checkboxes ---

    [Fact]
    public void shipped_defaults_say_the_tool_name_only()
    {
        using var a = new AudioFeedback(AudioTools.Set, _out, new AudioFeedback.Options
        {
            SelectDelay = TimeSpan.FromMilliseconds(30), ReadoutDelay = TimeSpan.FromMilliseconds(30),
        });
        SelectTuneSwap(a);

        Assert.Equal(1, _out.Tones);
        Assert.Equal(new[] { "Com one" }, _out.Spoken);
    }

    [Fact]
    public void muted_is_silent()
    {
        using var a = Audio();
        SelectTuneSwap(a);
        a.Message("Pad connected.");
        Settle();

        Assert.Equal(0, _out.Tones);
        Assert.Empty(_out.Spoken);
    }

    [Fact]
    public void tone_only()
    {
        using var a = Audio(tone: true);
        SelectTuneSwap(a);

        Assert.Equal(1, _out.Tones);
        Assert.Empty(_out.Spoken);
    }

    [Fact]
    public void selected_tool_only()
    {
        using var a = Audio(tool: true);
        SelectTuneSwap(a);

        Assert.Equal(0, _out.Tones);
        Assert.Equal(new[] { "Com one" }, _out.Spoken);
    }

    [Fact]
    public void active_frequency_is_said_on_selecting_and_on_a_swap_but_not_while_tuning()
    {
        using var a = Audio(tool: true, active: true);
        SelectTuneSwap(a);

        Assert.Equal(new[] { "Com one. active one two one point five", "active one one eight point zero two five" }, _out.Spoken);
    }

    [Fact]
    public void standby_frequency_is_said_on_selecting_and_while_tuning()
    {
        using var a = Audio(standby: true);
        SelectTuneSwap(a);

        Assert.Equal(new[]
        {
            "standby one one eight point zero",
            "standby one one eight point zero two five",
            "standby one two one point five",   // the swap put 121.5 in standby
        }, _out.Spoken);
    }

    [Fact]
    public void a_squawk_counts_as_standby()
    {
        using var a = Audio(active: true);
        a.ToolSelected(Xpdr, "1200");
        Settle();
        a.ReadoutChanged(Xpdr, "7000");
        Settle();

        Assert.Empty(_out.Spoken);
    }

    [Fact]
    public void a_swap_with_standby_only_says_just_the_new_standby()
    {
        // The swap and a quick tune kinda happen together: only the standby half is said, compared with the pair before them.
        using var a = Audio(standby: true);
        a.ToolSelected(Com, "121.500 / 118.000");
        Settle();
        a.ReadoutChanged(Com, "118.000 / 121.500");
        a.ReadoutChanged(Com, "118.000 / 121.525");
        Settle();

        Assert.Equal(new[] { "standby one one eight point zero", "standby one two one point five two five" }, _out.Spoken);
    }

    // --- Timing: what's said once things settle ---

    [Fact]
    public void rolling_through_tools_tones_each_but_speaks_only_the_last()
    {
        using var a = Audio(tone: true, tool: true, active: true, standby: true);
        a.ToolSelected(Com, "121.500 / 118.000");
        a.ToolSelected(Nav, "110.000 / 109.000");
        Settle(350);

        Assert.Equal(2, _out.Tones);                                   // a tone per tool change
        var spoken = Assert.Single(_out.Spoken);                        // only the tool it settled on...
        Assert.StartsWith("NAV 1", spoken);
        Assert.Contains("active one one zero point zero", spoken);     // ...with its frequencies
        Assert.True(_out.Stops >= 2);                                   // speech is cut off at each change
    }

    [Fact]
    public void a_burst_of_turns_is_one_phrase_with_the_final_value()
    {
        using var a = Audio(tool: true, active: true, standby: true);
        a.ToolSelected(Com, "121.500 / 118.000");
        Settle(250);
        _out.ClearSpoken();

        a.ReadoutChanged(Com, "121.500 / 118.025");
        a.ReadoutChanged(Com, "121.500 / 118.050");
        a.ReadoutChanged(Com, "121.500 / 118.075");
        Settle(300);

        Assert.Equal(new[] { "standby one one eight point zero seven five" }, _out.Spoken);
    }

    [Fact]
    public void a_readout_just_after_the_selection_joins_its_phrase()
    {
        using var a = Audio(tool: true, active: true, standby: true);
        a.ToolSelected(Com, null);
        a.ReadoutChanged(Com, "121.500 / 118.000");
        Settle(300);

        Assert.StartsWith("Com one. active one two one", Assert.Single(_out.Spoken));
    }

    // --- Messages ---

    [Fact]
    public void routine_messages_stay_silent()
    {
        using var a = Audio(tone: true, tool: true);
        a.Message("Loaded 12 tools from x");
        a.Message("Tools: COM 1, COM 2");
        a.Message("[msfs] Aircraft loaded.");
        Settle(150);

        Assert.Equal(0, _out.Tones);
        Assert.Empty(_out.Spoken);
    }

    [Fact]
    public void an_error_a_connection_and_a_page_change_each_make_a_sound()
    {
        using var a = Audio(tone: true, tool: true);
        a.Message("Sim not connected.");     // error tone
        a.Message("Pad connected.");         // connect chime
        a.Message("XPDR: page 2 of 2");      // page tick
        Settle(300);

        Assert.Equal(3, _out.Tones);
        Assert.Empty(_out.Spoken);           // a page change is a tick, not spoken
    }

    // --- Fan-out ---

    [Fact]
    public void composite_forwards_to_every_output()
    {
        var first = new FakeFeedback();
        var second = new FakeFeedback();
        var both = new CompositeFeedback(first, second);

        both.Message("hi");
        both.ToolSelected(Com, "x");
        both.ReadoutChanged(Com, "y");

        Assert.Single(first.Messages);
        Assert.Single(second.Messages);
        Assert.Single(first.Selected);
        Assert.Single(second.Readouts);
    }
}

/// <summary>The three tools the audio tests use.</summary>
internal static class AudioTools
{
    private static ToolPage[] NoBindings => new[] { new ToolPage(BoundControl.None, BoundControl.None) };

    public static readonly Tool Com = new("com1", "COM 1", "com1", Array.Empty<string>(), NoBindings, "Com one");
    public static readonly Tool Xpdr = new("xpdr", "XPDR", "xpdr", Array.Empty<string>(), NoBindings, "Transponder");
    public static readonly Tool Nav = new("nav1", "NAV 1", "nav1", Array.Empty<string>(), NoBindings);
    public static readonly ToolSet Set = new(new ControlMap(), new[] { Com, Xpdr, Nav });
}
