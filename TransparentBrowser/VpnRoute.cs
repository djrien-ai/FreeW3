using System.IO;
using System.Net;
using System.Net.Http;

namespace TransparentBrowser;

/// <summary>De proxy waar alleen deze browser door gaat. Windows en andere programma's merken er niets van.</summary>
public sealed record VpnRoute(string Scheme, string Host, int Port)
{
    public string Address => Host.Contains(':') ? $"{Scheme}://[{Host}]:{Port}" : $"{Scheme}://{Host}:{Port}";

    public static VpnRoute Parse(string text)
    {
        text = text.Trim();
        if (!text.Contains("://")) text = "socks5://" + text;
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri)
            || uri.Scheme is not ("socks5" or "http" or "https")
            || uri.HostNameType is not (UriHostNameType.Dns or UriHostNameType.IPv4 or UriHostNameType.IPv6)
            || uri.Host.Length == 0 || uri.AbsolutePath is not ("" or "/") || uri.Query.Length > 0 || uri.Fragment.Length > 0)
            throw new FormatException("Use an address such as socks5://proxy.example.com:1080 or http://10.0.0.5:3128.");
        if (uri.UserInfo.Length > 0)
            throw new FormatException("A proxy with user name and password is not supported.");
        int port = uri.Port > 0 ? uri.Port : 1080;
        return new VpnRoute(uri.Scheme, uri.IdnHost.Trim('[', ']'), port);
    }

    /// <summary>Opstartopties voor de WebView2-motor.</summary>
    public static string BrowserArguments(VpnRoute? route)
    {
        if (route is null) return "";
        return string.Join(' ',
            $"--proxy-server=\"{route.Address}\"",
            // Geen DNS-vragen buiten de tunnel om: de proxy zoekt namen op.
            $"--host-resolver-rules=\"MAP * ~NOTFOUND , EXCLUDE {route.Host}\"",
            // WebRTC mag het echte IP-adres niet rechtstreeks via UDP tonen.
            "--force-webrtc-ip-handling-policy=disable_non_proxied_udp",
            "--webrtc-ip-handling-policy=disable_non_proxied_udp");
    }

    public static HttpClient CreateHttpClient(VpnRoute? route, bool redirect = true) =>
        new(new SocketsHttpHandler
        {
            AllowAutoRedirect = redirect,
            UseProxy = route is not null,
            Proxy = route is null ? null : new WebProxy(route.Address)
        }) { Timeout = TimeSpan.FromSeconds(30) };

    /// <summary>Controleert een WireGuard-bestand voordat het gebruikt wordt. Geeft een foutmelding of null.</summary>
    public static string? ValidateWireGuard(string path)
    {
        if (!File.Exists(path)) return "The WireGuard file does not exist.";
        return new FileInfo(path).Length > WireGuardFile.Largest ? "This file is too large for a WireGuard file." : ValidateWireGuardText(File.ReadAllText(path));
    }

    public static string? ValidateWireGuardText(string text)
    {
        string section = "";
        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Split('#')[0].Trim();
            if (line.StartsWith('[')) { section = line.Trim('[', ']').Trim(); continue; }
            int equals = line.IndexOf('=');
            if (equals > 0 && line[(equals + 1)..].Trim().Length > 0) found.Add($"{section}.{line[..equals].Trim()}");
        }
        foreach (var needed in (string[])["Interface.PrivateKey", "Interface.Address", "Peer.PublicKey", "Peer.Endpoint"])
            if (!found.Contains(needed)) return $"The WireGuard file is missing {needed.Replace(".", " → ")}.";
        if (!found.Contains("Interface.DNS"))
            return "The WireGuard file is missing Interface → DNS. Without that line, names would be looked up outside the VPN.";
        return null;
    }
}
