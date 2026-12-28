using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;

/// <summary>De app Bookmarks van een Nextcloud, met nummers als tekst zoals oudere versies.</summary>
sealed class FakeBookmarks : HttpMessageHandler
{
    public readonly List<(int Id, string Title, int Parent)> Folders = [];
    public readonly Dictionary<int, (string Url, string Title, int[] Folders)> Marks = new();
    public bool Locked, OtherLock;
    public int Writes, Unlocked;
    private int _next = 10;

    public int Folder(string title, int parent = -1) { Folders.Add((++_next, title, parent)); return _next; }
    public int Mark(string url, string title, params int[] folders) { Marks[++_next] = (url, title, folders.Length == 0 ? [-1] : folders); return _next; }
    private object Tree(int parent) => Folders.Where(f => f.Parent == parent).Select(f => new { id = f.Id.ToString(), title = f.Title, parent_folder = f.Parent.ToString(), children = Tree(f.Id) }).ToList();

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken stop)
    {
        HttpResponseMessage Json(object value, HttpStatusCode code = HttpStatusCode.OK) => new(code) { Content = new StringContent(JsonSerializer.Serialize(value)) };
        if (request.Headers.Authorization?.Parameter is null) return Json(new { status = "error" }, HttpStatusCode.Unauthorized);
        var path = request.RequestUri!.AbsolutePath.Split("/rest/v2/")[1].Split('/');
        var body = request.Content is null ? null : JsonNode.Parse(await request.Content.ReadAsStringAsync(stop));
        int[] Ids() => body!["folders"]!.AsArray().Select(n => (int)n!).ToArray();
        string Clean(string url) => new Uri(url).AbsoluteUri;
        switch (request.Method.Method, path[0])
        {
            case ("POST", "lock"): if (Locked || OtherLock) return Json(new { status = "error" }, HttpStatusCode.Locked); Locked = true; return Json(new { status = "success" });
            case ("DELETE", "lock"): Locked = false; Unlocked++; return Json(new { status = "success" });
            case ("GET", "folder"): return Json(new { status = "success", data = Tree(-1) });
            case ("GET", _): return Json(new { status = "success", data = Marks.Select(m => new { id = m.Key.ToString(), url = m.Value.Url, title = m.Value.Title, folders = m.Value.Folders.Select(f => f.ToString()) }) });
        }
        if (!Locked) return Json(new { status = "error" }, HttpStatusCode.Forbidden);
        Writes++;
        switch (request.Method.Method, path[0])
        {
            case ("POST", "folder"): return Json(new { status = "success", item = new { id = Folder((string)body!["title"]!, (int)body["parent_folder"]!) } });
            case ("POST", _): return Json(new { status = "success", item = new { id = Mark(Clean((string)body!["url"]!), (string)body["title"]!, Ids()) } });
            case ("PUT", _): Marks[int.Parse(path[1])] = (Clean((string)body!["url"]!), (string)body["title"]!, Ids()); return Json(new { status = "success" });
            default: Marks.Remove(int.Parse(path[1])); return Json(new { status = "success" });
        }
    }
}

/// <summary>Een klein stukje internet met pagina's die verhuisd of weg zijn.</summary>
sealed class SmallWeb : HttpMessageHandler
{
    public int Asked;
    public bool Home;
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken stop)
    {
        Asked++;
        if (request.RequestUri!.Host == "127.0.0.1") Home = true;
        HttpResponseMessage To(int code, string where) { var r = new HttpResponseMessage((HttpStatusCode)code); r.Headers.Location = new Uri(where, UriKind.RelativeOrAbsolute); return r; }
        return Task.FromResult(request.RequestUri!.ToString() switch
        {
            "https://goed.test/" or "http://192.168.1.1/" => new(HttpStatusCode.OK), "https://stout.test/" => To(302, "http://127.0.0.1/uit"), "https://weg.test/x" => new(HttpStatusCode.NotFound), "https://nee.test/" => new(HttpStatusCode.Forbidden),
            "http://oud.test/a" => To(301, "https://nieuw.test/b"), "https://nieuw.test/b" => new(HttpStatusCode.OK), "https://even.test/a" => To(302, "https://nieuw.test/b"),
            "https://voor.test/diep/blad" => To(301, "/"), "https://voor.test/" => new(HttpStatusCode.OK), "https://rond.test/" => To(302, "https://rond.test/"),
            "https://bestaatniet.test/" => throw new HttpRequestException(HttpRequestError.NameResolutionError), _ => new(HttpStatusCode.InternalServerError)
        });
    }
}
