using Microsoft.Web.WebView2.Core;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;

namespace TransparentBrowser;

// Downloads gaan rechtstreeks versleuteld naar Files. Zonder dit schrijft de browsermotor eerst een leesbaar bestand.
public partial class MainWindow
{
    private async Task CatchDownloadsAsync(BrowserTab tab, CoreWebView2 core)
    {
        core.GetDevToolsProtocolEventReceiver("Fetch.requestPaused").DevToolsProtocolEventReceived += (_, args) => OnPaused(tab, core, args.ParameterObjectAsJson);
        await core.CallDevToolsProtocolMethodAsync("Fetch.enable", """{"patterns":[{"urlPattern":"*","resourceType":"Document","requestStage":"Response"}]}""");
    }

    private async void OnPaused(BrowserTab tab, CoreWebView2 core, string json)
    {
        string id = "";
        bool ours = false;
        try
        {
            using var data = JsonDocument.Parse(json);
            var root = data.RootElement;
            id = root.GetProperty("requestId").GetString()!;
            if (_settings.Container && !tab.ForTool && root.TryGetProperty("responseStatusCode", out var status) && root.TryGetProperty("responseHeaders", out var list))
            {
                var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var header in list.EnumerateArray()) headers[header.GetProperty("name").GetString()!] = header.GetProperty("value").GetString()!;
                var request = root.GetProperty("request");
                var answer = new DownloadAnswer(request.GetProperty("url").GetString()!, request.GetProperty("method").GetString()!, status.GetInt32(), headers);
                if (answer.IsDownload && tab.LeaveDownload != answer.Url)
                {
                    if (answer.Length <= DownloadAnswer.Small) { ours = true; await TakeFromTabAsync(tab, core, id, answer); return; }
                    if (answer.Repeatable)
                    {
                        var asked = request.GetProperty("headers").EnumerateObject().ToDictionary(h => h.Name, h => h.Value.GetString() ?? "");
                        ours = true;
                        await FailAsync(core, id);
                        await FetchApartAsync(tab, core, answer, asked);
                        return;
                    }
                }
                if (answer.IsDownload) tab.LeaveDownload = "";
            }
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or COMException) { if (ours) return; }
        if (id.Length > 0) try { await core.CallDevToolsProtocolMethodAsync("Fetch.continueRequest", JsonSerializer.Serialize(new { requestId = id })); } catch (Exception ex) when (ex is InvalidOperationException or COMException) { } // De pagina is al weg.
    }

    private static async Task FailAsync(CoreWebView2 core, string id)
    {
        try { await core.CallDevToolsProtocolMethodAsync("Fetch.failRequest", JsonSerializer.Serialize(new { requestId = id, errorReason = "Aborted" })); }
        catch (Exception ex) when (ex is InvalidOperationException or COMException) { }
    }

    /// <summary>Kleinere bestanden: het antwoord zelf lezen, dus ook als je het maar één keer mag ophalen.</summary>
    private async Task TakeFromTabAsync(BrowserTab tab, CoreWebView2 core, string id, DownloadAnswer answer)
    {
        string handle = "";
        try
        {
            await StoreAsync(tab, answer, holds: true, async (gate, active, stop) =>
            {
                using (var taken = JsonDocument.Parse(await core.CallDevToolsProtocolMethodAsync("Fetch.takeResponseBodyAsStream", JsonSerializer.Serialize(new { requestId = id })))) handle = taken.RootElement.GetProperty("stream").GetString()!;
                var ask = JsonSerializer.Serialize(new { handle, size = 1 << 20 });
                return new PiecesStream(async cancel =>
                {
                    cancel.ThrowIfCancellationRequested();
                    string piece;
                    try { piece = await await Dispatcher.InvokeAsync(() => core.CallDevToolsProtocolMethodAsync("IO.read", ask)); }
                    catch (Exception ex) when (ex is InvalidOperationException or COMException or ArgumentException) { throw new IOException("The page was left before the file was complete. Download it again."); }
                    using var json = JsonDocument.Parse(piece);
                    var text = json.RootElement.GetProperty("data").GetString()!;
                    bool coded = json.RootElement.TryGetProperty("base64Encoded", out var b) && b.GetBoolean();
                    return (coded ? Convert.FromBase64String(text) : System.Text.Encoding.UTF8.GetBytes(text), json.RootElement.GetProperty("eof").GetBoolean());
                }, gate, answer.Length);
            });
        }
        finally
        {
            if (handle.Length > 0) try { await core.CallDevToolsProtocolMethodAsync("IO.close", JsonSerializer.Serialize(new { handle })); } catch (Exception ex) when (ex is InvalidOperationException or COMException or ArgumentException) { }
            await FailAsync(core, id); // Voor de pagina is het klaar; die blijft gewoon staan.
        }
    }

    /// <summary>Grote bestanden: zelf ophalen langs dezelfde weg en met dezelfde aanmelding. Je kunt intussen verder surfen.</summary>
    private async Task FetchApartAsync(BrowserTab tab, CoreWebView2 core, DownloadAnswer answer, Dictionary<string, string> asked)
    {
        if (_settings.VpnEnabled && _route is null) { StatusText.Text = "Not downloaded: the VPN is on but not connected."; return; }
        var cookies = string.Join("; ", (await core.CookieManager.GetCookiesAsync(answer.Url)).Select(c => $"{c.Name}={c.Value}"));
        HttpRequestMessage Ask()
        {
            var request = new HttpRequestMessage(HttpMethod.Get, answer.Url);
            foreach (var (name, value) in asked) if (!name.StartsWith("sec-fetch", StringComparison.OrdinalIgnoreCase) && !name.Equals("cookie", StringComparison.OrdinalIgnoreCase)) request.Headers.TryAddWithoutValidation(name, value);
            if (cookies.Length > 0) request.Headers.TryAddWithoutValidation("Cookie", cookies);
            return request;
        }
        // Niet doorsturen: anders zouden je cookies naar een ander adres kunnen gaan.
        using var http = VpnRoute.CreateHttpClient(_route, redirect: false);
        http.Timeout = Timeout.InfiniteTimeSpan;
        bool other = false;
        await StoreAsync(tab, answer, holds: false, async (gate, active, stop) =>
        {
            var stream = new ResumingStream(http, Ask, answer.Length, answer.Mark, gate, gone => Dispatcher.InvokeAsync(() =>
            {
                active.Enter(gone ? TransferPhase.Lost : TransferPhase.Busy);
                if (gone) { StatusText.Text = $"Connection lost: {answer.Name}. Press Resume to continue."; ShowActive(); }
            }));
            try { await stream.BeginAsync(stop); return stream; }
            catch (Exception ex) when (ex is IOException or HttpRequestException or InvalidDataException) { stream.Dispose(); other = true; throw new OperationCanceledException("anders", ex); }
        }, () => other);
        if (!other || tab.IsClosed || tab.Core is not { } still) return;
        // De server wil alleen de browser zelf. Dan op de gewone manier, met kort een leesbaar bestand in de map van FreeW3.
        tab.LeaveDownload = answer.Url;
        still.Navigate(answer.Url);
    }

    /// <param name="open">Geeft de inhoud; loopt pas als de regel in de lijst staat.</param>
    /// <param name="silent">true: niets melden, want het gaat nog op een andere manier.</param>
    private async Task StoreAsync(BrowserTab tab, DownloadAnswer answer, bool holds, Func<PauseGate, ActiveDownload, CancellationToken, Task<Stream>> open, Func<bool>? silent = null)
    {
        var stop = new CancellationTokenSource();
        var gate = new PauseGate();
        var name = answer.Name;
        ActiveDownload active = null!;
        active = new ActiveDownload(name, stop.Cancel, () => { gate.Pause(); active.Enter(TransferPhase.Paused); }, () => { gate.Resume(); active.Enter(TransferPhase.Busy); }) { Owner = holds ? tab : null, Source = answer.Url, Inside = true, HoldsPage = holds, EngineGone = holds ? stop.Cancel : null };
        BeginActive(active);
        StatusText.Text = $"Downloading: {name}";
        try
        {
            StoredFile stored;
            await using (var data = await open(gate, active, stop.Token))
            {
                await using var counted = new CountingStream(data, have => Dispatcher.InvokeAsync(() => { if (active.Phase == TransferPhase.Busy) active.Report(have, answer.Length); }));
                stored = await Files.AddAsync(counted, name, new Uri(answer.Url).Host, stop.Token);
            }
            ShowDownloaded(stored);
            _ = Dispatcher.InvokeAsync(() => OfferVpnFileAsync(stored.Name, () => Files.Open(stored), () => Files.Remove([stored])));
        }
        catch (OperationCanceledException) { if (silent?.Invoke() != true) StatusText.Text = $"Download stopped: {name}"; }
        catch (Exception ex) when (ex is IOException or HttpRequestException or UnauthorizedAccessException or CryptographicException or InvalidDataException or InvalidOperationException or COMException or JsonException or FormatException)
        {
            StatusText.Text = $"Could not download: {name}. {ex.Message}";
            ShowDownloadMessage(StatusText.Text, null);
        }
        finally { EndActive(active); stop.Dispose(); if (tab == _tab && !tab.IsClosed && tab.Core is { } core) ShowAddress(core.Source); }
    }
}
