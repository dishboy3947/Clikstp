using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Clikstp.Config;

/// <summary>
/// Where MSFS 2024 keeps its configuration and add-ons, and the pieces CLIKSTP puts there: its add-on packages (the WASM
/// bridge, the toolbar panel) and its line in exe.xml, which starts CLIKSTP with the sim. Plain file work on folders
/// it's given, so it's tested on any OS; <see cref="MsfsSetup"/> puts it together for the installer and the app.
/// </summary>
public static class MsfsAddons
{
    /// <summary>The sim's process name, to check it isn't running before packages change under it.</summary>
    public const string SimProcess = "FlightSimulator2024";

    /// <summary>Our Launch.Addon's Name in exe.xml: how our entry is told from everyone else's.</summary>
    public const string LaunchName = "CLIKSTP";

    /// <summary>The switch exe.xml starts CLIKSTP with: start quietly, and do nothing when it already runs.</summary>
    public const string FromSimSwitch = "--from-sim";

    public const string SteamFolder = "Microsoft Flight Simulator 2024";
    public const string StoreFolder = "Microsoft.Limitless_8wekyb3d8bbwe";

    /// <summary>An installed copy of MSFS 2024: its config folder (UserCfg.opt, exe.xml) and where its packages are.</summary>
    /// <param name="Edition">"Steam" or "Microsoft Store".</param>
    /// <param name="PackagesPath">InstalledPackagesPath from UserCfg.opt; null when the file doesn't name one.</param>
    public sealed record SimInstall(string Edition, string ConfigDir, string? PackagesPath)
    {
        public string UserCfg => Path.Combine(ConfigDir, "UserCfg.opt");
        public string ExeXml => Path.Combine(ConfigDir, "exe.xml");
    }

    /// <summary>The config folders MSFS 2024 uses: Steam's, then the Microsoft Store / Xbox app's.</summary>
    public static IEnumerable<(string Edition, string ConfigDir)> ConfigFolders(string appData, string localAppData)
    {
        yield return ("Steam", Path.Combine(appData, SteamFolder));
        yield return ("Microsoft Store", Path.Combine(localAppData, "Packages", StoreFolder, "LocalCache"));
    }

    /// <summary>Every MSFS 2024 found on this computer: those whose UserCfg.opt exists (the sim writes it on first run).</summary>
    public static IReadOnlyList<SimInstall> FindSims(string appData, string localAppData)
    {
        var found = new List<SimInstall>();
        foreach (var (edition, dir) in ConfigFolders(appData, localAppData))
        {
            string cfg = Path.Combine(dir, "UserCfg.opt");
            if (!File.Exists(cfg)) continue;
            string? packages = null;
            try { packages = PackagesPath(File.ReadAllText(cfg)); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            found.Add(new SimInstall(edition, dir, packages));
        }
        return found;
    }

    private static readonly Regex PackagesLine = new(@"^\s*InstalledPackagesPath\s+""([^""]+)""", RegexOptions.Multiline);

    /// <summary>The InstalledPackagesPath line's folder (the last one, as the sim reads it), or null.</summary>
    public static string? PackagesPath(string userCfgText)
    {
        var matches = PackagesLine.Matches(userCfgText);
        if (matches.Count == 0) return null;
        string path = matches[^1].Groups[1].Value.Trim();
        return path.Length == 0 ? null : path;
    }

    /// <summary>The add-on folder inside a packages folder: Community, where MSFS 2024 and other add-ons put them.</summary>
    public static string CommunityFolder(string packagesPath) => Path.Combine(packagesPath, "Community");

    // ----- packages -----

    /// <summary>A package folder's manifest.json package_version, or null (no manifest, or none in it).</summary>
    public static string? PackageVersion(string packageDir)
    {
        string manifest = Path.Combine(packageDir, "manifest.json");
        if (!File.Exists(manifest)) return null;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(manifest));
            return doc.RootElement.TryGetProperty("package_version", out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        }
        catch (JsonException) { return null; }
        catch (IOException) { return null; }
    }

    /// <summary>Compares dotted versions part by part as numbers (0.10.0 &gt; 0.9.3). A missing version is the oldest.</summary>
    public static int CompareVersions(string? a, string? b)
    {
        if (a is null || b is null) return a is null ? (b is null ? 0 : -1) : 1;
        string[] pa = a.Split('.'), pb = b.Split('.');
        for (int i = 0; i < Math.Max(pa.Length, pb.Length); i++)
        {
            long x = i < pa.Length && long.TryParse(pa[i], out var px) ? px : 0;
            long y = i < pb.Length && long.TryParse(pb[i], out var py) ? py : 0;
            if (x != y) return x.CompareTo(y);
        }
        return 0;
    }

    /// <summary>Is <paramref name="dir"/> an MSFS package folder (it has a manifest.json)?</summary>
    public static bool IsPackage(string dir) => File.Exists(Path.Combine(dir, "manifest.json"));

    /// <summary>The package folders shipped with the app (each folder of <paramref name="shippedDir"/> with a manifest).</summary>
    public static IReadOnlyList<string> ShippedPackages(string shippedDir) =>
        Directory.Exists(shippedDir)
            ? Directory.GetDirectories(shippedDir).Where(IsPackage).OrderBy(d => d, StringComparer.OrdinalIgnoreCase).ToList()
            : Array.Empty<string>();

    public enum PackageResult { Installed, Updated, UpToDate, NewerInstalled }

    /// <summary>When an installed copy is replaced.</summary>
    public enum Replace
    {
        /// <summary>Whenever its version isn't the shipped one (setup: the app and its packages go together).</summary>
        WhenDifferent,
        /// <summary>Only when the shipped one is newer (the app's check at start).</summary>
        WhenOlder,
    }

    /// <summary>
    /// Puts the package folder <paramref name="source"/> into <paramref name="addonsFolder"/> under the same name, or
    /// replaces the copy there (as a whole, so no file of an older version is left behind). The new copy is built beside
    /// it first and swapped in, so a failure part way leaves the old copy in place. Throws IOException on failure.
    /// </summary>
    public static PackageResult InstallPackage(string source, string addonsFolder, Replace replace = Replace.WhenDifferent)
    {
        string name = Path.GetFileName(Path.TrimEndingDirectorySeparator(source));
        string target = Path.Combine(addonsFolder, name);
        bool exists = Directory.Exists(target);
        if (exists && IsPackage(target))   // a folder without a manifest is a broken copy: always replaced
        {
            int cmp = CompareVersions(PackageVersion(source), PackageVersion(target));
            if (cmp == 0) return PackageResult.UpToDate;
            if (cmp < 0 && replace == Replace.WhenOlder) return PackageResult.NewerInstalled;
        }

        ReplaceFolder(source, target);
        return exists ? PackageResult.Updated : PackageResult.Installed;
    }

    /// <summary>Removes a package folder we installed. Only removes folders that are packages (have a manifest).</summary>
    public static bool RemovePackage(string dir)
    {
        if (!Directory.Exists(dir) || !IsPackage(dir)) return false;
        DeleteDir(dir);
        return true;
    }

    /// <summary>
    /// Puts a copy of <paramref name="source"/> at <paramref name="target"/>, replacing what's there as a whole. The copy
    /// is built beside it first and swapped in, so a failure part way leaves the old one in place. Files named in
    /// <paramref name="keep"/> (a user's own settings in the old folder) are carried over. Throws IOException on failure.
    /// </summary>
    internal static void ReplaceFolder(string source, string target, IEnumerable<string>? keep = null)
    {
        string parent = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(target))!;
        string name = Path.GetFileName(Path.TrimEndingDirectorySeparator(target));
        bool exists = Directory.Exists(target);
        Directory.CreateDirectory(parent);
        string fresh = Path.Combine(parent, "." + name + ".clikstp-new");
        string old = Path.Combine(parent, "." + name + ".clikstp-old");
        DeleteDir(fresh);
        DeleteDir(old);
        CopyDir(source, fresh);
        if (exists)
            foreach (string file in keep ?? Array.Empty<string>())
                if (File.Exists(Path.Combine(target, file)))
                    File.Copy(Path.Combine(target, file), Path.Combine(fresh, file), overwrite: true);
        if (exists) Directory.Move(target, old);
        try { Directory.Move(fresh, target); }
        catch
        {
            if (exists) Directory.Move(old, target);   // put the old copy back
            DeleteDir(fresh);
            throw;
        }
        DeleteDir(old);
    }

    internal static void CopyDir(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (string file in Directory.GetFiles(from))
            File.Copy(file, Path.Combine(to, Path.GetFileName(file)), overwrite: true);
        foreach (string dir in Directory.GetDirectories(from))
            CopyDir(dir, Path.Combine(to, Path.GetFileName(dir)));
    }

    /// <summary>Deletes a folder and everything in it. A link (junction) is removed itself, not what it points to.</summary>
    internal static void DeleteDir(string dir)
    {
        var info = new DirectoryInfo(dir);
        if (!info.Exists) return;
        if (info.LinkTarget is not null) { info.Delete(); return; }
        foreach (var file in info.GetFiles())
        {
            file.Attributes = FileAttributes.Normal;   // a read-only file would stop the delete
            file.Delete();
        }
        foreach (var sub in info.GetDirectories()) DeleteDir(sub.FullName);
        info.Delete();
    }

    // ----- exe.xml -----

    static MsfsAddons()
    {
        // exe.xml is often written as Windows-1252, which .NET reads only with the code-page encodings registered.
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    /// <summary>An exe.xml with nothing but our entry, for a sim that has none yet.</summary>
    public static string NewExeXml() =>
        "<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n" +
        "<SimBase.Document Type=\"SimConnect\" version=\"1,0\">\r\n" +
        "  <Descr>SimConnect</Descr>\r\n" +
        "  <Filename>SimConnect.xml</Filename>\r\n" +
        "  <Disabled>False</Disabled>\r\n" +
        "  <Launch.ManualLoad>False</Launch.ManualLoad>\r\n" +
        "</SimBase.Document>\r\n";

    /// <summary>Our Launch.Addon entries in a parsed exe.xml.</summary>
    private static List<XElement> OurEntries(XDocument doc) =>
        doc.Root!.Elements("Launch.Addon")
            .Where(e => string.Equals(((string?)e.Element("Name"))?.Trim(), LaunchName, StringComparison.OrdinalIgnoreCase))
            .ToList();

    /// <summary>The exe our entry starts, or null when there's no entry (or the text isn't exe.xml).</summary>
    public static string? LaunchPath(string exeXml)
    {
        try { return OurEntries(Parse(exeXml)).Select(e => ((string?)e.Element("Path"))?.Trim()).FirstOrDefault(); }
        catch (XmlException) { return null; }
    }

    /// <summary>
    /// The exe.xml text with our entry set to start <paramref name="exePath"/> (added, or the existing one updated);
    /// everybody else's entries and settings are left as they are. Throws XmlException when the text isn't XML (the
    /// caller leaves such a file alone rather than overwrite it).
    /// </summary>
    public static string WithLaunch(string? exeXml, string exePath)
    {
        var doc = Parse(string.IsNullOrWhiteSpace(exeXml) ? NewExeXml() : exeXml);
        var ours = OurEntries(doc);
        foreach (var extra in ours.Skip(1))
        {
            if (extra.PreviousNode is XText ws && string.IsNullOrWhiteSpace(ws.Value)) ws.Remove();
            extra.Remove();
        }
        var entry = ours.FirstOrDefault();
        bool added = entry is null;
        if (entry is null)
        {
            entry = new XElement("Launch.Addon");
            // After the last entry, before the line break that ends the document: one entry per indented line.
            if (doc.Root!.LastNode is XText closing && string.IsNullOrWhiteSpace(closing.Value))
                closing.AddBeforeSelf(new XText("\n  "), entry);
            else
                doc.Root.Add(new XText("\n  "), entry, new XText("\n"));
        }
        entry.ReplaceNodes(
            new XText("\n    "), new XElement("Name", LaunchName),
            new XText("\n    "), new XElement("Disabled", "False"),
            new XText("\n    "), new XElement("Path", exePath),
            new XText("\n    "), new XElement("CommandLine", FromSimSwitch),
            new XText("\n  "));
        return Write(doc);
    }

    /// <summary>The exe.xml text without our entry, or null when it had none (nothing to write).</summary>
    public static string? WithoutLaunch(string exeXml)
    {
        var doc = Parse(exeXml);
        var ours = OurEntries(doc);
        if (ours.Count == 0) return null;
        foreach (var e in ours)
        {
            if (e.PreviousNode is XText ws && string.IsNullOrWhiteSpace(ws.Value)) ws.Remove();   // and its line
            e.Remove();
        }
        return Write(doc);
    }

    private static XDocument Parse(string text)
    {
        var doc = XDocument.Parse(text, LoadOptions.PreserveWhitespace);
        if (doc.Root is null || doc.Root.Name != "SimBase.Document")
            throw new XmlException("not an exe.xml (no SimBase.Document)");
        return doc;
    }

    /// <summary>The document as text, with Windows line ends (XML parsing turns them into \n).</summary>
    private static string Write(XDocument doc)
    {
        var sb = new StringBuilder();
        if (doc.Declaration is { } d) sb.Append(d).Append('\n');
        sb.Append(doc.Root!.ToString(SaveOptions.DisableFormatting)).Append('\n');
        return sb.ToString().Replace("\r\n", "\n").Replace("\n", "\r\n");
    }

    /// <summary>The encoding an exe.xml file's declaration names (UTF-8 when it names none, or one we don't know).</summary>
    public static Encoding FileEncoding(string text)
    {
        var m = Regex.Match(text, @"^\s*<\?xml[^>]*encoding\s*=\s*[""']([^""']+)[""']");
        if (!m.Success) return new UTF8Encoding(false);
        try
        {
            var e = Encoding.GetEncoding(m.Groups[1].Value);
            return e is UTF8Encoding ? new UTF8Encoding(false) : e;
        }
        catch (ArgumentException) { return new UTF8Encoding(false); }
    }

    /// <summary>Reads an exe.xml file in the encoding it declares.</summary>
    public static string ReadExeXml(string path)
    {
        byte[] bytes = File.ReadAllBytes(path);
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        string head = Encoding.ASCII.GetString(bytes, 0, Math.Min(bytes.Length, 200));
        return FileEncoding(head).GetString(bytes);
    }

    /// <summary>Writes exe.xml in the encoding its text declares, keeping one backup of the file as it was before CLIKSTP first changed it.</summary>
    public static void WriteExeXml(string path, string text)
    {
        if (File.Exists(path))
        {
            string backup = path + ".clikstp-backup";
            if (!File.Exists(backup)) File.Copy(path, backup);
        }
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp = path + ".clikstp-tmp";
        File.WriteAllBytes(temp, FileEncoding(text).GetBytes(text));
        File.Move(temp, path, overwrite: true);
    }
}
