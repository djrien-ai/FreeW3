using System.Net.Http;
using System.Net.Sockets;

namespace TransparentBrowser;

// De poortwachter: al het verkeer van de motor langs een eigen doorgang.
public partial class MainWindow
{
    private Gatekeeper? _gate;
    private string _gateState = "";

    /// <summary>Start de doorgang, of legt uit waarom dat hier niet kan. Dan werkt alles zoals vroeger, ook de VPN.</summary>
    private void OpenGate()
    {
        _gate?.Dispose();
        _gate = null;
        if (!_settings.Gatekeeper) { _gateState = "The gatekeeper is off (about:config, Gatekeeper). FreeW3 does not see what the engine does by itself."; return; }
        if (_route is { Scheme: "https" }) { _gateState = "The gatekeeper does not work with an https proxy. The engine uses your proxy directly."; return; }
        if (_route is null && UsesSystemProxy()) { _gateState = "Windows uses a proxy on this network. The engine follows it directly, so the gatekeeper is off."; return; }
        try
        {
            _gate = new Gatekeeper(() => new(_settings.VpnEnabled && _route is null, _route), h => EngineServices.Denied(h, _settings.BlockTelemetry, _settings.EngineBlocked, _settings.EngineAllowed));
            _gate.Seen += async contact =>
            {
                await Task.Delay(3000); // Vraagt een pagina er zo meteen om, dan is het geen eigen contact van de motor.
                if (contact.ByEngine) await Dispatcher.InvokeAsync(() => AddTraffic($"ENGINE   CONNECT {contact.Host}", EngineServices.Of(contact.Host)?.Text ?? "no page asked for this"));
            };
            _gateState = "The gatekeeper is on.";
        }
        catch (SocketException ex)
        {
            _gateState = $"The gatekeeper could not start: {ex.Message}";
            Log.Error(Log.Problem, _gateState);
        }
    }

    private static bool UsesSystemProxy()
    {
        try { var site = new Uri("https://www.example.com/"); return HttpClient.DefaultProxy.GetProxy(site) is { } proxy && proxy != site; }
        catch (Exception ex) when (ex is InvalidOperationException or PlatformNotSupportedException) { return false; }
    }

    private void FollowNetwork() => System.Net.NetworkInformation.NetworkChange.NetworkAddressChanged += (_, _) => _gate?.NetworkChanged();

    private async Task ShowEngineTrafficAsync()
    {
        if (AllTabs.FirstOrDefault(t => t.Inner is EnginePage) is { } open) { await ShowTabAsync(open); return; }
        await OpenInnerAsync(new EnginePage(_settings, () => _gate, () => _gateState), "Engine traffic");
    }
}
