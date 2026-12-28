using Microsoft.Web.WebView2.Core;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;

namespace TransparentBrowser;

// Bescherming tegen herkenning: per site een eigen vingerafdruk, en de motor stelt zich voor als gewone Edge.
public partial class MainWindow
{
    private string _shieldSecret = Disguise.NewSecret();
    private string? _shieldTemplate;

    /// <summary>Met een zelfgekozen User-Agent zou de rest er niet meer bij passen.</summary>
    private bool PlainEdge => _settings.FingerprintShield && _settings.Edge.UserAgent.Length == 0;

    /// <summary>Zet het script klaar voor de volgende pagina. Het moet na hide.js komen: dat heeft de verbinding met FreeW3 dan al vast.</summary>
    private async Task ShieldAsync(BrowserTab tab, CoreWebView2 core)
    {
        if (tab.ForTool) return;
        if (_shieldTemplate is null)
        {
            using var reader = new StreamReader(typeof(MainWindow).Assembly.GetManifestResourceStream("shield.js")!);
            _shieldTemplate = reader.ReadToEnd();
        }
        var script = _settings.FingerprintShield ? Disguise.Script(_shieldTemplate, _shieldSecret, _settings.ShieldOffSites, PlainEdge) : "";
        if (tab.ShieldScript == script) return;
        tab.ShieldScript = script;
        try
        {
            if (tab.ShieldScriptId is { } old) core.RemoveScriptToExecuteOnDocumentCreated(old);
            tab.ShieldScriptId = null;
            if (script.Length > 0) tab.ShieldScriptId = await core.AddScriptToExecuteOnDocumentCreatedAsync(script);
            await core.CallDevToolsProtocolMethodAsync("Target.setAutoAttach", script.Length > 0 ? WatchWorkers : """{"autoAttach":false,"waitForDebuggerOnStart":false,"flatten":true}""");
        }
        catch (Exception ex) when (ex is InvalidOperationException or COMException) { } // Het tabblad is al dicht.
    }

    // Een nieuwe worker wacht tot FreeW3 hem heeft gezien. Kaders horen erbij, want ook die kunnen workers starten.
    private const string WatchWorkers = """{"autoAttach":true,"waitForDebuggerOnStart":true,"flatten":true,"filter":[{"type":"worker"},{"type":"shared_worker"},{"type":"service_worker"},{"type":"iframe"}]}""";

    private void ShieldWorker(CoreWebView2 core, string json)
    {
        try
        {
            using var args = JsonDocument.Parse(json);
            var session = args.RootElement.GetProperty("sessionId").GetString()!;
            var type = args.RootElement.GetProperty("targetInfo").GetProperty("type").GetString() ?? "";
            void Send(string method, string arguments) => core.CallDevToolsProtocolMethodForSessionAsync(session, method, arguments)
                .ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted); // De worker kan al gestopt zijn.
            // Niet op antwoord wachten: de motor voert alles in deze volgorde uit, en de laatste regel moet er hoe dan ook komen.
            try
            {
                if (type.EndsWith("worker", StringComparison.Ordinal) && _shieldTemplate is not null && _settings.FingerprintShield && IsWebUri(core.Source))
                    Send("Runtime.evaluate", JsonSerializer.Serialize(new { expression = Disguise.Script(_shieldTemplate, _shieldSecret, _settings.ShieldOffSites, PlainEdge, new Uri(core.Source).GetLeftPart(UriPartial.Authority)) }));
                Send("Target.setAutoAttach", WatchWorkers);
            }
            finally { Send("Runtime.runIfWaitingForDebugger", "{}"); }
        }
        catch (Exception ex) when (ex is InvalidOperationException or COMException or JsonException or KeyNotFoundException) { } // Het tabblad is al dicht.
    }

    private void DisguiseRequest(CoreWebView2HttpRequestHeaders headers)
    {
        if (PlainEdge)
            foreach (var name in Disguise.BrandHeaders)
                if (headers.Contains(name)) headers.SetHeader(name, Disguise.PlainBrands(headers.GetHeader(name)));
        if (!_settings.PrivacySignals) return;
        headers.SetHeader("DNT", "1");
        headers.SetHeader("Sec-GPC", "1");
    }

    private void PrivacyMenu_Opened(object sender, RoutedEventArgs e)
    {
        var page = _browser?.CoreWebView2?.Source;
        ShieldSiteItem.IsEnabled = _settings.FingerprintShield && IsWebUri(page ?? "") && !StartPage.Is(page);
        ShieldSiteItem.IsChecked = ShieldSiteItem.IsEnabled && _settings.IsShieldOff(page);
    }

    private async void ShieldSite_Click(object sender, RoutedEventArgs e)
    {
        if (_tab is not { Core: { } core } tab || !Uri.TryCreate(core.Source, UriKind.Absolute, out var uri)) return;
        var site = Domains.Registrable(uri.IdnHost.ToLowerInvariant());
        bool off = _settings.ShieldOffSites.RemoveAll(s => s == site) == 0;
        if (off) _settings.ShieldOffSites.Add(site);
        _settings.Save();
        await ShieldAsync(tab, core); // Eerst klaarzetten, dan pas herladen.
        core.Reload();
        StatusText.Text = off ? $"Fingerprint protection is off on {site}." : $"Fingerprint protection is on again on {site}.";
    }
}
