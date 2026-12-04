using Clikstp.Config;
using Clikstp.Core;
using Clikstp.Core.Avionics;
using Xunit;

namespace Clikstp.Core.Tests;

/// <summary>Reading settings.json: defaults, comments, and what's refused.</summary>
public class SettingsLoaderTests
{
    [Fact]
    public void empty_settings_are_the_defaults()
    {
        var s = SettingsLoader.Parse("{}");

        Assert.True(s.Audio.Enabled);
        Assert.True(s.Audio.Speech);
        Assert.False(s.Audio.SpeakReadouts);
        Assert.Null(s.Device.VendorIdValue);
    }

    [Fact]
    public void comments_trailing_commas_and_hex_ids_are_fine()
    {
        var s = SettingsLoader.Parse("""
            { // comments and trailing commas are fine
              "device": { "vendorId": "0xD010", "productId": "1601", },
              "audio": { "voiceRate": -3, "speech": false },
            }
            """);

        Assert.Equal(0xD010, s.Device.VendorIdValue);    // with 0x...
        Assert.Equal(0x1601, s.Device.ProductIdValue);   // ...or without
        Assert.Equal(-3, s.Audio.VoiceRate);
        Assert.False(s.Audio.Speech);
        Assert.True(s.Audio.Tones);                      // unset: keeps its default
    }

    [Theory]
    [InlineData("""{ "audio": { "voiceRate": 20 } }""")]       // voice rate out of range
    [InlineData("""{ "device": { "vendorId": "XYZ" } }""")]     // not a hex id
    [InlineData("""{ "schema": 2 }""")]                         // a schema this version doesn't know
    [InlineData("""{ "audio": """)]                             // broken JSON
    public void bad_settings_are_rejected(string json)
    {
        Assert.Throws<FormatException>(() => SettingsLoader.Parse(json));
    }
}

/// <summary>
/// The config store: first run, falling back to the shipped defaults, live reload when a file is saved, keeping the
/// last good version. Each test gets its own folders under the temp directory: "defaults" (what ships with the app)
/// and "config" (the user's folder). File watching takes real time, so these run in the "Timing" collection.
/// </summary>
[Collection("Timing")]
public class ConfigStoreTests : IDisposable
{
    private const string ToolsV1 = """{ "tools": [ { "id": "com1", "label": "COM 1", "left": { "cw": "event:A" } } ] }""";
    private const string ToolsV2 = """{ "tools": [ { "id": "com1", "label": "COM 1", "left": { "cw": "event:A" } }, { "id": "nav1", "label": "NAV 1", "left": { "cw": "event:B" } } ] }""";

    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "clikstp-test-" + Guid.NewGuid().ToString("N"));
    private readonly string _defaults;
    private readonly string _config;
    private readonly List<string> _log = new();

    public ConfigStoreTests()
    {
        _defaults = Path.Combine(_tmp, "defaults");
        _config = Path.Combine(_tmp, "config");
        Directory.CreateDirectory(_defaults);
        File.WriteAllText(Path.Combine(_defaults, "tools.json"), ToolsV1);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tmp, true); } catch { /* a watcher may still hold it for a moment */ }
    }

    private ConfigStore Store(string? oldFolder = null)
    {
        var store = new ConfigStore(new ConfigPaths(_config, _defaults, oldFolder), m => { lock (_log) _log.Add(m); });
        store.Load();
        return store;
    }

    private bool Logged(Func<string, bool> match) { lock (_log) return _log.Any(match); }

    private void UserFile(string name, string text)
    {
        Directory.CreateDirectory(_config);
        File.WriteAllText(Path.Combine(_config, name), text);
    }

    // --- First run ---

    [Fact]
    public void first_run_creates_settings_and_an_empty_tools_overlay()
    {
        File.WriteAllText(Path.Combine(_defaults, "settings.json"), """{ "audio": { "voiceRate": 2 } }""");
        using var store = Store();
        var paths = new ConfigPaths(_config, _defaults);

        Assert.True(File.Exists(paths.SettingsFile));
        Assert.True(ToolLibrary.IsOverlay(File.ReadAllText(paths.ToolsFile)));   // an overlay, not a copy
        Assert.Single(store.Tools.Tools);
        Assert.Equal(2, store.Settings.Audio.VoiceRate);
        Assert.False(store.ReloadNow());                                         // nothing changed
    }

    [Fact]
    public void an_old_full_tools_json_is_backed_up_and_replaced_by_an_overlay()
    {
        File.WriteAllText(Path.Combine(_defaults, "tools.json"), ToolsV2);
        UserFile("tools.json", ToolsV1);   // an old full copy: no "extends"

        using var store = Store();

        Assert.Single(Directory.GetFiles(_config, "tools.old-*.json"));
        Assert.True(ToolLibrary.IsOverlay(File.ReadAllText(Path.Combine(_config, "tools.json"))));
        Assert.Equal(2, store.Tools.Tools.Count);   // the shipped tools load
        Assert.True(Logged(m => m.Contains("full copy of an older version")));
    }

    [Fact]
    public void first_run_after_the_rename_copies_the_old_folder_over()
    {
        string old = Path.Combine(_tmp, "MegalodonSim");
        Directory.CreateDirectory(Path.Combine(old, "recon", "aircraft", "pa24"));
        File.WriteAllText(Path.Combine(_defaults, "tools.json"), ToolsV2);
        File.WriteAllText(Path.Combine(old, "tools.json"), ToolsV1);
        File.WriteAllText(Path.Combine(old, "settings.json"), """{ "audio": { "voiceRate": 4 } }""");
        File.WriteAllText(Path.Combine(old, "recon", "aircraft", "pa24", "lvars.csv"), "name,value");

        using var store = Store(oldFolder: old);

        Assert.Equal(4, store.Settings.Audio.VoiceRate);                                       // settings came over
        Assert.True(File.Exists(Path.Combine(_config, "recon", "aircraft", "pa24", "lvars.csv")));   // and the recon files
        Assert.Single(Directory.GetFiles(_config, "tools.old-*.json"));                        // the old full tools.json: a backup
        Assert.Equal(2, store.Tools.Tools.Count);
        Assert.True(File.Exists(Path.Combine(old, "settings.json")));                          // the old folder is left in place
    }

    [Fact]
    public void broken_at_start_up_uses_the_defaults_and_leaves_your_file_alone()
    {
        UserFile("tools.json", "{ not json");

        using var store = Store();

        Assert.Single(store.Tools.Tools);
        Assert.True(Logged(m => m.StartsWith("ERROR") && m.Contains("Using the defaults")));
        Assert.Equal("{ not json", File.ReadAllText(Path.Combine(_config, "tools.json")));
    }

    // --- Live reload ---

    [Fact]
    public void a_saved_tools_overlay_is_picked_up_live_and_a_broken_one_is_rejected()
    {
        using var store = Store();
        string toolsFile = Path.Combine(_config, "tools.json");
        using var changed = new ManualResetEventSlim();
        ToolSet? seen = null;
        store.ToolsChanged += t => { seen = t; changed.Set(); };
        store.StartWatching();

        File.WriteAllText(toolsFile, """{ "extends": "shipped", "tools": [ { "id": "nav1", "label": "NAV 1", "left": { "cw": "event:B" } } ] }""");
        Assert.True(changed.Wait(5000, TestContext.Current.CancellationToken));
        Assert.Equal(2, seen?.Tools.Count);

        changed.Reset();
        File.WriteAllText(toolsFile, """{ "extends": "shipped", "tools": [ { "id": "x", "left": { "cw": "nonsense" } } ] }""");
        Thread.Sleep(1200);
        Assert.False(changed.IsSet);                       // rejected...
        Assert.Equal(2, store.Tools.Tools.Count);          // ...the previous tools stay...
        Assert.True(Logged(m => m.StartsWith("ERROR in tools.json") && m.Contains("Keeping the previous version")));   // ...and why is logged
    }

    [Fact]
    public void a_saved_settings_json_is_picked_up_live()
    {
        using var store = Store();
        using var changed = new ManualResetEventSlim();
        store.SettingsChanged += _ => changed.Set();
        store.StartWatching();

        File.WriteAllText(Path.Combine(_config, "settings.json"), """{ "audio": { "speech": false } }""");

        Assert.True(changed.Wait(5000, TestContext.Current.CancellationToken));
        Assert.False(store.Settings.Audio.Speech);
    }

    // --- avionics.json: the shipped catalog plus your additions ---

    [Fact]
    public void avionics_json_adds_to_the_shipped_catalog_live()
    {
        File.WriteAllText(Path.Combine(_defaults, "avionics.json"), """
            { "keys": { "7": { "legend": "D->", "function": "dto" } },
              "families": { "gns530": { "label": "GNS 530", "variants": [ { "id": "a", "detect": "AS530_GPS_INNER", "unit": "AS530" } ], "bindings": "gns" } },
              "bindings": { "gns": { "dto": [ { "press": "input:{unit}_DIRECTTO=1" } ] } } }
            """);
        Directory.CreateDirectory(_config);
        using var store = Store();
        Assert.Equal(new[] { "gns530" }, store.Catalog.Families.Select(f => f.Id));   // no user avionics.json: the shipped one

        using var changed = new ManualResetEventSlim();
        AvionicsCatalog? seen = null;
        store.CatalogChanged += c => { seen = c; changed.Set(); };
        store.StartWatching();
        string userFile = Path.Combine(_config, "avionics.json");

        File.WriteAllText(userFile, """
            { "families": { "gns430": { "label": "GNS 430", "variants": [ { "id": "b", "detect": "MY430_GPS_INNER", "unit": "MY430" } ], "bindings": "gns" } } }
            """);
        Assert.True(changed.Wait(5000, TestContext.Current.CancellationToken));
        Assert.Equal(new[] { "gns530", "gns430" }, seen!.Families.Select(f => f.Id));

        changed.Reset();
        File.WriteAllText(userFile, """{ "families": { "x": { "variants": [ ] , "bindings": "missing" } } }""");
        Thread.Sleep(1200);
        Assert.False(changed.IsSet);                      // a broken avionics.json is rejected
        Assert.Equal(2, store.Catalog.Families.Count);    // the previous catalog stays

        File.Delete(userFile);
        Assert.True(changed.Wait(5000, TestContext.Current.CancellationToken));
        Assert.Single(store.Catalog.Families);            // deleting it goes back to the shipped catalog
    }
}
