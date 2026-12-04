using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

using Clikstp.Core;
using Xunit;

namespace Clikstp.Core.Tests;

public class ActionSpecificationTests
{
    /// <summary>
    /// MSFS event/input event specification tests to test the ActionSpec parser
    /// when input and client events are sent.
    /// </summary>
    [Fact]
    public void client_event_no_data()
    {
        var noop_event = ActionSpec.Parse("event:COM_RADIO_WHOLE_INC");
        Assert.Equal(ActionKind.ClientEvent, noop_event.Kind);
        Assert.Equal("COM_RADIO_WHOLE_INC", noop_event.Name);
        Assert.True(noop_event.Data == 0);
    }

    [Fact]
    public void client_event_with_data()
    {
        var data_event = ActionSpec.Parse("event:SOME_EVENT@7");
        Assert.Equal(ActionKind.ClientEvent, data_event.Kind);
        Assert.Equal("SOME_EVENT", data_event.Name);
        Assert.Equal((int)7, (int)data_event.Data);
    }

    [Fact]
    public void input_event_with_value()
    {
        // ccw turn of the big knob on the right side of the GPS unit
        var input_event = ActionSpec.Parse("input:AS530_GPS_INNER=-1");
        Assert.Equal(ActionKind.InputEvent, input_event.Kind);
        Assert.Equal("AS530_GPS_INNER", input_event.Name);
        Assert.Equal(-1, input_event.Value);
    }

    [Fact]
    public void input_event_with_plus_sign()
    {
        // incrementer test
        var input_event = ActionSpec.Parse("input:X=+1");
        Assert.Equal(1, input_event.Value);
    }

    [Fact]
    public void next_page_action()
    {
        var next_page = ActionSpec.Parse("page:next");
        Assert.Equal(ActionKind.PageNext, next_page.Kind);
    }

    [Fact]
    public void action_string_cleanup()
    {
        var action = ActionSpec.Parse(" EVENT:Foo ");
        Assert.Equal("Foo", action.Name);
        Assert.Equal(ActionKind.ClientEvent, action.Kind);
    }

    [Fact]
    public void string_round_trip_test()
    {
        string actionString = "input:A=1";
        var input = ActionSpec.Parse(actionString);
        Assert.Equal(actionString, input.ToString());
    }

    [Theory]
    [InlineData("bogus:thing")] // unknown prefix
    [InlineData("input:NAME")]  // missing value
    [InlineData("input:NAME=stringsCantGoHere")] // wrong datatype
    [InlineData("event:")]  // no value supplied
    [InlineData("event:X@-1")] // negative event data
    public void exception_test_format_exceptions(string specString)
    {
        Assert.Throws<FormatException>(() => ActionSpec.Parse(specString));    
    }
}
