using System.Text.Json;
using System.Xml;

namespace Clikstp.Config;

/// <summary>What setup works on: this user's folders, the app's shipped packages and exe, and a check for the sim.</summary>
/// <param name="ConfigRoot">CLIKSTP's config folder, where the record of what was installed is kept.</param>
/// <param name="ShippedDir">The packages shipped with the app (the install folder's msfs\).</param>
/// <param name="SimRunning">True while MSFS 2024 runs (its packages are in use then).</param>
public sealed record MsfsSetupContext(
    string AppData, string LocalAppData, string ConfigRoot, string ShippedDir, string ExePath, Func<bool> SimRunning);

/// <summary>
/// Puts CLIKSTP's MSFS 2024 add-ons in place and takes them away again, for the installer (CLIKSTP --setup-msfs,
/// --remove-msfs) and for the app's check at start (packages from a newer app replace older ones). What it installed
/// is recorded in msfs-addons.json in the config folder, so removal takes away exactly that and nothing else.
/// </summary>
public static class MsfsSetup
{
    public const int Ok = 0, Failed = 1, SimIsRunning = 2, NoSim = 3;

    /// <summary>The value of --addons that means "the sim's own Community folder" (forgetting a chosen folder).</summary>
    public const string CommunityKeyword = "community";

    public sealed record Result(int ExitCode, IReadOnlyList<string> Lines)
    {
        public override string ToString() => string.Join(Environment.NewLine, Lines);
    }

    /// <summary>What was installed: the folder the user chose (null: the sim's Community folder) and each package copy.</summary>
    public sealed record Record(string? AddonsFolder, List<string> Installed);

    public static string RecordFile(string configRoot) => Path.Combine(configRoot, "msfs-addons.json");

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public static Record? ReadRecord(string configRoot)
    {
        try
        {
            string file = RecordFile(configRoot);
            if (!File.Exists(file)) return null;
            var r = JsonSerializer.Deserialize<Record>(File.ReadAllText(file), Json);
            return r is null ? null : r with { Installed = r.Installed ?? new List<string>() };
        }
        catch (JsonException) { return null; }
        catch (IOException) { return null; }
    }

    private static void WriteRecord(string configRoot, Record record)
    {
        Directory.CreateDirectory(configRoot);
        File.WriteAllText(RecordFile(configRoot), JsonSerializer.Serialize(record, Json));
    }

    /// <summary>
    /// Installs (or updates) the shipped packages and sets exe.xml.
    /// </summary>
    /// <param name="addonsFolder">Where the packages go: a folder (for an add-on manager), <see cref="CommunityKeyword"/>,
    /// or null to keep the last choice (the Community folder the first time).</param>
    /// <param name="startWithSim">true: add our exe.xml entry; false: take it out; null: leave exe.xml as it is.</param>
    public static Result Install(MsfsSetupContext ctx, string? addonsFolder, bool? startWithSim)
    {
        var lines = new List<string>();
        if (ctx.SimRunning())
            return new Result(SimIsRunning, new[] { "Microsoft Flight Simulator 2024 is running. Close it, then run the setup again." });

        var sims = MsfsAddons.FindSims(ctx.AppData, ctx.LocalAppData);
        foreach (var s in sims)
            lines.Add($"MSFS 2024 ({s.Edition}): {s.ConfigDir}" + (s.PackagesPath is null ? " (UserCfg.opt names no packages folder)" : $", packages in {s.PackagesPath}"));

        var previous = ReadRecord(ctx.ConfigRoot);
        string? chosen = addonsFolder is null ? previous?.AddonsFolder
            : string.Equals(addonsFolder.Trim(), CommunityKeyword, StringComparison.OrdinalIgnoreCase) ? null
            : addonsFolder.Trim();

        var targets = chosen is not null
            ? new List<string> { chosen }
            : sims.Where(s => s.PackagesPath is not null && Directory.Exists(s.PackagesPath))
                  .Select(s => MsfsAddons.CommunityFolder(s.PackagesPath!))
                  .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        if (sims.Count == 0 && chosen is null)
            return new Result(NoSim, new[]
            {
                "MSFS 2024 wasn't found for this Windows user (no UserCfg.opt). Start the sim once, close it, and run the setup again,",
                "or choose the folder the add-ons should go in.",
            });

        int code = Ok;
        var shipped = MsfsAddons.ShippedPackages(ctx.ShippedDir);
        if (shipped.Count == 0) lines.Add($"No add-on packages were shipped in {ctx.ShippedDir}.");
        if (targets.Count == 0 && shipped.Count > 0)
        {
            lines.Add("No Community folder found: the packages folder in UserCfg.opt doesn't exist. Add-ons not installed.");
            code = Failed;
        }

        var installed = new List<string>();
        foreach (string target in targets)
            foreach (string package in shipped)
            {
                string name = Path.GetFileName(package);
                try
                {
                    var r = MsfsAddons.InstallPackage(package, target, MsfsAddons.Replace.WhenDifferent);
                    installed.Add(Path.Combine(target, name));
                    lines.Add($"{name} {MsfsAddons.PackageVersion(package)}: {Describe(r)} in {target}");
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    lines.Add($"{name}: couldn't install in {target}: {e.Message}");
                    code = Failed;
                }
            }

        // Copies from an earlier setup that aren't wanted now (the folder changed): take them away.
        foreach (string old in previous?.Installed ?? new List<string>())
        {
            if (installed.Contains(old, StringComparer.OrdinalIgnoreCase)) continue;
            try { if (MsfsAddons.RemovePackage(old)) lines.Add($"Removed the earlier copy {old}"); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { lines.Add($"Couldn't remove {old}: {e.Message}"); }
        }

        if (code == Ok || installed.Count > 0)
            WriteRecord(ctx.ConfigRoot, new Record(chosen, installed));

        if (startWithSim is bool start)
        {
            if (sims.Count == 0) lines.Add("exe.xml: no MSFS 2024 config folder found, so CLIKSTP won't start with the sim yet. Run the setup again after the sim's first start.");
            foreach (var sim in sims)
                code = Worst(code, start ? AddLaunch(sim, ctx.ExePath, lines) : RemoveLaunch(sim, lines));
        }

        return new Result(code, lines);
    }

    /// <summary>Takes away what <see cref="Install"/> put in place: the recorded packages and our exe.xml entries.</summary>
    public static Result Remove(MsfsSetupContext ctx)
    {
        var lines = new List<string>();
        int code = Ok;
        bool running = ctx.SimRunning();
        if (running) lines.Add("Microsoft Flight Simulator 2024 is running: its add-ons may be in use.");

        var record = ReadRecord(ctx.ConfigRoot);
        var left = new List<string>();
        foreach (string dir in record?.Installed ?? new List<string>())
        {
            try
            {
                if (MsfsAddons.RemovePackage(dir)) lines.Add($"Removed {dir}");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                lines.Add($"Couldn't remove {dir}: {e.Message}");
                left.Add(dir);
                code = running ? SimIsRunning : Failed;
            }
        }
        if (left.Count > 0) WriteRecord(ctx.ConfigRoot, new Record(record?.AddonsFolder, left));
        else if (File.Exists(RecordFile(ctx.ConfigRoot))) File.Delete(RecordFile(ctx.ConfigRoot));

        // A folder the user chose for the add-ons goes too, once empty (never the sim's own Community folder).
        if (left.Count == 0 && record?.AddonsFolder is { } chosen && Directory.Exists(chosen)
            && !Directory.EnumerateFileSystemEntries(chosen).Any())
        {
            try { Directory.Delete(chosen); lines.Add($"Removed the empty add-on folder {chosen}"); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }

        foreach (var sim in MsfsAddons.FindSims(ctx.AppData, ctx.LocalAppData))
            code = Worst(code, RemoveLaunch(sim, lines));
        return new Result(code, lines);
    }

    /// <summary>
    /// At app start: replaces recorded package copies that are older than the ones shipped with this app (after an
    /// update). Does nothing without a record (the add-ons were never set up, or were taken away) or while the sim runs.
    /// </summary>
    public static Result Refresh(MsfsSetupContext ctx)
    {
        var record = ReadRecord(ctx.ConfigRoot);
        if (record is null || record.Installed.Count == 0) return new Result(Ok, Array.Empty<string>());

        var shipped = MsfsAddons.ShippedPackages(ctx.ShippedDir)
            .ToDictionary(p => Path.GetFileName(p), StringComparer.OrdinalIgnoreCase);
        var due = record.Installed
            .Where(d => shipped.TryGetValue(Path.GetFileName(d), out var p)
                        && MsfsAddons.CompareVersions(MsfsAddons.PackageVersion(p), MsfsAddons.PackageVersion(d)) > 0)
            .ToList();
        if (due.Count == 0) return new Result(Ok, Array.Empty<string>());
        if (ctx.SimRunning())
            return new Result(SimIsRunning, new[] { $"Newer MSFS add-ons ship with this version ({string.Join(", ", due.Select(Path.GetFileName))}); they'll be updated when CLIKSTP starts with the sim closed." });

        var lines = new List<string>();
        int code = Ok;
        foreach (string dir in due)
        {
            string parent = Path.GetDirectoryName(dir)!;
            if (!Directory.Exists(parent)) continue;   // the folder went away (a moved Community folder): leave it to setup
            var package = shipped[Path.GetFileName(dir)];
            try
            {
                var r = MsfsAddons.InstallPackage(package, parent, MsfsAddons.Replace.WhenOlder);
                lines.Add($"{Path.GetFileName(dir)} {MsfsAddons.PackageVersion(package)}: {Describe(r)} in {parent}");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                lines.Add($"Couldn't update {dir}: {e.Message}");
                code = Failed;
            }
        }
        return new Result(code, lines);
    }

    private static int AddLaunch(MsfsAddons.SimInstall sim, string exePath, List<string> lines)
    {
        try
        {
            string? text = File.Exists(sim.ExeXml) ? MsfsAddons.ReadExeXml(sim.ExeXml) : null;
            if (text is not null && string.Equals(MsfsAddons.LaunchPath(text), exePath, StringComparison.OrdinalIgnoreCase))
            {
                lines.Add($"exe.xml ({sim.Edition}): already starts CLIKSTP with the sim.");
                return Ok;
            }
            MsfsAddons.WriteExeXml(sim.ExeXml, MsfsAddons.WithLaunch(text, exePath));
            lines.Add($"exe.xml ({sim.Edition}): CLIKSTP starts with the sim ({sim.ExeXml}).");
            return Ok;
        }
        catch (XmlException e)
        {
            lines.Add($"exe.xml ({sim.Edition}) isn't valid XML, so it was left alone ({e.Message}). Fix or delete {sim.ExeXml}, then run the setup again.");
            return Failed;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            lines.Add($"exe.xml ({sim.Edition}): couldn't write {sim.ExeXml}: {e.Message}");
            return Failed;
        }
    }

    private static int RemoveLaunch(MsfsAddons.SimInstall sim, List<string> lines)
    {
        if (!File.Exists(sim.ExeXml)) return Ok;
        try
        {
            string? without = MsfsAddons.WithoutLaunch(MsfsAddons.ReadExeXml(sim.ExeXml));
            if (without is null) return Ok;
            MsfsAddons.WriteExeXml(sim.ExeXml, without);
            lines.Add($"exe.xml ({sim.Edition}): CLIKSTP no longer starts with the sim.");
            return Ok;
        }
        catch (XmlException e)
        {
            lines.Add($"exe.xml ({sim.Edition}) isn't valid XML, so it was left alone ({e.Message}).");
            return Failed;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            lines.Add($"exe.xml ({sim.Edition}): couldn't write {sim.ExeXml}: {e.Message}");
            return Failed;
        }
    }

    private static int Worst(int a, int b) => Math.Max(a, b);

    private static string Describe(MsfsAddons.PackageResult r) => r switch
    {
        MsfsAddons.PackageResult.Installed => "installed",
        MsfsAddons.PackageResult.Updated => "updated",
        MsfsAddons.PackageResult.UpToDate => "already there",
        _ => "a newer copy is there; left as it is",
    };
}
