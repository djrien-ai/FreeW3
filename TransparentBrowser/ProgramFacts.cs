using System.IO;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace TransparentBrowser;

/// <param name="Warn">Iets om op te letten. Geen bewijs dat het fout is.</param>
public sealed record Fact(string Name, string Text, bool Warn = false);

/// <summary>Bekijkt een programma of installatiepakket zonder het te starten.</summary>
public static class ProgramFacts
{
    public static List<Fact> Read(string path) => Path.GetExtension(path).Equals(".msi", StringComparison.OrdinalIgnoreCase) ? ReadMsi(path) : ReadExe(path);

    // ---- exe ----

    public static List<Fact> ReadExe(string path)
    {
        var facts = new List<Fact>();
        using var file = File.OpenRead(path);
        try
        {
            using var pe = new PEReader(file, PEStreamOptions.LeaveOpen);
            var headers = pe.PEHeaders;
            facts.Add(new("Built for", headers.CoffHeader.Machine switch { Machine.Amd64 => "64-bit Windows", Machine.I386 => "32-bit Windows", Machine.Arm64 => "Windows on ARM", var other => other.ToString() }));
            var names = headers.SectionHeaders.Select(s => s.Name).ToList();
            var head = Look(file, (int)Math.Min(file.Length, 4 << 20));
            var kind = names.Contains(".wixburn") ? "WiX installer that carries other packages" : head.Contains("Inno Setup Setup Data") || head.Contains("Inno Setup") ? "Inno Setup installer" : head.Contains("NullsoftInst") || head.Contains("Nullsoft.NSIS") ? "NSIS installer"
                : head.Contains("InstallShield") ? "InstallShield installer" : head.Contains("Squirrel") ? "Squirrel installer" : head.Contains("7-Zip") || head.Contains("7zS.sfx") ? "Self-extracting 7-Zip archive" : headers.CorHeader is not null ? ".NET program" : "Ordinary program";
            facts.Add(new("Kind", kind));
            if (names.Any(n => Regex.IsMatch(n, "^(UPX|\\.?(aspack|vmp|themida|enigma|petite|mpress))", RegexOptions.IgnoreCase))) facts.Add(new("Packed", "The code is packed, so a scanner sees less of it. Games and small tools do this too.", true));
            var level = Regex.Match(head.Length > 0 ? All(file) : "", "requestedExecutionLevel[^>]*level\\s*=\\s*[\"'](\\w+)[\"']");
            facts.Add(new("Rights", level.Success && level.Groups[1].Value == "requireAdministrator" ? "Asks for administrator rights: it can then change everything on this PC" : level.Success && level.Groups[1].Value == "highestAvailable" ? "Takes as many rights as you have" : "Asks for no extra rights by itself",
                level.Success && level.Groups[1].Value != "asInvoker"));
        }
        catch (BadImageFormatException) { facts.Add(new("Kind", "This is not a Windows program, although its name says so", true)); }
        var info = System.Diagnostics.FileVersionInfo.GetVersionInfo(path);
        var says = string.Join(", ", new[] { info.ProductName, info.ProductVersion, info.CompanyName }.Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => t!.Trim()));
        facts.Add(new("Says it is", says.Length > 0 ? $"{says}. Anyone can write this; only the signature proves it" : "Nothing: no name or maker inside", says.Length == 0));
        return facts;
    }

    private static string Look(Stream file, int most) { file.Position = 0; var data = new byte[most]; int got = file.ReadAtLeast(data, most, false); return Encoding.Latin1.GetString(data, 0, got); }

    /// <summary>De vraag om rechten staat leesbaar in het bestand, vaak achteraan. Zoekt in stukken met overlap.</summary>
    private static string All(Stream file)
    {
        file.Position = 0;
        var data = new byte[1 << 20];
        var last = "";
        for (int read; (read = file.Read(data)) > 0;)
        {
            var text = last + Encoding.Latin1.GetString(data, 0, read);
            int at = text.IndexOf("requestedExecutionLevel", StringComparison.Ordinal);
            if (at >= 0 && at + 200 < text.Length) return text.Substring(at, 200);
            last = text[^Math.Min(text.Length, 400)..];
        }
        return last;
    }

    // ---- msi ----

    /// <summary>Een msi is een databank. We lezen wat erin staat; er wordt niets uitgevoerd.</summary>
    public static List<Fact> ReadMsi(string path)
    {
        if (MsiOpenDatabase(path, 0, out uint database) != 0) return [new("Kind", "This is not a valid installation package, although its name says so", true)];
        try
        {
            string Property(string name) => Rows(database, $"SELECT `Value` FROM `Property` WHERE `Property`='{name}'", 1).FirstOrDefault()?[0] ?? "";
            var facts = new List<Fact> { new("Kind", "Windows Installer package"), new("Says it is", $"{Property("ProductName")}, {Property("ProductVersion")}, {Property("Manufacturer")}. Anyone can write this; only the signature proves it") };
            facts.Add(new("Rights", Property("ALLUSERS") is "1" ? "Installs for everyone on this PC, with administrator rights" : "Installs for you, or for everyone if you choose that"));
            facts.Add(new("Files", $"{Rows(database, "SELECT `File` FROM `File`", 1).Count} files"));
            var services = Rows(database, "SELECT `Name`, `DisplayName` FROM `ServiceInstall`", 2);
            if (services.Count > 0) facts.Add(new("Services", $"Adds programs that run in the background: {Some(services.Select(s => s[1].Length > 0 ? s[1] : s[0]))}", true));
            var start = Rows(database, "SELECT `Key`, `Name`, `Value` FROM `Registry`", 3).Where(r => Regex.IsMatch(r[0], @"\\CurrentVersion\\Run(Once)?$", RegexOptions.IgnoreCase)).Select(r => r[1]).ToList();
            if (start.Count > 0) facts.Add(new("Starts with Windows", Some(start), true));
            // Type 1 tot 7 in de laagste drie bits: dll, exe, tekst, script. 3072: met volledige rechten.
            var actions = Rows(database, "SELECT `Action`, `Type` FROM `CustomAction`", 2).Select(r => (Name: r[0], Type: int.TryParse(r[1], out int t) ? t : 0)).Where(a => (a.Type & 7) is 1 or 2 or 5 or 6).ToList();
            var known = actions.Count(a => Regex.IsMatch(a.Name, "^(Wix|WixUI|Wix4|Wix5|SchedXml|Sched|Exec|Rollback|Set|Config)", RegexOptions.IgnoreCase));
            facts.Add(new("Own code", actions.Count == 0 ? "None: it only copies files and settings" : $"Runs {actions.Count} steps of its own while installing, {actions.Count(a => (a.Type & 3072) == 3072)} of them with full rights{(known > 0 ? $"; {known} look like ordinary installer tools" : "")}", actions.Count > known));
            return facts;
        }
        finally { MsiCloseHandle(database); }
    }

    private static string Some(IEnumerable<string> names) { var list = names.Distinct().ToList(); return string.Join(", ", list.Take(6)) + (list.Count > 6 ? $" and {list.Count - 6} more" : ""); }

    /// <summary>Bestaat de tabel niet, dan is er gewoon niets.</summary>
    private static List<string[]> Rows(uint database, string sql, int columns)
    {
        var rows = new List<string[]>();
        if (MsiDatabaseOpenView(database, sql, out uint view) != 0) return rows;
        try
        {
            if (MsiViewExecute(view, 0) != 0) return rows;
            while (rows.Count < 200_000 && MsiViewFetch(view, out uint record) == 0)
                try
                {
                    var row = new string[columns];
                    for (uint i = 0; i < columns; i++)
                    {
                        uint size = 1024;
                        var text = new StringBuilder((int)size);
                        if (MsiRecordGetString(record, i + 1, text, ref size) == 234) { text = new StringBuilder((int)++size); MsiRecordGetString(record, i + 1, text, ref size); }
                        row[i] = text.ToString();
                    }
                    rows.Add(row);
                }
                finally { MsiCloseHandle(record); }
            return rows;
        }
        finally { MsiCloseHandle(view); }
    }

    [DllImport("msi.dll", CharSet = CharSet.Unicode, EntryPoint = "MsiOpenDatabaseW")] private static extern uint MsiOpenDatabase(string path, nint readOnly, out uint database);
    [DllImport("msi.dll", CharSet = CharSet.Unicode, EntryPoint = "MsiDatabaseOpenViewW")] private static extern uint MsiDatabaseOpenView(uint database, string sql, out uint view);
    [DllImport("msi.dll")] private static extern uint MsiViewExecute(uint view, uint record);
    [DllImport("msi.dll")] private static extern uint MsiViewFetch(uint view, out uint record);
    [DllImport("msi.dll", CharSet = CharSet.Unicode, EntryPoint = "MsiRecordGetStringW")] private static extern uint MsiRecordGetString(uint record, uint field, StringBuilder text, ref uint size);
    [DllImport("msi.dll")] private static extern uint MsiCloseHandle(uint handle);
}
