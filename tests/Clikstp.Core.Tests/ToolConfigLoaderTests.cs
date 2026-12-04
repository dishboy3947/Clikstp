using Clikstp.Core;
using Xunit;

namespace Clikstp.Core.Tests;

/// <summary>Reading a tools file: pages, {variables}, and what's refused at load time.</summary>
public class ToolConfigLoaderTests
{
    private readonly ToolSet _set = SampleTools.Load();

    private Tool Tool(string id) => _set.Tools.Single(t => t.Id == id);

    [Fact]
    public void tools_and_controls_load()
    {
        Assert.Equal(3, _set.Tools.Count);
        Assert.Equal(2, _set.Controls.Big);
    }

    [Fact]
    public void unit_variable_is_filled_in_requires_and_actions()
    {
        var gns = Tool("gns530");

        Assert.Equal("AS530_GPS_INNER", gns.Requires.Single());
        Assert.Equal("AS530_GPS_INNER", gns.Pages[0].Right.Cw!.Name);
    }

    [Fact]
    public void release_is_parsed_and_a_missing_side_is_empty()
    {
        var gns = Tool("gns530");

        Assert.Equal(0, gns.Pages[0].Right.Release!.Value);
        Assert.Equal(BoundControl.None, gns.Pages[0].Left);
    }

    [Fact]
    public void left_and_right_shorthand_becomes_one_page()
    {
        Assert.Single(Tool("com1").Pages);
    }

    [Fact]
    public void a_pages_list_is_kept_with_its_label()
    {
        Assert.Equal(2, Tool("xpdr").Pages.Count);
        Assert.Equal("XPDR", Tool("xpdr").Label);
    }

    [Theory]
    [InlineData("""{ "tools": [ { "id": "a", "left": { "cw": "nope" } } ] }""")]                       // a bad action string
    [InlineData("""{ "tools": [ { "id": "a", "left": { "cw": "event:{x}" } } ] }""")]                  // an unknown {variable}
    [InlineData("""{ "tools": [ { "id": "a" } ] }""")]                                                 // a tool with no bindings
    [InlineData("""{ "tools": [ { "id": "a", "left": {} }, { "id": "A", "left": {} } ] }""")]          // the same id twice (any case)
    [InlineData("""{ "controls": { "left": 1, "right": 1, "big": 2 }, "tools": [] }""")]               // two controls on one number
    [InlineData("{ not json")]                                                                         // not JSON at all
    public void bad_tool_files_are_rejected(string json)
    {
        Assert.Throws<FormatException>(() => ToolConfigLoader.Parse(json));
    }
}
