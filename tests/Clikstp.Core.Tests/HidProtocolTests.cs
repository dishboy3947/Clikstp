using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

using Clikstp.Core;
using Xunit;

namespace Clikstp.Core.Tests;

public class HidProtocolTests
{
    /// <summary>
    /// Packets coming in from the pad follow this schema.
    /// We only really look at the first 4 bytes in the array when working with
    /// the encoder knobs.
    /// Byte [0] - message type.  We only look at 1's coming from here.
    /// Byte [1] - control. 0 is the left encoder, 1 is the right encoder, 2 is the big encoder. Keys
    ///            would have a control value of 16 - 31 (HidProtocol.KeyNumber converts this).
    /// Byte [2] - event kind. It's an enum found in the "DeviceInput.cs" file. Match the firmware's EVT_* constants.
    ///            1 - CW turn
    ///            2 - CCW turn
    ///            3 - Encoder press
    ///            4 - Encoder release
    /// Byte [3] - number of detents sent in the packet.  0 is treated as 1.
    /// Byte [4 ...] - unused.  The real packets are 32 bytes in length and padded with zeros.
    /// 
    /// Packets going TO the macro pad
    /// Sending a Byte[1] with a value of 3.  This is sent every second so the pad knows
    /// The clickstp app is running/alive.
    /// Screen Text: [4, line, text..., 0].  The line is 0 for the tool name and 1 for the readout,
    ///              followed by up to 21 ASCII characters ending in a zero byte.
    ///              
    /// The tests below will utilize the named constants instead of raw numbers, for readability and 
    /// sanity purposes when expanding this to other QMK-compatible hardware.
    /// </summary>
    [Fact]
    public void Parses_a_big_encoder_clockwise_click()
    {
        bool ok = HidProtocol.TryParse(new byte[] {
            HidProtocol.MsgInput,
            (byte)Kb16EncoderControlAssignments.BigEncoder,
            (byte)InputKind.Cw,
            1
        }, out var input);

        Assert.True(ok);
        Assert.Equal(2, input.Control);
        Assert.Equal(InputKind.Cw, input.Kind);
        Assert.Equal(1, input.Count);
    }

    [Fact]
    public void Parses_a_release_and_ignores_extra_bytes()
    {
        bool ok = HidProtocol.TryParse(new byte[] {
            HidProtocol.MsgInput,
            (byte)Kb16EncoderControlAssignments.LeftEncoder,
            (byte)InputKind.Release,
            1,
            0,  // extra bytes to ignore
            0
        }, out var input);

        Assert.True(ok);
        Assert.Equal(0, input.Control);
        Assert.Equal(InputKind.Release, input.Kind);
    }

    [Fact]
    public void A_count_of_zero_counts_as_one()
    {
        Assert.True(HidProtocol.TryParse(new byte[]
            {
                HidProtocol.MsgInput,
                (byte)Kb16EncoderControlAssignments.RightEncoder,
                (byte)InputKind.Ccw,
                0
            }, out var input));
        Assert.Equal(1, input.Count);
    }

    [Theory]
    [InlineData(new byte[] {
        HidProtocol.MsgFeedback,
        (byte)Kb16EncoderControlAssignments.LeftEncoder,
        (byte)InputKind.Cw,
        1
    })]
    [InlineData(new byte[]
    {
        HidProtocol.MsgInput,
        (byte)Kb16EncoderControlAssignments.LeftEncoder,
        9,
        1
    })]
    [InlineData(new byte[]
    {
        HidProtocol.MsgInput,
        (byte)(Kb16EncoderControlAssignments.LeftEncoder),
        (byte)InputKind.Cw
    })]
    public void Reject_packets_that_are_not_inputs(byte[] packet)
    {
        Assert.False(HidProtocol.TryParse(packet, out _));
    }

    // HID Protocol Testing 

    [Fact]
    public void protocol_test_heartbeat()
    {
        var heartbeat = HidProtocol.BuildHeartbeat();

        Assert.Equal(32, heartbeat.Length);
        Assert.Equal(HidProtocol.MsgHeartbeat, heartbeat[0]);
        Assert.True(heartbeat.Skip(1).All(b => b == 0));
    }

    [Fact]
    public void protocol_test_display()
    {
        var display = HidProtocol.BuildDisplay(0, "GNS 530");
        Assert.Equal(32, display.Length);
        Assert.True(display[0] == HidProtocol.MsgDisplay && display[1] == 0);
        Assert.Equal("GNS 530", System.Text.Encoding.ASCII.GetString(display, 2, 7));
        Assert.Equal(0, display[9]);
    }

    [Fact]
    public void protocol_test_long_text()
    {
        var display = HidProtocol.BuildDisplay(1, new string('A', 40));
        Assert.Equal(HidProtocol.DisplayColumns, display.Skip(2).TakeWhile(b => b != 0).Count());
    }

    [Fact]
    public void protocol_test_non_ascii_handling()
    {
        var display = HidProtocol.BuildDisplay(1, "D→ é");
        Assert.True((byte)'?' == display[3]);
    }

    [Fact]
    public void protocol_throws_exception_if_trying_to_push_gt_2_lines()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => HidProtocol.BuildDisplay(2, "x"));
    }

    [Fact]
    public void protocol_keys_16to31_are_controls_and_encoders_are_not()
    {
        Assert.Equal(1, HidProtocol.KeyNumber(16));
        Assert.Equal(16, HidProtocol.KeyNumber(31));
        Assert.Null(HidProtocol.KeyNumber(2));
        Assert.Null(HidProtocol.KeyNumber(32));
    }

    [Fact]
    public void protocol_register_key_press()
    {
        var press = new byte[] { 1, 28, 3, 1 };
        HidProtocol.TryParse(press, out var k);
        Assert.Equal(13, HidProtocol.KeyNumber(k.Control));
        Assert.True(InputKind.Press == k.Kind);
    }

    [Fact]
    public void protocol_tool_config_screen_config()
    {
        var t = ToolConfigLoader.Parse("""{ "tools": [ { "id": "g5", "label": "G5 #1", "display": "G5 TOP", "left": { "cw": "event:X" } } ] }""").Tools[0];
        Assert.Equal("G5 TOP", t.ScreenText);

        var t2 = ToolConfigLoader.Parse("""{ "tools": [ { "id": "c", "label": "COM 1", "left": { "cw": "event:X" } } ] }""").Tools[0];
        Assert.Equal("COM 1", t2.ScreenText);
    }   
}
