using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace TransparentBrowser;

/// <summary>De vertaalmotor van Firefox (Bergamot) in een onzichtbare weergave. Er gaat niets over het netwerk: elk adres wordt hier zelf beantwoord.</summary>
public sealed class TranslateEngine(Panel host, LanguageKit kit)
{
    private const string Site = "translate.transparentbrowser.internal";
    private const string Policy = "Content-Security-Policy: default-src 'none'; script-src 'self' 'wasm-unsafe-eval'; worker-src 'self'; connect-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'\r\nX-Content-Type-Options: nosniff\r\nCache-Control: no-store";
    private static readonly string Own = Path.Combine(AppContext.BaseDirectory, "translate");
    private readonly Dictionary<int, TaskCompletionSource<string[]>> _waiting = new();
    private WebView2? _view;
    private Task? _ready;
    private int _next;

    public bool Running => _view is not null;
    public DateTime LastUse { get; private set; }

    public async Task<string[]> TranslateAsync(CoreWebView2Environment environment, string from, string to, IReadOnlyList<string> texts, CancellationToken stop)
    {
        LastUse = DateTime.UtcNow;
        await (_ready ??= StartAsync(environment)).WaitAsync(stop);
        var answer = new TaskCompletionSource<string[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        int id = ++_next;
        _waiting[id] = answer;
        try
        {
            _view!.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(new { id, from, to, texts }));
            var done = await answer.Task.WaitAsync(TimeSpan.FromMinutes(3), stop);
            return done.Length == texts.Count ? done : throw new InvalidDataException("The translator gave an incomplete answer.");
        }
        finally { _waiting.Remove(id); LastUse = DateTime.UtcNow; }
    }

    private async Task StartAsync(CoreWebView2Environment environment)
    {
        var view = _view = new WebView2 { Visibility = Visibility.Hidden, IsHitTestVisible = false, Focusable = false };
        try
        {
            host.Children.Insert(0, view);
            var options = environment.CreateCoreWebView2ControllerOptions();
            (options.ProfileName, options.IsInPrivateModeEnabled) = ("Translate", true);
            await view.EnsureCoreWebView2Async(environment, options);
            var core = view.CoreWebView2;
            (core.Settings.AreDevToolsEnabled, core.Settings.AreHostObjectsAllowed, core.Settings.AreDefaultContextMenusEnabled) = (false, false, false);
            core.NavigationStarting += (_, e) => { if (!Mine(e.Uri)) e.Cancel = true; };
            core.NewWindowRequested += (_, e) => e.Handled = true;
            core.DownloadStarting += (_, e) => e.Cancel = true;
            core.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
            core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All, CoreWebView2WebResourceRequestSourceKinds.All);
            core.WebResourceRequested += (_, e) => e.Response = Serve(core, e.Request.Uri);
            var ready = new TaskCompletionSource();
            core.WebMessageReceived += (_, e) => { if (_view == view && Mine(e.Source)) OnMessage(e.WebMessageAsJson, ready); };
            core.ProcessFailed += (_, _) => { if (_view == view) Stop("The translator stopped, possibly for lack of memory. Try again."); };
            core.Navigate($"https://{Site}/vertaler.html");
            await ready.Task.WaitAsync(TimeSpan.FromSeconds(30));
        }
        catch { if (_view == view) Stop("The translator could not start."); throw; }
    }

    private static bool Mine(string url) => Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Host == Site;

    private void OnMessage(string json, TaskCompletionSource ready)
    {
        using var data = JsonDocument.Parse(json);
        var root = data.RootElement;
        if (root.TryGetProperty("ready", out _)) { ready.TrySetResult(); return; }
        if (root.TryGetProperty("fault", out var fault)) { Stop($"The translator reports: {fault.GetString()}"); return; } // Volgende keer een nieuwe, verse start.
        if (!_waiting.TryGetValue(root.GetProperty("id").GetInt32(), out var answer)) return;
        if (root.TryGetProperty("error", out var error)) answer.TrySetException(new InvalidDataException(error.GetString()));
        else answer.TrySetResult(root.GetProperty("texts").EnumerateArray().Select(t => t.GetString() ?? "").ToArray());
    }

    private CoreWebView2WebResourceResponse Serve(CoreWebView2 core, string url)
    {
        var (data, type) = Mine(url) ? Get(new Uri(url).AbsolutePath) : (null, "");
        return data is null ? core.Environment.CreateWebResourceResponse(null, 404, "Not Found", "")
            : core.Environment.CreateWebResourceResponse(data, 200, "OK", $"Content-Type: {type}\r\n{Policy}");
    }

    private (Stream? Data, string Type) Get(string path)
    {
        if (path == "/talen.json") return (new MemoryStream(kit.Index(), false), "application/json");
        var parts = path.Split('/');
        if (parts is ["", "model", var key, var part]) return (kit.Find(key, part) is { } file ? new MemoryStream(File.ReadAllBytes(file), false) : null, "application/octet-stream");
        var type = path switch
        {
            "/vertaler.html" => "text/html; charset=utf-8",
            "/vertaler.js" or "/translator.js" or "/worker/translator-worker.js" or "/worker/bergamot-translator-worker.js" => "text/javascript; charset=utf-8",
            "/worker/bergamot-translator-worker.wasm" => "application/wasm", _ => ""
        };
        return type.Length == 0 ? (null, "") : (new MemoryStream(File.ReadAllBytes(Path.Combine(Own, path[1..].Replace('/', Path.DirectorySeparatorChar))), false), type);
    }

    private void Fail(string why) { foreach (var answer in _waiting.Values.ToList()) answer.TrySetException(new InvalidDataException(why)); }

    /// <summary>Maakt het geheugen vrij. De volgende vertaling start hem vanzelf weer.</summary>
    public void Stop(string why = "The translator was closed.")
    {
        var view = _view;
        (_view, _ready) = (null, null);
        Fail(why);
        if (view is null) return;
        host.Children.Remove(view);
        try { view.Dispose(); } catch (Exception ex) when (ex is InvalidOperationException or COMException) { }
    }
}
