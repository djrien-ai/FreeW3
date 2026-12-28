using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace TransparentBrowser;

public sealed record KeptTab(string Url, string Title, bool Private = false);

/// <summary>De tabbladen die open waren, met welk vooraan stond.</summary>
public sealed record KeptTabs(List<KeptTab> Tabs, int Active)
{
    public const int Most = 200;

    public static KeptTabs? Read(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            var kept = JsonSerializer.Deserialize<KeptTabs>(Secrets.Unprotect(File.ReadAllBytes(path)));
            var tabs = kept?.Tabs?.Where(t => t is { Url: not null, Title: not null } && Uri.TryCreate(t.Url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https").Take(Most).ToList();
            return tabs is { Count: > 0 } ? new(tabs, Math.Clamp(kept!.Active, 0, tabs.Count - 1)) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or JsonException) { return null; }
    }

    public void Write(string path) => Secrets.Write(path, Secrets.Protect(JsonSerializer.SerializeToUtf8Bytes(this)));
}
