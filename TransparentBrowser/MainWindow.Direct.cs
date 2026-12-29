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
    /// <summary>Spreekt met de motor over de pagina zelf, of over één ingebed kader. Een kader van een andere site heeft zijn eigen lijn.</summary>
    private sealed record EngineLine(CoreWebView2 Core, string Session)
    {
        public Task<string> CallAsync(string method, string arguments) =>
            Session.Length == 0 ? Core.CallDevToolsProtocolMethodAsync(method, arguments) : Core.CallDevToolsProtocolMethodForSessionAsync(Session, method, arguments);

        /// <summary>Zonder op antwoord te wachten. Wat je na elkaar stuurt, komt in die volgorde aan.</summary>
        public void Send(string method, string arguments)
        {
            try { _ = CallAsync(method, arguments).ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted); }
            catch (Exception ex) when (ex is InvalidOperationException or COMException or ArgumentException) { } // De pagina, het kader of de worker is al weg.
        }
    }

    private const string PauseDocuments = """{"patterns":[{"urlPattern":"*","resourceType":"Document","requestStage":"Response"}]}""";

    private async Task CatchDownloadsAsync(BrowserTab tab, CoreWebView2 core)
    {
        core.GetDevToolsProtocolEventReceiver("Fetch.requestPaused").DevToolsProtocolEventReceived += (_, args) => OnPaused(tab, new EngineLine(core, args.SessionId ?? ""), args.ParameterObjectAsJson);
        core.GetDevToolsProtocolEventReceiver("Target.attachedToTarget").DevToolsProtocolEventReceived += (_, args) => OnAttached(tab, core, args.ParameterObjectAsJson);
        core.GetDevToolsProtocolEventReceiver("Target.detachedFromTarget").DevToolsProtocolEventReceived += (_, args) => OnDetached(tab, args.ParameterObjectAsJson);
        // Na een herstart van de motor zijn de oude lijnen en scripts weg.
        tab.Frames.Clear();
        tab.AdScripts.Clear();
        await core.CallDevToolsProtocolMethodAsync("Page.enable", "{}");
        await core.CallDevToolsProtocolMethodAsync("Fetch.enable", PauseDocuments);
        if (!tab.ForTool) await core.CallDevToolsProtocolMethodAsync("Target.setAutoAttach", FollowParts);
    }

    private async void OnPaused(BrowserTab tab, EngineLine line, string json)
    {
        var core = line.Core;
        string id = "";
        bool ours = false;
        try
        {
            using var data = JsonDocument.Parse(json);
            var root = data.RootElement;
            id = root.GetProperty("requestId").GetString()!;
            // De pagina wacht hier even: zo komen de scripts tegen reclame zeker vóór die van de site aan.
            if (!tab.ForTool) ArmScripts(tab, core, root.GetProperty("request").GetProperty("url").GetString()!);
            if (_settings.Container && !tab.ForTool && root.TryGetProperty("responseStatusCode", out var status) && root.TryGetProperty("responseHeaders", out var list))
            {
                var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var header in list.EnumerateArray()) headers[header.GetProperty("name").GetString()!] = header.GetProperty("value").GetString()!;
                var request = root.GetProperty("request");
                var answer = new DownloadAnswer(request.GetProperty("url").GetString()!, request.GetProperty("method").GetString()!, status.GetInt32(), headers);
                if (answer.IsDownload && tab.LeaveDownload != answer.Url)
                {
                    var asked = request.GetProperty("headers").EnumerateObject().ToDictionary(h => h.Name, h => h.Value.GetString() ?? "");
                    if (answer.Length <= DownloadAnswer.Small) { ours = true; await TakeFromTabAsync(tab, line, id, answer, asked); return; }
                    if (answer.Repeatable)
                    {
                        ours = tab.Caught = true;
                        await FailAsync(line, id);
                        await FetchApartAsync(tab, core, answer, asked);
                        return;
                    }
                }
                if (answer.IsDownload) tab.LeaveDownload = "";
            }
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or COMException or ArgumentException) { if (ours) return; }
        if (id.Length > 0) try { await line.CallAsync("Fetch.continueRequest", JsonSerializer.Serialize(new { requestId = id })); } catch (Exception ex) when (ex is InvalidOperationException or COMException or ArgumentException) { } // De pagina is al weg.
    }

    private static async Task FailAsync(EngineLine line, string id)
    {
        try { await line.CallAsync("Fetch.failRequest", JsonSerializer.Serialize(new { requestId = id, errorReason = "Aborted" })); }
        catch (Exception ex) when (ex is InvalidOperationException or COMException or ArgumentException) { }
    }

    /// <summary>Kleinere bestanden: het antwoord zelf lezen, dus ook als je het maar één keer mag ophalen.</summary>
    private async Task TakeFromTabAsync(BrowserTab tab, EngineLine line, string id, DownloadAnswer answer, Dictionary<string, string> asked)
    {
        string handle = "";
        using var left = new CancellationTokenSource(); // De pagina of de motor is weg.
        HttpClient? http = null;
        try
        {
            var ask = answer.AskAgain ? await AskerAsync(line.Core, answer, asked) : null;
            await StoreAsync(tab, answer, holds: true, async (gate, active, stop) =>
            {
                active.PageGone = left.Cancel;
                using (var taken = JsonDocument.Parse(await line.CallAsync("Fetch.takeResponseBodyAsStream", JsonSerializer.Serialize(new { requestId = id })))) handle = taken.RootElement.GetProperty("stream").GetString()!;
                var read = JsonSerializer.Serialize(new { handle, size = 1 << 20 });
                var pieces = new PiecesStream(async cancel =>
                {
                    cancel.ThrowIfCancellationRequested();
                    string piece;
                    using var either = CancellationTokenSource.CreateLinkedTokenSource(cancel, left.Token);
                    try
                    {
                        either.Token.ThrowIfCancellationRequested();
                        piece = await (await Dispatcher.InvokeAsync(() => line.CallAsync("IO.read", read))).WaitAsync(either.Token);
                    }
                    catch (Exception ex) when (ex is InvalidOperationException or COMException or ArgumentException || ex is OperationCanceledException && !cancel.IsCancellationRequested) { throw new IOException("The page was left before the file was complete. Download it again."); }
                    using var json = JsonDocument.Parse(piece);
                    var text = json.RootElement.GetProperty("data").GetString()!;
                    bool coded = json.RootElement.TryGetProperty("base64Encoded", out var b) && b.GetBoolean();
                    return (coded ? Convert.FromBase64String(text) : System.Text.Encoding.UTF8.GetBytes(text), json.RootElement.GetProperty("eof").GetBoolean());
                }, gate, answer.Length);
                if (ask is null) return pieces;
                return new HandoverStream(pieces, async (have, hash, cancel) =>
                {
                    // Je surfte verder, sloot het tabblad of de verbinding viel weg: FreeW3 haalt de rest zelf op.
                    http = await Dispatcher.InvokeAsync(() => _settings.VpnEnabled && _route is null ? throw new IOException("The VPN is not connected.") : VpnRoute.CreateHttpClient(_route, redirect: false));
                    http.Timeout = Timeout.InfiniteTimeSpan;
                    return answer.Repeatable ? new ResumingStream(http, ask, answer.Length, answer.Mark, gate, gone => ShowLost(active, gone), from: have)
                        : await HandoverStream.SkipAsync(http, ask(), have, hash, answer.Length, gate, cancel);
                });
            });
        }
        finally
        {
            http?.Dispose();
            tab.Caught = !left.IsCancellationRequested;
            if (handle.Length > 0) try { await line.CallAsync("IO.close", JsonSerializer.Serialize(new { handle })); } catch (Exception ex) when (ex is InvalidOperationException or COMException or ArgumentException) { }
            await FailAsync(line, id); // Voor de pagina is het klaar; die blijft gewoon staan.
        }
    }

    private void ShowLost(ActiveDownload active, bool gone) => Dispatcher.InvokeAsync(() =>
    {
        active.Enter(gone ? TransferPhase.Lost : TransferPhase.Busy);
        if (gone) { StatusText.Text = $"Connection lost: {active.Name}. Press Resume to continue."; ShowActive(); }
    });

    /// <summary>Verzoeken zoals de browser ze zou doen, met dezelfde aanmelding.</summary>
    private static async Task<Func<HttpRequestMessage>> AskerAsync(CoreWebView2 core, DownloadAnswer answer, Dictionary<string, string> asked)
    {
        var cookies = string.Join("; ", (await core.CookieManager.GetCookiesAsync(answer.Url)).Select(c => $"{c.Name}={c.Value}"));
        return () =>
        {
            var request = new HttpRequestMessage(HttpMethod.Get, answer.Url);
            foreach (var (name, value) in asked)
                if (!name.StartsWith("sec-fetch", StringComparison.OrdinalIgnoreCase) && name.ToLowerInvariant() is not ("cookie" or "accept-encoding" or "range")) request.Headers.TryAddWithoutValidation(name, value);
            if (cookies.Length > 0) request.Headers.TryAddWithoutValidation("Cookie", cookies);
            return request;
        };
    }

    /// <summary>Het tabblad gaat naar een ander adres. Een download die nog uit de oude pagina leest, gaat dan apart verder.</summary>
    private void HandOver(BrowserTab tab)
    {
        foreach (var active in _active.Where(a => a.Owner == tab && a.HoldsPage).ToList()) active.PageGone?.Invoke();
    }

    /// <summary>Grote bestanden: zelf ophalen langs dezelfde weg en met dezelfde aanmelding. Je kunt intussen verder surfen.</summary>
    private async Task FetchApartAsync(BrowserTab tab, CoreWebView2 core, DownloadAnswer answer, Dictionary<string, string> asked)
    {
        if (_settings.VpnEnabled && _route is null) { StatusText.Text = "Not downloaded: the VPN is on but not connected."; return; }
        var ask = await AskerAsync(core, answer, asked);
        // Niet doorsturen: anders zouden je cookies naar een ander adres kunnen gaan.
        using var http = VpnRoute.CreateHttpClient(_route, redirect: false);
        http.Timeout = Timeout.InfiniteTimeSpan;
        bool other = false;
        await StoreAsync(tab, answer, holds: false, async (gate, active, stop) =>
        {
            var stream = new ResumingStream(http, ask, answer.Length, answer.Mark, gate, gone => ShowLost(active, gone));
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
        active = new ActiveDownload(name, stop.Cancel, () => { gate.Pause(); active.Enter(TransferPhase.Paused); }, () => { gate.Resume(); active.Enter(TransferPhase.Busy); }) { Owner = holds ? tab : null, Source = answer.Url, Inside = true, HoldsPage = holds, EngineGone = stop.Cancel }; // Een andere motor kan een andere verbinding zijn: dan nooit stil verder.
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
        catch (Exception ex) when (ex is IOException or HttpRequestException or UnauthorizedAccessException or CryptographicException or InvalidDataException or InvalidOperationException or COMException or ArgumentException or JsonException or FormatException)
        {
            StatusText.Text = $"Could not download: {name}. {ex.Message}";
            ShowDownloadMessage(StatusText.Text, null);
        }
        finally { EndActive(active); stop.Dispose(); if (tab == _tab && !tab.IsClosed && tab.Core is { } core) ShowAddress(core.Source); }
    }
}
