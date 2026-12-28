using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TransparentBrowser;

/// <summary>De echte Tor Browser, ongewijzigd en in een eigen venster. Alleen zo zie je eruit als elke andere gebruiker ervan.</summary>
public sealed class TorSuite(string root) : Component(root)
{
    private const string Feed = "https://aus1.torproject.org/torbrowser/update_3/release/download-windows-x86_64.json";
    private const string Site = "https://dist.torproject.org/torbrowser/";

    public override string Name => "Tor Browser";
    public override string Text => "Hides who you are from websites, and which websites you visit from your provider. Opens in its own window, next to FreeW3.";
    public override string Size => "about 110 MB to download, 300 MB on disk";
    public override string Publisher => "The Tor Project";
    public override string? Program => File.Exists(Browser) ? Browser : null;
    public override bool UpdatesItself => true; // Opnieuw toevoegen zou je bladwijzers in Tor Browser wissen.
    private string Browser => Path.Combine(Folder, "Browser", "firefox.exe");

    /// <summary>Alleen een adres bij het Tor Project zelf, en precies de versie die erbij staat.</summary>
    public static (string Version, string Url)? Newest(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var (version, url) = (document.RootElement.GetProperty("version").GetString() ?? "", document.RootElement.GetProperty("binary").GetString() ?? "");
            return Regex.IsMatch(version, @"^\d+(\.\d+)+$") && url == $"{Site}{version}/tor-browser-windows-x86_64-portable-{version}.exe" ? (version, url) : null;
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException) { return null; }
    }

    public static string? SumOf(string list, string file) =>
        list.Split('\n').Select(l => Regex.Match(l.Trim(), @"^([0-9a-fA-F]{64})\s+\*?(\S+)$")).FirstOrDefault(m => m.Success && m.Groups[2].Value == file)?.Groups[1].Value;

    protected override async Task<(string Version, string Url, string Sha256)> LatestAsync(HttpClient http, CancellationToken stop)
    {
        var (version, url) = Newest(await TextAsync(http, Feed, stop)) ?? throw new InvalidDataException("The Tor Project did not provide a version.");
        return (version, url, SumOf(await TextAsync(http, $"{Site}{version}/sha256sums-signed-build.txt", stop), Path.GetFileName(url)) ?? throw new InvalidDataException("The Tor Browser checksum is missing."));
    }

    protected override Task CheckAsync(string package) => EngineUpdater.SignerOf(package) is { } signer && signer.Contains("Tor Project", StringComparison.OrdinalIgnoreCase)
        ? Task.CompletedTask : throw new InvalidDataException($"The package has no valid signature from {Publisher}.");

    /// <summary>Het pakket is een installatieprogramma dat enkel uitpakt: geen beheerdersrechten en geen register.</summary>
    protected override async Task UnpackAsync(string package, string folder, CancellationToken stop)
    {
        // Voor /D gelden geen aanhalingstekens, ook niet met spaties; het moet het laatste zijn.
        await RunAsync(package, $"/S /D={folder}", TimeSpan.FromMinutes(10), stop);
        foreach (var shortcut in Directory.EnumerateFiles(folder, "*.lnk")) File.Delete(shortcut); // Die wijst nog naar de tijdelijke map.
    }

    public bool Running
    {
        get
        {
            foreach (var process in Process.GetProcessesByName("firefox"))
                using (process)
                    try { if (string.Equals(process.MainModule?.FileName, Browser, StringComparison.OrdinalIgnoreCase)) return true; }
                    catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { }
            return false;
        }
    }

    public void Start(string? url)
    {
        var start = new ProcessStartInfo(Program ?? throw new FileNotFoundException("Tor Browser has not been added yet.")) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(Browser)! };
        if (url is not null) start.ArgumentList.Add(url);
        Process.Start(start)?.Dispose();
    }
}
