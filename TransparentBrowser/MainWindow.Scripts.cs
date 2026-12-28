using Microsoft.Web.WebView2.Core;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace TransparentBrowser;

// Hardnekkige reclame: scripts die in de pagina zelf ingrijpen, zoals uBlock Origin dat doet.
public partial class MainWindow
{
    /// <summary>Zet klaar wat de volgende pagina nodig heeft. Loopt voor elke pagina en elk ingebed kader.</summary>
    /// <remarks>Hier niet op antwoord wachten: tijdens een navigatie houdt de motor opdrachten vast tot vlak vóór de nieuwe pagina,
    /// en die komt pas als wij verdergaan. Ze komen wel zeker eerst aan.</remarks>
    private void ArmScripts(BrowserTab tab, CoreWebView2 core, string url)
    {
        if (ScriptLibrary.Shared is not { } library || !IsWebUri(url) || StartPage.Is(url) || DocPage.Is(url) || !Uri.TryCreate(url, UriKind.Absolute, out var uri)) return;
        var host = uri.Host;
        var rules = _settings.AdBlockEnabled ? _filters.ScriptsFor(url) : [];
        var text = rules.Count == 0 ? "" : library.Assemble(new Dictionary<string, IReadOnlyList<string[]>> { [host] = rules }, _settings.AdBlockAllowedSites);
        if (tab.AdScripts.Remove(host, out var old) && old.Text == text) { tab.AdScripts[host] = old; return; }
        if (old is not null) Forget(core, old);
        if (text.Length == 0) return;
        var script = tab.AdScripts[host] = new BrowserTab.AdScript(text);
        foreach (var session in tab.Frames.Prepend("")) Place(new EngineLine(core, session), script);
        if (tab.AdScripts.Count > 24 && tab.AdScripts.Keys.First() is { } first && tab.AdScripts.Remove(first, out var oldest)) Forget(core, oldest);
    }

    private static void Place(EngineLine line, BrowserTab.AdScript script)
    {
        try { script.Places.Add((line.Session, line.CallAsync("Page.addScriptToEvaluateOnNewDocument", JsonSerializer.Serialize(new { source = script.Text })))); }
        catch (Exception ex) when (ex is InvalidOperationException or COMException or ArgumentException) { } // Het tabblad of kader is al dicht.
    }

    private static async void Forget(CoreWebView2 core, BrowserTab.AdScript script)
    {
        foreach (var (session, added) in script.Places)
            try
            {
                using var answer = JsonDocument.Parse(await added);
                new EngineLine(core, session).Send("Page.removeScriptToEvaluateOnNewDocument", JsonSerializer.Serialize(new { identifier = answer.RootElement.GetProperty("identifier").GetString() }));
            }
            catch (Exception ex) when (ex is InvalidOperationException or COMException or ArgumentException or JsonException or KeyNotFoundException) { } // Dat kader is al weg, en het script dus ook.
    }

    /// <summary>Een kader van een andere site: ook daar de scripts tegen reclame, en downloads rechtstreeks versleuteld.</summary>
    private void FollowFrame(BrowserTab tab, EngineLine line)
    {
        tab.Frames.Add(line.Session);
        line.Send("Page.enable", "{}");
        line.Send("Fetch.enable", PauseDocuments);
        foreach (var script in tab.AdScripts.Values) Place(line, script);
    }

    /// <summary>De site krijgt een leeg of onschuldig bestand in plaats van niets.</summary>
    private static bool Replace(CoreWebView2 core, CoreWebView2WebResourceRequestedEventArgs e, string? name, bool trusted)
    {
        if (name is null || ScriptLibrary.Shared?.Replacement(name, trusted) is not { } file) return false;
        var origin = e.Request.Headers.Contains("Origin") ? e.Request.Headers.GetHeader("Origin") : "*";
        if (origin.Any(char.IsControl)) return false;
        e.Response = core.Environment.CreateWebResourceResponse(new MemoryStream(file.Data, false), 200, "OK",
            $"Content-Type: {file.Type}\r\nCache-Control: no-store\r\nAccess-Control-Allow-Origin: {origin}{(origin == "*" ? "" : "\r\nAccess-Control-Allow-Credentials: true")}");
        return true;
    }
}
