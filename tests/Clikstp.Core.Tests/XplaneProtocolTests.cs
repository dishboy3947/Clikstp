using System.Text.Json.Nodes;
using Clikstp.XPlane;
using Xunit;

namespace Clikstp.Core.Tests;

/// <summary>Reading and writing X-Plane's web API messages (REST answers and WebSocket messages).</summary>
public class XplaneProtocolTests
{
    [Fact]
    public void capabilities()
    {
        var caps = XPlaneProtocol.ParseCapabilities("""{"api":{"versions":["v1","v2"]},"x-plane":{"version":"12.1.4"}}""");

        Assert.Contains("v2", caps.Versions);
        Assert.Equal("12.1.4", caps.XPlane);
    }

    [Fact]
    public void list_parsing_skips_broken_entries()
    {
        var list = XPlaneProtocol.ParseList("""{"data":[{"id":7,"name":"sim/a","value_type":"float"},{"id":8,"name":"sim/b"},{"name":"broken"}]}""");

        Assert.Equal(2, list.Count);
        Assert.Equal(new XpItem(7, "sim/a", "float"), list[0]);
        Assert.Null(list[1].Type);
    }

    [Fact]
    public void lists_can_be_a_bare_array_with_ids_as_strings_unsigned_or_large()
    {
        var list = XPlaneProtocol.ParseList("""[{"id":"12","name":"sim/s"},{"id":18446744073709551615,"name":"sim/u"},{"id":1253033683792,"name":"sim/big"}]""");

        Assert.Equal(3, list.Count);
        Assert.Equal(12, list[0].Id);
        Assert.Equal(1253033683792, list[2].Id);
    }

    [Fact]
    public void count()
    {
        Assert.Equal(4521, XPlaneProtocol.ParseCount("""{"data":4521}"""));
    }

    [Fact]
    public void update_values_number_array_and_base64_text()
    {
        string path = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("Aircraft/Laminar Research/Cessna 172 SP/Cessna_172SP.acf\0\0\0"));
        var m = XPlaneProtocol.ParseMessage($$$"""{"type":"dataref_update_values","data":{"7":1.5,"8":[0,0.25],"9":"{{{path}}}"}}""");

        Assert.Equal(1.5, m.Values![7].At(-1));
        Assert.Equal(0.25, m.Values[8].At(1));
        Assert.Equal("Aircraft/Laminar Research/Cessna 172 SP/Cessna_172SP.acf", m.Values[9].Text);   // the NULs are cut
    }

    [Fact]
    public void an_error_result()
    {
        var m = XPlaneProtocol.ParseMessage("""{"req_id":3,"type":"result","success":false,"error_code":"invalid_dataref_id","error_message":"no such dataref"}""");

        Assert.Equal("result", m.Type);
        Assert.Equal(3, m.ReqId);
        Assert.False(m.Success);
        Assert.Equal("no such dataref", m.Error);
    }

    [Fact]
    public void set_message_sends_whole_numbers_as_integers_with_the_element()
    {
        var dataref = JsonNode.Parse(XPlaneProtocol.SetDataref(5, 7, 1, 2))!["params"]!["datarefs"]![0]!;

        Assert.Equal("1", dataref["value"]!.ToJsonString());
        Assert.Equal(2, dataref["index"]!.GetValue<int>());
    }

    [Fact]
    public void set_message_type()
    {
        Assert.Equal("dataref_set_values", JsonNode.Parse(XPlaneProtocol.SetDataref(5, 7, 1, 2))!["type"]!.GetValue<string>());
    }

    [Fact]
    public void holding_a_command_has_no_duration()
    {
        var command = JsonNode.Parse(XPlaneProtocol.SetCommandActive(6, 9, true))!["params"]!["commands"]![0]!;

        Assert.True(command["is_active"]!.GetValue<bool>());
        Assert.Null(command["duration"]);
    }

    [Fact]
    public void names_drop_L_and_split_off_the_element()
    {
        Assert.Equal(("sim/x", 3), XPlaneProtocol.SplitIndex("L:sim/x[3]"));
    }

    [Fact]
    public void picks_the_newest_api_version_v2_at_least()
    {
        Assert.Equal("v3", XPlaneProtocol.PickVersion(new[] { "v1", "v2", "v3" }));
        Assert.Null(XPlaneProtocol.PickVersion(new[] { "v1" }));
    }
}
