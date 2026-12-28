using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

/// <summary>De lijst en de taalbestanden van Mozilla, nagebootst.</summary>
sealed class LanguageServer : HttpMessageHandler
{
    public string New = "1.0";
    public bool Wrong;
    public int Fetched;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken stop)
    {
        var path = request.RequestUri!.AbsolutePath;
        byte[] data;
        if (path.EndsWith("/records"))
            data = JsonSerializer.SerializeToUtf8Bytes(new
            {
                data = new[] { ("nl", "en", New), ("en", "fr", "1.0") }.SelectMany(p => new[] { "model", "lex", "vocab" }.Select(kind =>
                {
                    var text = Encoding.UTF8.GetBytes($"{p.Item1}_{p.Item2} {kind} {p.Item3}");
                    return new { fromLang = p.Item1, toLang = p.Item2, fileType = kind, version = p.Item3, attachment = new { size = text.Length, hash = Wrong ? new string('0', 64) : Convert.ToHexString(SHA256.HashData(text)).ToLowerInvariant(), location = $"x/{p.Item1}_{p.Item2}/{kind}/{p.Item3}" } };
                }))
            });
        else { Fetched++; data = Encoding.UTF8.GetBytes(string.Join(' ', path.Split('/')[2..])); }
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(data) });
    }
}
