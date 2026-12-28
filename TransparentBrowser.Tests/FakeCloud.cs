using System.Net;
using System.Text;
using System.Text.Json;

/// <summary>Doet zich voor als Google, OneDrive of een WebDAV-server.</summary>
sealed class FakeCloud : HttpMessageHandler
{
    private readonly Dictionary<string, byte[]> _files = new();
    private string _name = "";
    private MemoryStream _part = new();
    public bool Leaked, Short;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken stop)
    {
        var url = request.RequestUri!;
        var path = Uri.UnescapeDataString(url.AbsolutePath);
        var body = request.Content is null ? [] : await request.Content.ReadAsByteArrayAsync(stop);
        if (url.Host.EndsWith("opslag.test") && request.Headers.Authorization is not null) Leaked = true;
        HttpResponseMessage Json(object value) => new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(value)) };
        HttpResponseMessage Plain(HttpStatusCode code) => new(code);
        void Store(string name, byte[] data) => _files[name] = Short ? data[..(data.Length / 2)] : data;
        if (path.EndsWith("/token")) return Json(new { access_token = "t", refresh_token = "nieuw", expires_in = 3600 });
        if (url.Host == "opslag.test")
        {
            if (request.Method == HttpMethod.Get) return new(HttpStatusCode.OK) { Content = new ByteArrayContent(_files[path.TrimStart('/')]) };
            var range = request.Content!.Headers.ContentRange!;
            if (range.From != _part.Length) return Plain(HttpStatusCode.BadRequest);
            _part.Write(body);
            if (_part.Length < range.Length) return Plain((HttpStatusCode)308);
            Store(_name, _part.ToArray()); _part = new();
            return Plain(HttpStatusCode.Created);
        }
        if (url.Host == "dav.test")
        {
            var name = path[(path.LastIndexOf('/') + 1)..];
            switch (request.Method.Method)
            {
                case "PUT": Store(name, body); return Plain(HttpStatusCode.Created);
                case "MOVE": var to = Uri.UnescapeDataString(new Uri(request.Headers.GetValues("Destination").Single()).AbsolutePath); _files[to[(to.LastIndexOf('/') + 1)..]] = _files[name]; _files.Remove(name); return Plain(HttpStatusCode.Created);
                case "DELETE": _files.Remove(name); return Plain(HttpStatusCode.NoContent);
                case "GET": return new(HttpStatusCode.OK) { Content = new ByteArrayContent(_files[name]) };
                case "PROPFIND":
                    var rows = string.Concat(_files.Select(f => $"<d:response><d:href>/map/FreeW3%20backups/{Uri.EscapeDataString(f.Key)}</d:href><d:propstat><d:prop><d:getcontentlength>{f.Value.Length}</d:getcontentlength><d:getlastmodified>Mon, 28 Dec 2026 10:00:00 GMT</d:getlastmodified></d:prop></d:propstat></d:response>"));
                    return new((HttpStatusCode)207) { Content = new StringContent($"<?xml version=\"1.0\"?><d:multistatus xmlns:d=\"DAV:\"><d:response><d:href>/map/FreeW3%20backups/</d:href><d:propstat><d:prop/></d:propstat></d:response>{rows}</d:multistatus>", Encoding.UTF8, "application/xml") };
            }
        }
        if (path.EndsWith("createUploadSession")) { _name = path.Split(':')[1].TrimStart('/'); return Json(new { uploadUrl = "https://opslag.test/zet" }); }
        if (path.StartsWith("/upload/")) { _name = JsonDocument.Parse(body).RootElement.GetProperty("name").GetString()!; var begin = Plain(HttpStatusCode.OK); begin.Headers.Location = new("https://opslag.test/zet"); return begin; }
        if (path.EndsWith("/content")) { var go = Plain(HttpStatusCode.Redirect); go.Headers.Location = new("https://opslag.test/" + Uri.EscapeDataString(path.Split('/')[^2])); return go; }
        if (request.Method == HttpMethod.Delete) { _files.Remove(path[(path.LastIndexOf('/') + 1)..]); return Plain(HttpStatusCode.NoContent); }
        if (url.Query.Contains("alt=media")) return new(HttpStatusCode.OK) { Content = new ByteArrayContent(_files[path[(path.LastIndexOf('/') + 1)..]]) };
        if (path.EndsWith("/files")) return Json(new { files = _files.Select(f => new { id = f.Key, name = f.Key, size = f.Value.Length.ToString(), modifiedTime = "2026-12-28T10:00:00Z" }) });
        if (path.EndsWith("/children")) return Json(new { value = _files.Select(f => new { id = f.Key, name = f.Key, size = f.Value.Length, lastModifiedDateTime = "2026-12-28T10:00:00Z" }) });
        return Plain(HttpStatusCode.NotFound);
    }
}
