using System.IO;
using System.Net.Http;
using System.Security.Cryptography;

namespace TransparentBrowser;

/// <summary>LibreOffice als WebAssembly: Office-bestanden bewerken in een tabblad, zonder leesbare kopie op schijf.</summary>
public sealed class OfficeTab(string root) : Component(root)
{
    private const string Site = "https://cdn.zetaoffice.net/zetaoffice_latest/", Known = "24.2.8";

    // De maker geeft geen controlesommen. Daarom kent FreeW3 zelf de inhoud die wij getest hebben; iets anders komt er niet in.
    private static readonly (string Name, long Size, string Sha256)[] Parts =
    [
        ("soffice.js", 858_124, "5143E5354F470B87F86BA272BCFEF857BD13E6F07B59666E48A7CCB89643CD77"),
        ("soffice.data.js.metadata", 215_180, "5D9D909D0B9B38443C0F19704032D0FC12D654F6C9C24C2C3B237739C4848AE3"),
        ("soffice.data", 99_520_604, "3DAB0A5448E599DCCC1B1E69F4F86EA9EB30777C3F1ED7B9C386A5F4163E361C"),
        ("soffice.wasm", 161_667_499, "9EBD9A487E849A24B9C69F843EBDB451709C27B7722C010E36846433474A5BD4")
    ];

    public override string Name => "ZetaOffice";
    public override string Text => "Open and edit Word, Excel, PowerPoint and OpenDocument files in a tab. The document stays in memory; no readable copy is written to disk. Based on LibreOffice.";
    public override string Size => "about 55 MB to download, 260 MB on disk";
    public override string Publisher => "allotropia";
    public override string? Program => Parts.All(p => File.Exists(Path.Combine(Folder, p.Name))) ? Folder : null;

    /// <summary>Alleen deze vier namen, nooit iets anders uit de map.</summary>
    public string? Find(string name) => Parts.Any(p => p.Name == name) && File.Exists(Path.Combine(Folder, name)) ? Path.Combine(Folder, name) : null;

    protected override Task<(string Version, string Url, string Sha256)> LatestAsync(HttpClient http, CancellationToken stop) => Task.FromResult((Known, "", ""));
    protected override Task UnpackAsync(string package, string folder, CancellationToken stop) => Task.CompletedTask;

    protected override async Task<string> FillAsync(HttpClient http, string work, string folder, IProgress<(string Text, double Part)> progress, CancellationToken stop)
    {
        long all = Parts.Sum(p => p.Size), done = 0;
        foreach (var part in Parts)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, Site + part.Name);
            request.Headers.AcceptEncoding.ParseAdd("br");
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, stop);
            response.EnsureSuccessStatusCode();
            await using var raw = await response.Content.ReadAsStreamAsync(stop);
            await using var from = response.Content.Headers.ContentEncoding.Contains("br") ? new System.IO.Compression.BrotliStream(raw, System.IO.Compression.CompressionMode.Decompress) : raw;
            await using var to = File.Create(Path.Combine(folder, part.Name));
            using var sum = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buffer = new byte[1 << 17];
            long size = 0;
            for (int read; (read = await from.ReadAsync(buffer, stop)) > 0;)
            {
                if ((size += read) > part.Size) break; // Meer dan verwacht: niet verder uitpakken.
                sum.AppendData(buffer, 0, read);
                await to.WriteAsync(buffer.AsMemory(0, read), stop);
                if ((size >> 21) != ((size - read) >> 21)) progress.Report(($"Downloading ZetaOffice {Known}: {(done + size) * 100 / all}%", (double)(done + size) / all));
            }
            if (size != part.Size || Convert.ToHexString(sum.GetHashAndReset()) != part.Sha256) throw new InvalidDataException("The maker offers a version that this FreeW3 does not know yet. Update FreeW3 first.");
            done += size;
        }
        return Known;
    }
}
