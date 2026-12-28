using System.IO;

namespace TransparentBrowser;

// Programma's nakijken voor je ze vertrouwt. FreeW3 start ze nooit gewoon; alleen in een afzondering, als jij erom vraagt.
public partial class MainWindow
{
    private Isolation? _isolation;
    private Isolation Isolated => _isolation ??= new Isolation(DataFolder);
    private const string CheckPrefix = "FreeW3-check-";

    private static bool Checkable(string name) => Path.GetExtension(name).ToLowerInvariant() is ".exe" or ".msi";

    private async Task CheckProgramAsync(StoredFile file)
    {
        if (AllTabs.FirstOrDefault(t => t.Inner is CheckPage p && p.File == file) is { } open) { await ShowTabAsync(open); return; }
        // Eén afzondering, dus ook één programma tegelijk.
        if (AllTabs.FirstOrDefault(t => t.Inner is CheckPage { Running: true }) is { } busy) { await ShowTabAsync(busy); StatusText.Text = "Finish this check first."; return; }
        await OpenInnerAsync(new CheckPage(new(Files, file, Isolated, DataFolder, () => CopyForCheckAsync(file), url => _ = OpenTabAsync(url), () => ExportAsync([file]), () => _ = OpenComponentsAsync())), $"Check {file.Name}");
        StatusText.Text = $"{file.Name} was not started.";
    }

    /// <summary>In de tijdelijke map van Windows: bij de map van FreeW3 mag het programma in de afzondering net niet.</summary>
    private async Task<string> CopyForCheckAsync(StoredFile file)
    {
        var folder = Path.Combine(Path.GetTempPath(), CheckPrefix + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, file.Name);
        await Files.ExportAsync(file, path);
        return path;
    }

    private static void EmptyCheckFolders()
    {
        try { foreach (var folder in Directory.GetDirectories(Path.GetTempPath(), CheckPrefix + "*")) Directory.Delete(folder, true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private Task CloseChecksAsync() => Task.WhenAny(Task.WhenAll(AllTabs.Select(t => t.Inner).OfType<CheckPage>().Select(p => p.CloseAsync())), Task.Delay(TimeSpan.FromSeconds(25)));

    /// <summary>Na een download: vraagt de virusscanner van de pc om mee te kijken, zonder het bestand leesbaar op schijf te zetten.</summary>
    private async Task ScanDownloadAsync(StoredFile file)
    {
        if (file.Size > 64L << 20 || FileKinds.Of(file.Name) is FileKind.Media or FileKind.Image) return;
        if (await VirusCheck.MemoryAsync(() => Files.Open(file), file.Size, file.Name) != VirusResult.Found) return;
        StatusText.Text = $"Warning: the virus scanner of this PC says {file.Name} is infected.";
        ShowDownloadMessage($"The virus scanner of this PC says {file.Name} is infected. It is locked away in FreeW3 and cannot do anything there. Remove it in Files.", null);
        Log.Warn(Log.Problem, "The virus scanner reported a downloaded file.");
    }
}
