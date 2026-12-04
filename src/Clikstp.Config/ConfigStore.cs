using Clikstp.Core;
using Clikstp.Core.Avionics;

namespace Clikstp.Config;

/// <summary>
/// Owns the configuration. Loads and validates it, keeps the last good version when an edit is broken, and watches
/// the config folder so a saved change takes effect without restarting.
/// <list type="bullet">
/// <item>settings.json: copied from the shipped template on first run, then yours.</item>
/// <item>tools.json: the shipped library (defaults\tools.json, read fresh every start) plus your overlay
/// (<see cref="ToolLibrary"/>): hide, order, replace or add tools. An older full copy is backed up and replaced by an
/// empty overlay, so app updates reach you.</item>
/// <item>avionics.json: the shipped catalog plus, optionally, your additions (<see cref="AvionicsCatalog.Merge"/>).</item>
/// </list>
/// Changes are announced through <see cref="ToolsChanged"/>, <see cref="SettingsChanged"/> and
/// <see cref="CatalogChanged"/> (raised on a timer thread).
/// </summary>
public sealed partial class ConfigStore : IDisposable
{
    private static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(300);

    private readonly ConfigPaths _paths;
    private readonly Action<string> _log;
    private readonly object _gate = new();
    private FileSystemWatcher? _watcher;
    private Timer? _timer;
    private string? _toolsText, _settingsText, _avionicsText;
    private string? _toolLibrary, _avionicsLibrary;

    public ConfigStore(ConfigPaths paths, Action<string>? log = null)
    {
        _paths = paths;
        _log = log ?? (_ => { });
    }

    public ConfigPaths Paths => _paths;
    public ToolSet Tools { get; private set; } = new(new ControlMap(), Array.Empty<Tool>());
    public AppSettings Settings { get; private set; } = new();
    public AvionicsCatalog Catalog { get; private set; } = AvionicsCatalog.Empty;

    public event Action<ToolSet>? ToolsChanged;
    public event Action<AppSettings>? SettingsChanged;
    public event Action<AvionicsCatalog>? CatalogChanged;

    /// <summary>
    /// First load. Seeds what's missing, moves an older full tools.json aside, and loads everything. A broken file
    /// falls back to the shipped version (with the reason logged), so the pad always starts with something usable.
    /// </summary>
    public void Load()
    {
        MigrateFromLegacy();
        Directory.CreateDirectory(_paths.Root);
        Seed(_paths.DefaultSettingsFile, _paths.SettingsFile);
        PrepareToolsOverlay();

        _toolLibrary = ReadText(_paths.DefaultToolsFile);
        _avionicsLibrary = ReadText(_paths.DefaultAvionicsFile);
        if (_toolLibrary is null) _log($"ERROR: the shipped {_paths.DefaultToolsFile} is missing, so only your own tools are available.");

        lock (_gate)
        {
            (Settings, _settingsText) = LoadOrDefault(_paths.SettingsFile, SettingsLoader.Parse,
                () => ReadText(_paths.DefaultSettingsFile) is { } d ? SettingsLoader.Parse(d) : new AppSettings());
            (Tools, _toolsText) = LoadOrDefault(_paths.ToolsFile, MergeTools,
                () => MergeTools(null));
            (Catalog, _avionicsText) = LoadOrDefault(_paths.AvionicsFile, MergeAvionics,
                () => MergeAvionics(null));
        }

        _log($"Config folder: {_paths.Root} ({Tools.Tools.Count} tools, {Catalog.Families.Count} avionics units)");
    }

    /// <summary>Watch the config folder and apply saved changes.</summary>
    public void StartWatching()
    {
        if (_watcher is not null) return;

        _timer = new Timer(_ => ReloadNow(), null, Timeout.Infinite, Timeout.Infinite);
        _watcher = new FileSystemWatcher(_paths.Root, "*.json")
        {
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.CreationTime,
            IncludeSubdirectories = false,
        };
        FileSystemEventHandler poke = (_, _) => _timer?.Change(Debounce, Timeout.InfiniteTimeSpan);
        _watcher.Changed += poke;
        _watcher.Created += poke;
        _watcher.Deleted += poke;
        _watcher.Renamed += (_, _) => _timer?.Change(Debounce, Timeout.InfiniteTimeSpan);
        _watcher.EnableRaisingEvents = true;
    }

    /// <summary>
    /// Re-read the files. One whose text hasn't changed is skipped; a broken one is reported and the previous
    /// version stays in force. Returns true if anything changed.
    /// </summary>
    public bool ReloadNow()
    {
        ToolSet? newTools = null;
        AppSettings? newSettings = null;
        AvionicsCatalog? newCatalog = null;

        lock (_gate)
        {
            if (TryReload(_paths.SettingsFile, ref _settingsText, t => SettingsLoader.Parse(t!), "settings.json", out var s, optional: false))
                Settings = newSettings = s!;
            if (TryReload(_paths.ToolsFile, ref _toolsText, MergeTools, "tools.json", out var t, optional: true))
                Tools = newTools = t!;
            if (TryReload(_paths.AvionicsFile, ref _avionicsText, MergeAvionics, "avionics.json", out var a, optional: true))
                Catalog = newCatalog = a!;
        }

        if (newSettings is not null) SettingsChanged?.Invoke(newSettings);
        if (newTools is not null) ToolsChanged?.Invoke(newTools);
        if (newCatalog is not null) CatalogChanged?.Invoke(newCatalog);
        return newSettings is not null || newTools is not null || newCatalog is not null;
    }

    public void Dispose()
    {
        _watcher?.Dispose();
        _timer?.Dispose();
    }

    // --- The pieces -----------------------------------------------------------------------------

    private ToolSet MergeTools(string? overlay)
    {
        var set = ToolLibrary.Merge(_toolLibrary ?? """{ "tools": [] }""", overlay, out var warnings);
        foreach (var w in warnings) _log($"WARNING {w}");
        return set;
    }

    private AvionicsCatalog MergeAvionics(string? overlay) =>
        _avionicsLibrary is null && overlay is null ? AvionicsCatalog.Empty
        : AvionicsCatalog.Merge(_avionicsLibrary ?? """{ "keys": {}, "families": {}, "bindings": {} }""", overlay);

    // A missing tools.json gets the empty overlay. An older full copy (no "extends") is moved aside, so the shipped
    // tools, kept up to date, take over; your old file stays next to it to copy from.
    private void PrepareToolsOverlay()
    {
        string path = _paths.ToolsFile;
        string? text = ReadText(path);
        if (text is null)
        {
            File.WriteAllText(path, ToolLibrary.StarterOverlay);
            _log($"Created {path}: your changes on top of the shipped tools (none yet).");
            return;
        }
        if (ToolLibrary.IsOverlay(text) || !LooksLikeFullToolsFile(text)) return;

        string backup = Path.Combine(_paths.Root, $"tools.old-{DateTime.Now:yyyyMMdd-HHmmss}.json");
        File.Move(path, backup);
        File.WriteAllText(path, ToolLibrary.StarterOverlay);
        _log($"Your tools.json was a full copy of an older version; the shipped tools now come from the app and stay " +
             $"up to date. Moved yours to {Path.GetFileName(backup)}: copy any tools you changed into tools.json's \"tools\" list.");
    }

    // First run after the rename: bring settings, tools, avionics and the recon collection over from the old folder
    // (left in place, so nothing is lost). The old tools.json then goes through the usual older-copy handling.
    private void MigrateFromLegacy()
    {
        if (_paths.LegacyRoot is not { } old || Directory.Exists(_paths.Root) || !Directory.Exists(old)) return;
        Directory.CreateDirectory(_paths.Root);
        foreach (var name in new[] { "settings.json", "tools.json", "avionics.json" })
        {
            string from = Path.Combine(old, name);
            if (File.Exists(from)) File.Copy(from, Path.Combine(_paths.Root, name));
        }
        string recon = Path.Combine(old, "recon");
        if (Directory.Exists(recon)) CopyTree(recon, Path.Combine(_paths.Root, "recon"));
        _log($"Copied your settings, tools and recon collection from {old} (the app's old name); that folder can be deleted.");
    }

    private static void CopyTree(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.GetFiles(from)) File.Copy(file, Path.Combine(to, Path.GetFileName(file)), overwrite: false);
        foreach (var dir in Directory.GetDirectories(from)) CopyTree(dir, Path.Combine(to, Path.GetFileName(dir)));
    }

    private static bool LooksLikeFullToolsFile(string text)
    {
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(text, new System.Text.Json.JsonDocumentOptions
            {
                CommentHandling = System.Text.Json.JsonCommentHandling.Skip,
                AllowTrailingCommas = true,
            });
            return doc.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object
                && doc.RootElement.EnumerateObject().Any(p => p.NameEquals("tools"));
        }
        catch (System.Text.Json.JsonException) { return false; }   // broken: leave it for you to fix
    }

    private void Seed(string from, string to)
    {
        if (File.Exists(to) || !File.Exists(from)) return;
        File.Copy(from, to);
        _log($"Created {to} from the defaults.");
    }

    // Your file if it's valid; otherwise the shipped version, with the reason logged.
    private (T Value, string? Text) LoadOrDefault<T>(string file, Func<string, T> parse, Func<T> fallback)
    {
        string? text = ReadText(file);
        if (text is not null)
        {
            try { return (parse(text), text); }
            catch (FormatException ex) { _log($"ERROR in {file}: {ex.Message} Using the defaults until it is fixed."); }
        }

        try { return (fallback(), text); }   // remember a broken text, so only a new edit triggers a reload
        catch (FormatException ex)
        {
            _log($"ERROR in the shipped defaults for {Path.GetFileName(file)}: {ex.Message}");
            return (default!, text);
        }
    }

    // optional: the file may be deleted (tools.json, avionics.json), which means "no changes of mine".
    private bool TryReload<T>(string file, ref string? lastText, Func<string?, T> parse, string label, out T? value, bool optional)
    {
        value = default;
        string? text = ReadText(file);
        if (text == lastText || (text is null && !optional)) return false;
        lastText = text;

        try
        {
            value = parse(text);
            _log($"Reloaded {label}.");
            return true;
        }
        catch (FormatException ex)
        {
            _log($"ERROR in {label}: {ex.Message} Keeping the previous version.");
            return false;
        }
    }

    // Editors often hold the file briefly while saving, so retry a few times.
    private static string? ReadText(string path)
    {
        for (int attempt = 0; attempt < 5; attempt++)
        {
            try { return File.Exists(path) ? File.ReadAllText(path) : null; }
            catch (IOException) { Thread.Sleep(50); }
        }
        return null;
    }
}
