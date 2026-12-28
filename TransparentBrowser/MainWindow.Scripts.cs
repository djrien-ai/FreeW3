using Microsoft.Web.WebView2.Core;
using System.IO;
using System.Runtime.InteropServices;

namespace TransparentBrowser;

// Hardnekkige reclame: scripts die in de pagina zelf ingrijpen, zoals uBlock Origin dat doet.
public partial class MainWindow
{
    /// <summary>Zet klaar wat de volgende pagina nodig heeft. Loopt voor elke pagina en elk ingebed kader.</summary>
    private async Task ArmScriptsAsync(BrowserTab tab, CoreWebView2 core, string url)
    {
        if (ScriptLibrary.Shared is not { } library || !IsWebUri(url) || StartPage.Is(url) || DocPage.Is(url)) return;
        try
        {
            await tab.AdGate.WaitAsync();
            try
            {
                var host = new Uri(url).Host;
                var rules = _settings.AdBlockEnabled ? _filters.ScriptsFor(url) : [];
                tab.AdScripts.Remove(host);
                if (rules.Count > 0) tab.AdScripts[host] = rules;
                if (!_settings.AdBlockEnabled) tab.AdScripts.Clear();
                while (tab.AdScripts.Count > 12) tab.AdScripts.Remove(tab.AdScripts.Keys.First());
                var script = tab.AdScripts.Count == 0 ? "" : library.Assemble(tab.AdScripts, _settings.AdBlockAllowedSites);
                if (script == tab.AdScript) return;
                var old = tab.AdScriptId;
                (tab.AdScript, tab.AdScriptId) = (script, null);
                if (old is not null) core.RemoveScriptToExecuteOnDocumentCreated(old);
                if (script.Length > 0) tab.AdScriptId = await core.AddScriptToExecuteOnDocumentCreatedAsync(script);
            }
            finally { tab.AdGate.Release(); }
        }
        catch (Exception ex) when (ex is InvalidOperationException or COMException or IOException or UriFormatException or ArgumentException) { } // Het tabblad is al dicht.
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
