using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;

namespace TransparentBrowser;

public enum OnlineKind { DeepL, LibreTranslate }

/// <summary>Een vertaaldienst op het internet. Staat uit tot je er zelf een instelt; de sleutel staat achter het slot.</summary>
public sealed record OnlineTranslator(OnlineKind Kind, string Key, string Address)
{
    public string Name => Kind == OnlineKind.DeepL ? "DeepL" : $"LibreTranslate on {new Uri(Address).Host}";

    /// <summary>De gratis sleutels van DeepL eindigen op :fx en horen bij een ander adres.</summary>
    private string Target => Kind == OnlineKind.DeepL ? $"https://api{(Key.EndsWith(":fx") ? "-free" : "")}.deepl.com/v2/translate" : Address.TrimEnd('/') + "/translate";

    /// <summary>Null als het goed is. Zonder https mag alleen een server op je eigen net.</summary>
    public static string? Problem(OnlineKind kind, string key, string address)
    {
        if (key.Any(c => c is < '!' or > '~')) return "The key contains characters that do not belong in it.";
        if (kind == OnlineKind.DeepL) return key.Length < 20 ? "Enter the API key of your DeepL account." : null;
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http") || uri.UserInfo.Length > 0 || uri.Query.Length > 0) return "Enter the full address of the server, for example https://translate.example.com.";
        return uri.Scheme == "http" && !uri.IsLoopback && !(IPAddress.TryParse(uri.Host, out var ip) && Local(ip)) ? "Without https anyone along the way can read the pages. Use an https address." : null;
    }

    private static bool Local(IPAddress ip) => ip.GetAddressBytes() is [10, ..] or [192, 168, ..] or [172, >= 16 and <= 31, ..];

    public HttpRequestMessage Ask(string from, string to, IReadOnlyList<string> texts)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, Target);
        if (Kind == OnlineKind.DeepL)
        {
            request.Headers.TryAddWithoutValidation("Authorization", $"DeepL-Auth-Key {Key}");
            request.Content = JsonContent.Create(new { text = texts, source_lang = Code(from, false), target_lang = Code(to, true), tag_handling = "html" });
        }
        else request.Content = JsonContent.Create(new { q = texts, source = Code(from, false), target = Code(to, false), format = "html", api_key = Key });
        return request;
    }

    private string Code(string code, bool target) => Kind == OnlineKind.LibreTranslate ? code
        : code switch { "zh-Hans" => target ? "ZH-HANS" : "ZH", "zh-Hant" => target ? "ZH-HANT" : "ZH", "en" when target => "EN-GB", "pt" when target => "PT-PT", _ => code.ToUpperInvariant() };

    public async Task<string[]> TranslateAsync(HttpClient http, string from, string to, IReadOnlyList<string> texts, CancellationToken stop)
    {
        using var request = Ask(from, to, texts);
        using var response = await http.SendAsync(request, stop);
        var text = await response.Content.ReadAsStringAsync(stop);
        if (!response.IsSuccessStatusCode) throw new IOException((int)response.StatusCode switch
        {
            401 or 403 => $"{Name} does not accept the key.", 429 => $"{Name} is receiving too many requests. Try again later.", 456 => "The free amount of your DeepL account is used up.",
            var code => $"{Name} responds with error {code}."
        });
        return Read(text, texts.Count);
    }

    public string[] Read(string text, int count)
    {
        using var json = JsonDocument.Parse(text);
        var list = Kind == OnlineKind.DeepL ? json.RootElement.GetProperty("translations").EnumerateArray().Select(t => t.GetProperty("text").GetString() ?? "").ToArray()
            : json.RootElement.GetProperty("translatedText") is { ValueKind: JsonValueKind.Array } many ? many.EnumerateArray().Select(t => t.GetString() ?? "").ToArray() : [json.RootElement.GetProperty("translatedText").GetString() ?? ""];
        return list.Length == count ? list : throw new InvalidDataException($"{Name} gave an incomplete answer.");
    }

    public static OnlineTranslator? Load(string path) => Secrets.Vault is null ? null : Secrets.Load<OnlineTranslator>(path, out _);
    public void Save(string path) => Secrets.Write(path, Secrets.Protect(JsonSerializer.SerializeToUtf8Bytes(this)));
}
