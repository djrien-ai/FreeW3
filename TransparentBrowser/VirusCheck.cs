using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace TransparentBrowser;

public enum VirusResult { Clean, Found, Unknown }

/// <summary>Vraagt het aan de virusscanner van deze pc.</summary>
public static class VirusCheck
{
    public const long Most = 256L << 20;

    /// <summary>Via AMSI, rechtstreeks uit het geheugen: het bestand komt daarvoor niet leesbaar op schijf. Werkt met Defender en met andere scanners.</summary>
    public static async Task<VirusResult> MemoryAsync(Func<Stream> open, long size, string name)
    {
        if (size is 0 or > Most) return VirusResult.Unknown;
        return await Task.Run(() =>
        {
            var data = new byte[size];
            nint context = 0;
            try
            {
                using (var from = open()) from.ReadExactly(data);
                if (AmsiInitialize("FreeW3", out context) != 0) return VirusResult.Unknown;
                return AmsiScanBuffer(context, data, (uint)data.Length, name, 0, out int result) != 0 ? VirusResult.Unknown : Of(result);
            }
            catch (Exception ex) when (ex is IOException or DllNotFoundException or EntryPointNotFoundException) { return VirusResult.Unknown; }
            finally { if (context != 0) AmsiUninitialize(context); Array.Clear(data); }
        });
    }

    /// <summary>Vanaf 32768 is het malware; 16384 tot 20479 betekent dat een beheerder het verbiedt.</summary>
    public static VirusResult Of(int result) => result >= 32768 || result is >= 16384 and <= 20479 ? VirusResult.Found : VirusResult.Clean;

    /// <summary>Staat de bewaking van Defender uit, dan antwoordt AMSI niet. Zijn scanner zelf werkt dan nog wel, maar alleen op een bestand.</summary>
    public static async Task<(VirusResult Result, string Name)> FileAsync(string path, CancellationToken stop)
    {
        var program = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Windows Defender", "MpCmdRun.exe");
        if (!File.Exists(program)) return (VirusResult.Unknown, "");
        var start = new ProcessStartInfo(program) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
        foreach (var part in new[] { "-Scan", "-ScanType", "3", "-File", path, "-DisableRemediation" }) start.ArgumentList.Add(part);
        try
        {
            using var process = Process.Start(start)!;
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
            limit.CancelAfter(TimeSpan.FromMinutes(5));
            try
            {
                var text = await process.StandardOutput.ReadToEndAsync(limit.Token);
                await process.WaitForExitAsync(limit.Token);
                return process.ExitCode switch { 0 => (VirusResult.Clean, ""), 2 when text.Contains("found") => (VirusResult.Found, NameOf(text)), _ => (VirusResult.Unknown, "") };
            }
            catch (OperationCanceledException) { try { process.Kill(); } catch (InvalidOperationException) { } if (stop.IsCancellationRequested) throw; return (VirusResult.Unknown, ""); }
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { return (VirusResult.Unknown, ""); }
    }

    public static string NameOf(string report) => Regex.Match(report, @"Threat\s*:\s*(\S[^\r\n]*)") is { Success: true } m ? m.Groups[1].Value.Trim() : "";

    [DllImport("amsi.dll", CharSet = CharSet.Unicode)] private static extern int AmsiInitialize(string name, out nint context);
    [DllImport("amsi.dll")] private static extern void AmsiUninitialize(nint context);
    [DllImport("amsi.dll", CharSet = CharSet.Unicode)] private static extern int AmsiScanBuffer(nint context, byte[] buffer, uint length, string name, nint session, out int result);
}
