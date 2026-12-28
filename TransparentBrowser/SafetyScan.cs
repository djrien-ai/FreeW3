using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.RegularExpressions;

namespace TransparentBrowser;

public enum ScanOutcome { Clean, Found, Unknown }

/// <summary>Een verse Microsoft Safety Scanner: opgehaald bij Microsoft, handtekening nagekeken, en na afloop weer weg.</summary>
public static class SafetyScan
{
    public const string Source = "https://go.microsoft.com/fwlink/?LinkId=212732"; // De 64-bitsversie.
    private static string Report => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "debug", "msert.log");

    /// <summary>Alleen Microsoft zelf, en alleen over https.</summary>
    public static bool Trusted(Uri url) => url.Scheme == "https" && (url.Host.EndsWith(".microsoft.com", StringComparison.OrdinalIgnoreCase) || url.Host.EndsWith(".windowsupdate.com", StringComparison.OrdinalIgnoreCase));

    public static async Task<(ScanOutcome Outcome, string Text)> RunAsync(HttpClient http, string root, Action<string> progress, CancellationToken stop)
    {
        var work = Path.Combine(root, "onderdelen", $"scan-{Guid.NewGuid():N}");
        Directory.CreateDirectory(work);
        try
        {
            var file = Path.Combine(work, "MSERT.exe");
            await DownloadAsync(http, file, progress, stop);
            progress("Checking the signature of Microsoft…");
            // Open houden zonder schrijfrechten te delen: zo kan niemand het bestand na de controle nog verwisselen.
            await using var guard = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (!await Task.Run(() => EngineUpdater.IsSignedByMicrosoft(file), stop)) throw new InvalidDataException("The scanner does not have a valid signature from Microsoft. It was not started.");
            var began = DateTime.Now;
            // /Q: zonder eigen venster. /N: alleen kijken, niets verwijderen.
            using var process = Process.Start(new ProcessStartInfo(file, "/Q /N") { UseShellExecute = true, Verb = "runas" }) ?? throw new InvalidOperationException("The scanner did not start.");
            var clock = Stopwatch.StartNew();
            while (!process.HasExited)
            {
                progress($"Scanning. This often takes 10 to 30 minutes; you can keep using FreeW3. {clock.Elapsed:h\\:mm\\:ss}");
                await Task.Delay(1000, stop); // De scanner draait met meer rechten: stoppen kan alleen in Windows zelf.
            }
            return Read(File.Exists(Report) ? await File.ReadAllTextAsync(Report, stop) : "", began);
        }
        finally { try { Directory.Delete(work, true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } }
    }

    /// <summary>Het verslag groeit aan; alleen het laatste deel, van na het begin van deze scan, telt.</summary>
    public static (ScanOutcome, string) Read(string report, DateTime began)
    {
        int at = report.LastIndexOf("Microsoft Safety Scanner v", StringComparison.OrdinalIgnoreCase);
        var last = at < 0 ? "" : report[at..];
        var started = Regex.Match(last, @"Started On\s+(.+)", RegexOptions.IgnoreCase);
        if (!started.Success || !DateTime.TryParse(Regex.Replace(started.Groups[1].Value.Trim(), @"\s+", " "), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AllowWhiteSpaces, out var when)
            && !DateTime.TryParseExact(Regex.Replace(started.Groups[1].Value.Trim(), @"\s+", " "), "ddd MMM d HH:mm:ss yyyy", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out when)
            || when < began.AddMinutes(-2)) return (ScanOutcome.Unknown, "The scanner left no report. Run it again, or use the scan outside Windows.");
        if (Regex.IsMatch(last, "No infection found", RegexOptions.IgnoreCase)) return (ScanOutcome.Clean, "Nothing found. That is a good sign, not a guarantee.");
        var names = Regex.Matches(last, @"^\s*(?:Threat detected|Found)\s*:?\s*(.+?)(?:,|$)", RegexOptions.Multiline | RegexOptions.IgnoreCase).Select(m => m.Groups[1].Value.Trim()).Where(n => n.Length > 0).Distinct().Take(8).ToList();
        return names.Count > 0 ? (ScanOutcome.Found, $"Found: {string.Join(", ", names)}.") : (ScanOutcome.Unknown, "The scanner did not finish. Run it again, or use the scan outside Windows.");
    }

    private static async Task DownloadAsync(HttpClient http, string file, Action<string> progress, CancellationToken stop)
    {
        var url = new Uri(Source);
        HttpResponseMessage response;
        for (int step = 0; ; step++)
        {
            if (!Trusted(url)) throw new InvalidDataException("The download leads somewhere other than Microsoft.");
            response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, stop);
            if ((int)response.StatusCode is < 300 or >= 400 || response.Headers.Location is not { } next || step == 6) break;
            response.Dispose();
            url = new Uri(url, next);
        }
        using (response)
        {
            response.EnsureSuccessStatusCode();
            if (!Trusted(response.RequestMessage!.RequestUri!)) throw new InvalidDataException("The download leads somewhere other than Microsoft.");
            long total = response.Content.Headers.ContentLength ?? 0, done = 0;
            await using var from = await response.Content.ReadAsStreamAsync(stop);
            await using var to = File.Create(file);
            var buffer = new byte[1 << 17];
            for (int read; (read = await from.ReadAsync(buffer, stop)) > 0;)
            {
                await to.WriteAsync(buffer.AsMemory(0, read), stop);
                if (((done += read) >> 21) != ((done - read) >> 21)) progress($"Downloading a fresh scanner from Microsoft: {done >> 20} of {(total > 0 ? total >> 20 : "?")} MB");
            }
        }
    }

    /// <summary>Herstart de pc in de herstelomgeving; Defender scant daar terwijl Windows zelf niet draait.</summary>
    public static void StartOffline() => Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"), "-NoProfile -Command Start-MpWDOScan") { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden })?.Dispose();
}
