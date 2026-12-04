using Clikstp.Core;
using Xunit;

namespace Clikstp.Core.Tests;

/// <summary>The shipped tools plus the user's tools.json overlay ("hide", "order", their own tools).</summary>
public class ToolLibOverlayTests
{
    private const string Lib = """
        { "controls": { "left": 0, "right": 1, "big": 2 },
          "tools": [ { "id": "com1", "label": "COM 1", "left": { "cw": "event:A" } },
                     { "id": "nav1", "label": "NAV 1", "left": { "cw": "event:B" } },
                     { "id": "xpdr", "label": "XPDR",  "left": { "cw": "event:C" } } ] }
        """;

    private static string Ids(ToolSet t) => string.Join(",", t.Tools.Select(x => x.Id));

    [Fact]
    public void no_overlay_is_the_library_as_shipped()
    {
        Assert.Equal("com1,nav1,xpdr", Ids(ToolLibrary.Merge(Lib, null, out _)));
    }

    [Fact]
    public void overlay_hides_orders_replaces_and_adds()
    {
        var merged = ToolLibrary.Merge(Lib, """
            { "extends": "shipped", // comments are fine
              "hide": [ "nav1" ], "order": [ "xpdr" ],
              "tools": [ { "id": "COM1", "label": "My COM", "left": { "cw": "event:Z" } },
                         { "id": "mine", "label": "Mine", "left": { "cw": "event:M" } } ] }
            """, out var warnings);

        Assert.Equal("xpdr,COM1,mine", Ids(merged));       // nav1 hidden, xpdr ordered first, a new tool at the end
        Assert.Equal("My COM", merged.Tools[1].Label);     // COM1 replaced com1: ids match in any case
        Assert.Empty(warnings);
    }

    [Fact]
    public void ids_that_match_nothing_are_reported_not_fatal()
    {
        ToolLibrary.Merge(Lib, """{ "extends": "shipped", "hide": [ "baro-event" ], "order": [ "gone" ] }""", out var warnings);

        Assert.Equal(2, warnings.Count);
        Assert.Contains("baro-event", warnings[0]);         // the hide warning comes first
    }

    [Fact]
    public void a_hidden_tool_in_the_order_is_not_reported()
    {
        // What the page saves after a tool is dragged: the full order, hidden tools included.
        var merged = ToolLibrary.Merge(Lib, """
            { "extends": "shipped", "hide": [ "nav1" ], "order": [ "xpdr", "nav1", "com1" ] }
            """, out var warnings);

        Assert.Empty(warnings);
        Assert.Equal("xpdr,com1", Ids(merged));
    }

    [Fact]
    public void an_unknown_id_in_the_order_is_still_reported()
    {
        ToolLibrary.Merge(Lib, """{ "extends": "shipped", "hide": [ "nav1" ], "order": [ "gone", "nav1" ] }""", out var warnings);

        Assert.Contains("\"gone\"", Assert.Single(warnings));
    }

    [Fact]
    public void a_bad_overlay_tool_fails_like_a_bad_shipped_one()
    {
        Assert.Throws<FormatException>(() =>
            ToolLibrary.Merge(Lib, """{ "extends": "shipped", "tools": [ { "id": "bad", "left": { "cw": "nope" } } ] }""", out _));
    }

    [Fact]
    public void the_starter_overlay_changes_nothing()
    {
        Assert.True(ToolLibrary.IsOverlay(ToolLibrary.StarterOverlay));
        Assert.False(ToolLibrary.IsOverlay(Lib));
        Assert.Equal("com1,nav1,xpdr", Ids(ToolLibrary.Merge(Lib, ToolLibrary.StarterOverlay, out _)));
    }
}
