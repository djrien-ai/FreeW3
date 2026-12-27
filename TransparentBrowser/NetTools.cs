using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;

namespace TransparentBrowser;

/// <summary>Alle hulpmiddelen onder de knop Tools.</summary>
public static class NetTools
{
    private const string OwnDevice = "Only use this on devices and networks that are yours or that you have permission for.";

    private static ToolInput Host(string label = "Name or IP address") => new("host", label);

    public static readonly IReadOnlyList<Tool> All =
    [
        new("ping", "Ping", "\uE9D9", "Measures every second how long an answer takes.", Reach.Direct,
            ["Measurement", "Value"], [Host()], PingAsync) { Chart = "ms" },
        new("route", "Traceroute", "\uE816", "Shows every hop to a server, with loss and delay per hop. A hop without an answer is often just a router that does not respond.", Reach.Direct,
            ["Hop", "Address", "Name", "Country and provider", "Loss", "Last", "Average"], [Host()], RouteAsync),
        new("dns", "DNS lookup", "\uE82D", "Asks different DNS servers the same question. Differences can point to blocking, or to a site with many servers.", Reach.Direct,
            ["Server", "Response", "TTL", "DNSSEC", "Time"],
            [Host(), new("type", "Type", "A", InputKind.Choice, DnsQuery.TypeNames), new("own", "Own DNS server (optional)")], DnsAsync),
        new("ports", "Port test", "\uE968", $"Checks which TCP ports are open on one device. {OwnDevice}", Reach.Direct,
            ["Port", "Usage", "State"], [Host(), new("ports", "Ports", "21-23,25,53,80,110,139,143,443,445,554,587,993,995,1883,3306,3389,5000,5001,5432,5900,8080,8123,8443,9100")], PortsAsync),
        new("lan", "Devices on your network", "\uE772", $"Finds devices on your own network. {OwnDevice}", Reach.Direct,
            ["IP address", "Name", "MAC address", "Note"], [new("net", "Network")], LanAsync) { OwnNames = [1] },
        new("connections", "Open connections", "\uE71B", "Shows which program on this PC is connected to what.", Reach.None,
            ["Program", "Type", "Local", "To", "Country and provider", "State"], [new("all", "Listening ports too", "False", InputKind.Check)], ConnectionsAsync) { RunsAtOnce = true, OwnAddresses = [2] },
        new("tls", "Certificate and TLS", "\uEB95", "Checks a server's certificate and which TLS versions it accepts.", Reach.Web,
            ["Item", "Value"], [Host(), new("port", "Port", "443")], TlsAsync),
        new("http", "HTTP headers and redirects", "\uE8A5", "Follows every redirect and shows what the server sends along.", Reach.Web,
            ["Step", "Header", "Value"], [Host("Address")], HttpAsync),
        new("wol", "Wake-on-LAN", "\uE7E8", "Wakes a device on your network. It must support Wake-on-LAN and usually be connected by cable.", Reach.Direct,
            ["Network", "Result"], [new("mac", "MAC address")], WakeAsync),
        new("subnet", "Subnet calculator", "\uE8EF", "Works out a network, for IPv4 and IPv6.", Reach.None,
            ["Item", "Value"], [new("net", "Address with prefix or mask", "192.168.1.0/24")], SubnetAsync),
        new("wifi", "Nearby Wi-Fi", "\uE701", "Shows signal, channel and security of nearby networks.", Reach.None,
            ["Name", "Signal", "dBm", "Channel", "Security", "Access point"], [], WifiAsync) { RunsAtOnce = true, OwnNames = [0] },
        new("leak", "Leak test", "\uEB42", "Compares what sites see through the browser with what they would see without a VPN. Asks ipify.org, ip-api.com and stun.cloudflare.com, once also bypassing the VPN.", Reach.Web,
            ["Test", "In the browser", "Without VPN", "Verdict"], [], LeakAsync) { OwnAddresses = [1, 2] },
        new("whois", "Whois", "\uE77B", "Who registered a domain or IP address? Asks the registry via rdap.org, or with Whois if it has no RDAP, as with .be.", Reach.Web,
            ["Item", "Value"], [Host("Domain, IP address or AS number")], WhoisAsync),
        new("network", "Network behind an IP", "\uE909", "Which network does an IP address belong to, and where do you report abuse? Data from RIPEstat.", Reach.Web,
            ["Item", "Value"], [Host()], NetworkAsync),
        new("places", "Country and provider", "\uE707", $"Looks up on this PC where a server is and who owns it. Fetches a list for this every month. {IpPlaces.Credit}.", Reach.Web,
            ["Item", "Value"], [Host("Name or IP address (optional)"), new("panel", "Also show in the network panel of Pro Mode", "True", InputKind.Check)], PlacesAsync),
        new("password", "Leaked password", "\uE8D7", "Does a password appear in known data breaches? Only the first 5 characters of the hash go to Have I Been Pwned, never the password.", Reach.Web,
            ["Result"], [new("password", "Password", "", InputKind.Password)], PasswordAsync),
        new("score", "Security score of a site", "\uEA18", "Has MDN HTTP Observatory rate the security headers of a site. Note: anyone can look up the scans of a domain.", Reach.Web,
            ["Item", "Value"], [Host("Site")], ScoreAsync),
        new("speed", "Speed on your network (iperf3)", "\uEC4A", "Measures the speed between this PC and a device with iperf3, or with this browser as the server.", Reach.Direct,
            ["Test", "Sent", "Received"],
            [Host("Server"), new("port", "Port", "5201"), new("direction", "Direction", "Send", InputKind.Choice, "Send", "Receive", "This PC is the server"),
             new("seconds", "Seconds", "10"), new("streams", "Connections", "1")], SpeedAsync) { Chart = "Mbit/s" }
    ];

    // Datums en getallen in het Nederlands, ook op een Engelstalige Windows.
    /// <summary>Wat een geschiedenis bewaarde, klaar voor de tool van nu. Alleen keuzelijsten worden vertaald: een toestel mag ook "Ontvangen" heten.</summary>
    public static Dictionary<string, string> CurrentInputs(Tool tool, Dictionary<string, string>? saved)
        => tool.Inputs.Where(i => saved?.ContainsKey(i.Key) == true).ToDictionary(i => i.Key, i => i.Kind == InputKind.Choice ? CurrentChoice(saved![i.Key]) : saved![i.Key]);

    /// <summary>Keuzes die een geschiedenis van voor 0.21.1 nog in het Nederlands bewaart.</summary>
    public static string CurrentChoice(string value) => value switch { "Versturen" => "Send", "Ontvangen" => "Receive", "Deze pc is de server" => "This PC is the server", _ => value };

    private static readonly System.Globalization.CultureInfo Numbers = new("en-GB");
    private static string Day(DateTime date) => date.ToString("d MMMM yyyy", Numbers);
    private static string Ms(double ms) => ms < 1 ? "<1 ms" : $"{ms:0.#} ms";

    // ---- Ping en route ----

    private static async Task PingAsync(ToolRun run)
    {
        var ip = await run.ResolveAsync(ToolRun.HostOf(run.Need("host", "a name or IP address")), alwaysDirect: true);
        var rows = new[] { "Address", "Last", "Average", "Shortest", "Longest", "Jitter", "Loss" }.Select(n => run.Add(n, "")).ToList();
        rows[0][1] = ip.ToString();
        using var ping = new Ping();
        var times = new List<double>();
        for (int sent = 1; ; sent++)
        {
            var next = Task.Delay(1000, run.Stop);
            var reply = await ping.SendPingAsync(ip, TimeSpan.FromSeconds(2), new byte[32], null, run.Stop);
            bool ok = reply.Status == IPStatus.Success;
            if (ok) times.Add(reply.RoundtripTime);
            run.OnPoint(ok ? reply.RoundtripTime : null);
            rows[1][1] = ok ? Ms(reply.RoundtripTime) : "no answer";
            if (times.Count > 0) (rows[2][1], rows[3][1], rows[4][1]) = (Ms(times.Average()), Ms(times.Min()), Ms(times.Max()));
            if (times.Count > 1) rows[5][1] = Ms(times.Zip(times.Skip(1), (a, b) => Math.Abs(a - b)).Average());
            rows[6][1] = $"{100.0 * (sent - times.Count) / sent:0.#}% ({sent - times.Count} of {sent})";
            await next;
        }
    }

    private static async Task RouteAsync(ToolRun run)
    {
        var target = await run.ResolveAsync(ToolRun.HostOf(run.Need("host", "a name or IP address")), alwaysDirect: true);
        var places = run.Places is null ? null : await run.Places();
        var rows = new List<ToolRow>();
        var seen = new List<IPAddress?>();
        var (sent, lost, total) = (new int[31], new int[31], new double[31]);
        int last = 30;
        var note = "";
        run.Say($"Route to {target}…");
        for (int round = 1; ; round++)
        {
            while (rows.Count < last) { rows.Add(run.Add($"{rows.Count + 1}", "*", "", "", "", "", "")); seen.Add(null); }
            // Alle stappen tegelijk: anders duurt een route met zwijgende routers een minuut per ronde.
            var replies = await Task.WhenAll(Enumerable.Range(1, last).Select(async hop =>
            {
                using var ping = new Ping();
                var clock = System.Diagnostics.Stopwatch.StartNew();
                var reply = await ping.SendPingAsync(target, TimeSpan.FromSeconds(2), new byte[32], new PingOptions(hop, true), run.Stop);
                return (Reply: reply, Ms: clock.Elapsed.TotalMilliseconds);
            })).WaitAsync(run.Stop);
            int arrived = Array.FindIndex(replies, x => x.Reply.Status == IPStatus.Success) + 1;
            for (int hop = 1; hop <= (arrived > 0 ? arrived : last); hop++)
            {
                var (reply, ms) = replies[hop - 1];
                var row = rows[hop - 1];
                sent[hop]++;
                if (reply.Status is not (IPStatus.Success or IPStatus.TtlExpired)) lost[hop]++;
                else
                {
                    total[hop] += ms;
                    row[5] = Ms(ms);
                    row[6] = Ms(total[hop] / (sent[hop] - lost[hop]));
                    if (!reply.Address.Equals(seen[hop - 1]))
                    {
                        seen[hop - 1] = reply.Address;
                        row[1] = reply.Address.ToString();
                        row[3] = places?.Describe(reply.Address) ?? "";
                        _ = NameAsync(reply.Address, row, 2);
                    }
                }
                row[4] = $"{100 * lost[hop] / sent[hop]}%";
            }
            if (round == 1)
            {
                // Zonder antwoord van de bestemming: tot één stap na de laatste router die wel reageerde.
                last = arrived > 0 ? arrived : Math.Max(1, Math.Min(30, seen.FindLastIndex(x => x is not null) + 2));
                while (rows.Count > last) { run.Remove(rows[^1]); rows.RemoveAt(rows.Count - 1); seen.RemoveAt(seen.Count - 1); }
                if (arrived == 0) note = " The destination does not answer ping; you see the hops as far as it gets.";
            }
            run.Say($"Round {round} to {target}.{note}");
            await Task.Delay(500, run.Stop);
        }
    }

    private static async Task NameAsync(IPAddress ip, ToolRow row, int cell)
    {
        try { row[cell] = (await Dns.GetHostEntryAsync(ip.ToString(), AddressFamily.Unspecified)).HostName is var n && n != ip.ToString() ? n : ""; }
        catch (Exception ex) when (ex is SocketException or ArgumentException) { }
    }

    // ---- DNS ----

    private static async Task DnsAsync(ToolRun run)
    {
        var type = run["type"];
        var name = ToolRun.HostOf(run.Need("host", "a name"));
        if (IPAddress.TryParse(name, out var ip)) (type, name) = ("PTR", DnsQuery.ReverseName(ip));
        else if (type == "PTR") throw new FormatException("Enter an IP address for PTR.");
        var servers = DnsQuery.SystemServers().Take(2).Select(a => ($"Windows ({a})", a)).ToList();
        servers.AddRange([("Cloudflare (1.1.1.1)", IPAddress.Parse("1.1.1.1")), ("Google (8.8.8.8)", IPAddress.Parse("8.8.8.8")), ("Quad9 (9.9.9.9)", IPAddress.Parse("9.9.9.9"))]);
        if (run["own"].Length > 0) servers.Insert(0, (run["own"], IPAddress.TryParse(run["own"], out var own) ? own : throw new FormatException("Enter an IP address as your own DNS server.")));
        await Task.WhenAll(servers.Select(async server =>
        {
            var row = run.Add(server.Item1, "…", "", "", "");
            var clock = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                var answer = await DnsQuery.AskAsync(server.Item2, name, type, TimeSpan.FromSeconds(4), run.Stop);
                row[4] = Ms(clock.Elapsed.TotalMilliseconds);
                row[1] = answer.Status.Length > 0 ? answer.Status : answer.Records.Count == 0 ? $"no {type} record"
                    : string.Join("  |  ", answer.Records.Select(r => r.Type == type ? r.Data : $"{r.Type} {r.Data}"));
                row[2] = answer.Records.Count > 0 ? $"{answer.Records.Min(r => r.Ttl)} s" : "";
                row[3] = answer.Verified ? "OK" : "not confirmed";
            }
            catch (Exception ex) when (ex is IOException or TimeoutException) { row[1] = ex.Message; }
        }));
    }

    // ---- Eigen netwerk ----

    private static readonly Dictionary<int, string> Services = new()
    {
        [21] = "FTP", [22] = "SSH", [23] = "Telnet (insecure)", [25] = "SMTP", [53] = "DNS", [80] = "HTTP", [110] = "POP3", [139] = "NetBIOS", [143] = "IMAP", [443] = "HTTPS",
        [445] = "Windows file sharing", [554] = "RTSP (camera)", [587] = "SMTP with sign-in", [853] = "DNS over TLS", [993] = "IMAPS", [995] = "POP3S", [1883] = "MQTT", [3306] = "MySQL",
        [3389] = "Remote desktop", [5000] = "web panel", [5001] = "web panel", [5201] = "iperf3", [5432] = "PostgreSQL", [5900] = "VNC", [8080] = "HTTP", [8123] = "Home Assistant", [8443] = "HTTPS", [9100] = "printer"
    };

    public static List<int> ParsePorts(string text)
    {
        var ports = new SortedSet<int>();
        foreach (var part in text.Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries))
        {
            var ends = part.Split('-');
            if (ends.Length > 2 || !int.TryParse(ends[0], out int from) || !int.TryParse(ends[^1], out int to) || from < 1 || to > 65535 || from > to)
                throw new FormatException("Use ports such as 80,443 or 8000-8100.");
            for (int p = from; p <= to; p++) ports.Add(p);
        }
        return ports.Count > 0 ? [.. ports] : throw new FormatException("Enter one or more ports first.");
    }

    private static async Task PortsAsync(ToolRun run)
    {
        var ports = ParsePorts(run["ports"]);
        var ip = await run.ResolveAsync(ToolRun.HostOf(run.Need("host", "a name or IP address")), alwaysDirect: true);
        int done = 0, open = 0, refused = 0;
        using var gate = new SemaphoreSlim(100);
        await Task.WhenAll(ports.Select(async port =>
        {
            await gate.WaitAsync(run.Stop);
            try
            {
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(run.Stop);
                limit.CancelAfter(2600); // Windows probeert een geweigerde poort eerst nog twee keer; dat duurt 2 seconden.
                using var socket = new Socket(ip.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
                try
                {
                    await socket.ConnectAsync(ip, port, limit.Token);
                    open++;
                    run.Add($"{port}", Services.GetValueOrDefault(port, ""), "open");
                }
                catch (SocketException ex) when (ex.SocketErrorCode == SocketError.ConnectionRefused) { refused++; }
                catch (Exception ex) when (ex is SocketException or OperationCanceledException && !run.Stop.IsCancellationRequested) { }
            }
            finally { gate.Release(); }
            if (++done % 20 == 0) run.Say($"{done} of {ports.Count} ports…");
        }));
        run.Say($"{ip}: {open} open, {refused} closed, {ports.Count - open - refused} without answer (firewall or device off).");
    }

    /// <summary>Het netwerk van deze pc, als voorstel in het venster.</summary>
    public static string OwnNetwork() => OwnAddresses().Select(a => new Subnet(a.Address, Math.Max(a.PrefixLength, 22)))
        .Select(s => $"{s.First}/{s.Prefix}").FirstOrDefault() ?? "192.168.1.0/24";

    private static IEnumerable<UnicastIPAddressInformation> OwnAddresses() => NetworkInterface.GetAllNetworkInterfaces()
        .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
        .OrderByDescending(n => n.GetIPProperties().GatewayAddresses.Count)
        .SelectMany(n => n.GetIPProperties().UnicastAddresses).Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork && a.PrefixLength is > 0 and < 32);

    private static async Task LanAsync(ToolRun run)
    {
        var net = Subnet.Parse(run.Need("net", "a network"));
        if (!net.IsV4 || !Subnet.IsPrivate(net.First) || !Subnet.IsPrivate(net.Last)) throw new FormatException("This only works for a local IPv4 network, such as 192.168.1.0/24.");
        if (net.Prefix < 22) throw new FormatException("This network is too large. Use /22 or smaller.");
        var hosts = net.AllHosts().ToList();
        var own = OwnAddresses().Select(a => a.Address).ToHashSet();
        var gateways = NetworkInterface.GetAllNetworkInterfaces().SelectMany(n => n.GetIPProperties().GatewayAddresses).Select(g => g.Address).ToHashSet();
        int done = 0, found = 0;
        using var gate = new SemaphoreSlim(64);
        await Task.WhenAll(hosts.Select(async ip =>
        {
            await gate.WaitAsync(run.Stop);
            try
            {
                using var ping = new Ping();
                var reply = await ping.SendPingAsync(ip, TimeSpan.FromSeconds(1), new byte[32], null, run.Stop);
                // Ook toestellen die niet op ping reageren, moeten hun MAC-adres geven.
                var mac = OperatingSystem.IsWindows() ? await Task.Run(() => NativeNet.MacOf(ip), run.Stop) : null;
                if (mac is null && reply.Status != IPStatus.Success) return;
                found++;
                bool random = mac is not null && (Convert.ToByte(mac[..2], 16) & 2) != 0;
                var row = run.Add(ip.ToString(), "", mac is null ? "" : string.Join('-', mac.Chunk(2).Select(c => new string(c))),
                    own.Contains(ip) ? "this PC" : gateways.Contains(ip) ? "router" : random ? "self-chosen or random MAC address" : "");
                await NameAsync(ip, row, 1);
            }
            finally { gate.Release(); if (++done % 16 == 0) run.Say($"{done} of {hosts.Count} addresses, {found} found…"); }
        }));
        run.Say($"{found} devices found in {net.First}/{net.Prefix}.");
    }

    private static async Task ConnectionsAsync(ToolRun run)
    {
        var places = run.Places is null ? null : await run.Places();
        var list = await Task.Run(NativeNet.Connections, run.Stop);
        bool all = run.Is("all");
        foreach (var c in list.Where(c => all || c.Remote is not null && c.State == "connected" && !IPAddress.IsLoopback(c.Remote.Address))
                     .OrderBy(c => c.Program, StringComparer.OrdinalIgnoreCase).ThenBy(c => c.State))
            run.Add($"{c.Program} ({c.Pid})", c.Protocol, c.Local.ToString(), c.Remote?.ToString() ?? "", c.Remote is null ? "" : places?.Describe(c.Remote.Address) ?? "", c.State);
        run.Say($"As of {DateTime.Now:HH:mm:ss}. Click Start to refresh.");
    }

    public static byte[] MagicPacket(string mac)
    {
        var hex = string.Concat(mac.Where(char.IsAsciiHexDigit));
        if (hex.Length != 12 || mac.Any(c => !char.IsAsciiHexDigit(c) && c is not (':' or '-' or '.' or ' '))) throw new FormatException("Use a MAC address such as 00-11-32-AB-CD-EF.");
        var bytes = Convert.FromHexString(hex);
        return [.. Enumerable.Repeat((byte)255, 6), .. Enumerable.Repeat(bytes, 16).SelectMany(b => b)];
    }

    private static async Task WakeAsync(ToolRun run)
    {
        var packet = MagicPacket(run.Need("mac", "a MAC address"));
        foreach (var address in OwnAddresses())
        {
            var broadcast = new Subnet(address.Address, address.PrefixLength).Last;
            try
            {
                using var udp = new UdpClient(new IPEndPoint(address.Address, 0)) { EnableBroadcast = true };
                await udp.SendAsync(packet, new IPEndPoint(broadcast, 9), run.Stop);
                run.Add($"{broadcast}", "sent");
            }
            catch (SocketException ex) { run.Add($"{broadcast}", $"failed: {ex.Message}"); }
        }
        run.Say("No confirmation comes back. A device often needs a minute to start.");
    }

    private static Task SubnetAsync(ToolRun run)
    {
        var net = Subnet.Parse(run.Need("net", "a network"));
        run.Add("Network", $"{net.First}/{net.Prefix}");
        run.Add("First device", net.Hosts.First.ToString());
        run.Add("Last device", net.Hosts.Last.ToString());
        if (net.IsV4)
        {
            run.Add("Broadcast", net.Prefix < 31 ? net.Last.ToString() : "none");
            run.Add("Mask", net.Mask.ToString());
            run.Add("Wildcard", net.Wildcard.ToString());
        }
        run.Add("Number of devices", (net is { IsV4: true, Prefix: < 31 } ? net.Size - 2 : net.Size).ToString("N0", Numbers));
        run.Add("Type", Subnet.IsPrivate(net.First) ? "local" : "public or special range");
        run.Add("Reverse DNS", DnsQuery.ReverseName(net.First));
        return Task.CompletedTask;
    }

    private static async Task WifiAsync(ToolRun run)
    {
        run.Say("Searching…");
        var list = await NativeNet.WifiAsync(run.Stop);
        foreach (var w in list) run.Add(w.Name.Length > 0 ? w.Name : "(hidden)", $"{w.Signal}%", $"{w.Rssi}", NativeNet.Channel(w.Frequency), w.Security, w.Bssid);
        run.Say($"{list.Count} access points found.");
    }

    private static async Task SpeedAsync(ToolRun run)
    {
        int port = run.Number("port", 1, 65535);
        static string Show(double mbps) => mbps >= 1000 ? $"{mbps / 1000:0.00} Gbit/s" : $"{mbps:0.0} Mbit/s";
        if (run["direction"] == "This PC is the server")
        {
            run.Say($"Waiting on port {port}. Start on the other device: iperf3 -c {OwnAddresses().Select(a => a.Address.ToString()).FirstOrDefault("this address")}{(port == 5201 ? "" : $" -p {port}")}");
            await Iperf3.ServerAsync(port, run.Say, v => run.OnPoint(v),
                (name, upload, r) => { run.Add(upload ? $"{name} → this PC" : $"this PC → {name}", Show(r.SentMbps), Show(r.ReceivedMbps)); run.Say("Done. Waiting for the next test."); }, run.Stop);
            return;
        }
        var host = ToolRun.HostOf(run.Need("host", "a server"));
        bool download = run["direction"] == "Receive";
        int seconds = run.Number("seconds", 1, 600);
        run.Say("Measuring…");
        var result = await Iperf3.ClientAsync(host, port, seconds, run.Number("streams", 1, 32), download, v => { run.OnPoint(v); run.Say($"Now {Show(v)}"); }, run.Stop);
        run.Add(download ? $"{host} → this PC" : $"this PC → {host}", Show(result.SentMbps), Show(result.ReceivedMbps));
        run.Say("Done.");
    }

    // ---- Sites ----

    private sealed class ProbeDone : Exception;

    private sealed record Handshake(X509Certificate2 Certificate, SslPolicyErrors Errors, string ChainProblem, SslProtocols Protocol, string Cipher);

    private static async Task<Handshake?> ShakeAsync(string host, int port, SslProtocols versions, VpnRoute? route, CancellationToken stop)
    {
        X509Certificate2? certificate = null;
        Handshake? result = null;
        var (errors, problem) = (SslPolicyErrors.None, "");
        using var handler = new SocketsHttpHandler
        {
            UseProxy = route is not null, Proxy = route is null ? null : new WebProxy(route.Address), ConnectTimeout = TimeSpan.FromSeconds(8),
            SslOptions = new SslClientAuthenticationOptions
            {
                EnabledSslProtocols = versions,
                RemoteCertificateValidationCallback = (_, c, chain, e) =>
                {
                    if (c is not null) certificate = X509CertificateLoader.LoadCertificate(c.GetRawCertData());
                    errors = e;
                    problem = string.Join(", ", chain?.ChainStatus.Select(s => s.Status switch
                    {
                        X509ChainStatusFlags.NotTimeValid => "expired or not valid yet",
                        X509ChainStatusFlags.UntrustedRoot => "the issuer is unknown, or the certificate is self-signed",
                        X509ChainStatusFlags.PartialChain => "the server does not send all intermediate certificates",
                        X509ChainStatusFlags.Revoked => "revoked",
                        _ => s.StatusInformation.Trim()
                    }).Distinct() ?? []);
                    return true; // Alleen kijken; er wordt niets verstuurd.
                }
            },
            // Na de handdruk stoppen we: zo werkt dit ook voor mailservers en andere diensten.
            PlaintextStreamFilter = (context, _) =>
            {
                if (context.PlaintextStream is SslStream ssl && certificate is not null)
                    result = new(certificate, errors, problem, ssl.SslProtocol, ssl.NegotiatedCipherSuite.ToString());
                throw new ProbeDone();
            }
        };
        using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(12) };
        try { using var _ = await http.GetAsync($"https://{(host.Contains(':') ? $"[{host}]" : host)}:{port}/", stop); }
        catch (Exception ex) when (result is not null && !stop.IsCancellationRequested) { _ = ex; }
        catch (HttpRequestException ex) when (ex.HttpRequestError == HttpRequestError.SecureConnectionError || ex.InnerException is AuthenticationException) { }
        catch (HttpRequestException ex) { throw new IOException($"No connection to {host}, port {port}: {ex.InnerException?.Message ?? ex.Message}"); }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested) { throw new IOException($"{host} does not answer on port {port}."); }
        return result;
    }

    private static async Task TlsAsync(ToolRun run)
    {
        var host = ToolRun.HostOf(run.Need("host", "a site"));
        int port = run.Number("port", 1, 65535);
        run.OnRequest($"TLS     {host}:{port}");
        var shake = await ShakeAsync(host, port, SslProtocols.None, run.Route, run.Stop)
            ?? throw new IOException($"{host} did not speak any TLS on port {port} that this PC can handle.");
        var c = shake.Certificate;
        var days = (c.NotAfter - DateTime.Now).TotalDays;
        run.Add("Verdict", shake.Errors == SslPolicyErrors.None ? days < 14 ? $"OK, but expires in {days:0} days" : "OK"
            : string.Join(", ", new[]
            {
                shake.Errors.HasFlag(SslPolicyErrors.RemoteCertificateNameMismatch) ? "NOT FOR THIS NAME" : "",
                shake.Errors.HasFlag(SslPolicyErrors.RemoteCertificateChainErrors) ? $"NOT TRUSTED: {shake.ChainProblem}" : ""
            }.Where(x => x.Length > 0)));
        run.Add("Issued to", c.Subject.Length > 0 ? c.Subject : "(no name)");
        run.Add("Issued by", c.Issuer);
        run.Add("Valid", $"{Day(c.NotBefore)} to {Day(c.NotAfter)} ({(days < 0 ? "expired" : $"{days:0} days left")})");
        run.Add("Names", string.Join(", ", c.Extensions.OfType<X509SubjectAlternativeNameExtension>().SelectMany(x => x.EnumerateDnsNames().Concat(x.EnumerateIPAddresses().Select(a => a.ToString()))).Take(60)));
        run.Add("Key", $"{c.PublicKey.Oid.FriendlyName} {c.GetRSAPublicKey()?.KeySize ?? c.GetECDsaPublicKey()?.KeySize} bits, signature {c.SignatureAlgorithm.FriendlyName}");
        run.Add("SHA-256", c.GetCertHashString(HashAlgorithmName.SHA256));
        run.Add("Connection", $"{shake.Protocol.ToString().Replace("Tls1", "TLS 1.").TrimEnd('.')}, {shake.Cipher}");
#pragma warning disable SYSLIB0039, CS0618 // Oude versies proberen we net om te weten of de server ze nog aanvaardt.
        foreach (var (version, name) in ((SslProtocols, string)[])[(SslProtocols.Tls13, "TLS 1.3"), (SslProtocols.Tls12, "TLS 1.2"), (SslProtocols.Tls11, "TLS 1.1 (outdated)"), (SslProtocols.Tls, "TLS 1.0 (outdated)")])
#pragma warning restore SYSLIB0039, CS0618
        {
            var row = run.Add(name, "…");
            try { row[1] = await ShakeAsync(host, port, version, run.Route, run.Stop) is not null ? "accepted" : "refused, by the server or by Windows"; }
            catch (IOException) { row[1] = "no answer"; }
        }
    }

    private static readonly (string Name, string Why)[] Wanted =
    [
        ("Strict-Transport-Security", "enforces https"), ("Content-Security-Policy", "limits foreign scripts"),
        ("X-Content-Type-Options", "prevents misread files"), ("Referrer-Policy", "limits what other sites see")
    ];

    private static async Task HttpAsync(ToolRun run)
    {
        var text = run.Need("host", "an address");
        if (!text.Contains("://")) text = "https://" + text;
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")) throw new FormatException("Use a web address, such as example.com or https://www.example.com/.");
        using var http = new HttpClient(new SocketsHttpHandler
        {
            AllowAutoRedirect = false, UseCookies = false, UseProxy = run.Route is not null, Proxy = run.Route is null ? null : new WebProxy(run.Route.Address)
        }) { Timeout = TimeSpan.FromSeconds(20) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) FreeW3");
        for (int step = 1; step <= 12; step++)
        {
            run.OnRequest($"GET     {Redactor.Url(uri.AbsoluteUri)}");
            using var response = await http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, run.Stop);
            run.Add($"{step}", $"{(int)response.StatusCode} {response.ReasonPhrase}", uri.AbsoluteUri);
            foreach (var h in response.Headers.Concat(response.Content.Headers))
                foreach (var value in h.Value) run.Add("", h.Key, Redactor.Header(h.Key, value));
            if ((int)response.StatusCode is >= 300 and < 400 && response.Headers.Location is { } location)
            {
                uri = new Uri(uri, location);
                if (uri.Scheme is "http" or "https") continue;
                run.Say($"Redirects to something other than a site: {uri.Scheme}.");
                return;
            }
            foreach (var (name, why) in Wanted)
                if (!response.Headers.Contains(name)) run.Add("", name, $"missing ({why})");
            run.Say($"Ends after {step - 1} redirects at {uri.Host}{(uri.Scheme == "http" ? ", without encryption" : "")}.");
            return;
        }
        run.Say("Stopped after 12 redirects: this site sends you around in circles.");
    }

    private static async Task ScoreAsync(ToolRun run)
    {
        var host = ToolRun.HostOf(run.Need("host", "a site"));
        var url = $"https://observatory-api.mdn.mozilla.net/api/v2/scan?host={Uri.EscapeDataString(host)}";
        run.OnRequest($"POST    {url}");
        run.Say("Scanning…");
        using var http = run.Http();
        using var response = await http.PostAsync(url, null, run.Stop);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(run.Stop));
        var r = json.RootElement;
        string Get(string key) => r.TryGetProperty(key, out var v) && v.ValueKind is not (JsonValueKind.Null or JsonValueKind.Object) ? v.ToString() : "";
        if (Get("grade").Length == 0) throw new IOException($"MDN could not scan this site. {Get("message")}{Get("error")}");
        run.Add("Grade", Get("grade"));
        run.Add("Score", $"{Get("score")} (100 is good, bonus points can add more)");
        run.Add("Tests", $"{Get("tests_passed")} of {Get("tests_quantity")} passed");
        run.Add("Scanned", Get("scanned_at"));
        run.Add("Details", Get("details_url"));
        run.Say("Done.");
    }

    // ---- Wie zit erachter ----

    private static async Task WhoisAsync(ToolRun run)
    {
        var text = run.Need("host", "a domain, IP address or AS number");
        string kind, name;
        if (text.StartsWith("AS", StringComparison.OrdinalIgnoreCase) && uint.TryParse(text[2..], out uint number)) (kind, name) = ("autnum", $"{number}");
        else
        {
            name = ToolRun.HostOf(text);
            kind = IPAddress.TryParse(name, out _) ? "ip" : "domain";
            if (kind == "domain") name = Domains.Registrable(name);
        }
        var url = $"https://rdap.org/{kind}/{name}";
        run.OnRequest($"GET     {url}");
        using (var http = run.Http())
        using (var response = await http.GetAsync(url, run.Stop))
        {
            if (response.IsSuccessStatusCode)
            {
                using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(run.Stop));
                foreach (var (part, value) in Rdap(json.RootElement)) run.Add(part, value);
                run.Say($"Answer from {response.RequestMessage!.RequestUri!.Host}.");
                return;
            }
            if (response.StatusCode == HttpStatusCode.TooManyRequests) throw new IOException("Too many questions in a short time. Try again in a minute.");
        }
        if (run.Route is not null) throw new IOException($"There is no RDAP answer for {name}. The old Whois cannot go through the VPN; turn it off first if you want that.");
        var server = "whois.iana.org";
        for (int i = 0; i < 2; i++)
        {
            run.OnRequest($"WHOIS   {server} {name}");
            var answer = await WhoisLinesAsync(server, name, run.Stop);
            var next = answer.FirstOrDefault(l => l.StartsWith("refer:", StringComparison.OrdinalIgnoreCase))?[6..].Trim();
            if (i == 0 && next is not null) { server = next; continue; }
            var section = "";
            foreach (var line in answer.Where(l => l.Trim().Length > 0 && l[0] is not ('%' or '#' or '>')).Take(200))
            {
                int colon = line.IndexOf(':');
                var value = colon < 0 ? line.Trim() : line[(colon + 1)..].Trim();
                if (colon > 0 && value.Length == 0) { section = line[..colon].Trim(); continue; }
                run.Add(colon < 0 ? section : line[..colon].Trim(), value);
            }
            break;
        }
        run.Say($"Answer from {server}.");
    }

    private static async Task<List<string>> WhoisLinesAsync(string server, string name, CancellationToken stop)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        limit.CancelAfter(TimeSpan.FromSeconds(12));
        try
        {
            using var tcp = new TcpClient();
            await tcp.ConnectAsync(server, 43, limit.Token);
            await tcp.GetStream().WriteAsync(Encoding.ASCII.GetBytes(name + "\r\n"), limit.Token);
            using var reader = new StreamReader(tcp.GetStream(), Encoding.UTF8);
            var lines = new List<string>();
            while (lines.Count < 1000 && await reader.ReadLineAsync(limit.Token) is { } line) lines.Add(line);
            return lines;
        }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException && !stop.IsCancellationRequested) { throw new IOException($"{server} does not respond."); }
    }

    public static List<(string, string)> Rdap(JsonElement r)
    {
        var rows = new List<(string, string)>();
        string Text(JsonElement e, string key) => e.TryGetProperty(key, out var v) && v.ValueKind is JsonValueKind.String or JsonValueKind.Number ? v.ToString() : "";
        IEnumerable<JsonElement> Items(JsonElement e, string key) => e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Array ? v.EnumerateArray() : [];
        void Add(string part, string value) { if (value.Length > 0) rows.Add((part, value)); }
        Add("Name", Text(r, "ldhName"));
        Add("Network", Text(r, "name"));
        Add("Property", Text(r, "handle"));
        if (Text(r, "startAddress").Length > 0) Add("Range", $"{Text(r, "startAddress")} – {Text(r, "endAddress")}");
        Add("Country", IpPlaces.CountryName(Text(r, "country")));
        foreach (var e in Items(r, "events"))
        {
            var what = Text(e, "eventAction") switch { "registration" => "Registered", "expiration" => "Expires", "last changed" => "Changed", _ => "" };
            if (what.Length > 0) Add(what, DateTime.TryParse(Text(e, "eventDate"), out var d) ? Day(d) : Text(e, "eventDate"));
        }
        Add("State", string.Join(", ", Items(r, "status").Select(s => s.ToString())));
        void Entities(JsonElement of)
        {
            foreach (var e in Items(of, "entities"))
            {
                var roles = string.Join(", ", Items(e, "roles").Select(x => x.ToString() switch
                {
                    "registrar" => "Registrar", "registrant" => "Holder", "abuse" => "Report abuse", "technical" => "Technical contact", "administrative" => "Administrative contact", var other => other
                }));
                var facts = new List<string>();
                if (e.TryGetProperty("vcardArray", out var card) && card.ValueKind == JsonValueKind.Array && card.GetArrayLength() > 1)
                    foreach (var p in card[1].EnumerateArray())
                        if (p.ValueKind == JsonValueKind.Array && p.GetArrayLength() > 3 && p[0].ToString() is "fn" or "email" or "tel" or "org" && p[3].ValueKind == JsonValueKind.String && p[3].ToString().Length > 0) facts.Add(p[3].ToString().Replace("tel:", ""));
                Add(roles.Length > 0 ? roles : "Contact", string.Join(", ", facts.Distinct()));
                Entities(e);
            }
        }
        Entities(r);
        Add("Nameservers", string.Join(", ", Items(r, "nameservers").Select(n => Text(n, "ldhName").ToLowerInvariant())));
        if (r.TryGetProperty("secureDNS", out var dnssec) && dnssec.TryGetProperty("delegationSigned", out var signed)) Add("DNSSEC", signed.ValueKind == JsonValueKind.True ? "yes" : "no");
        return rows;
    }

    private static async Task NetworkAsync(ToolRun run)
    {
        var ip = await run.ResolveAsync(ToolRun.HostOf(run.Need("host", "a name or IP address")));
        if (Subnet.IsPrivate(ip)) throw new FormatException($"{ip} is a local address and belongs to your own network.");
        async Task<JsonElement> Ask(string what, string resource)
        {
            using var json = JsonDocument.Parse(await run.GetAsync($"https://stat.ripe.net/data/{what}/data.json?resource={Uri.EscapeDataString(resource)}&sourceapp=transparentbrowser"));
            return json.RootElement.GetProperty("data").Clone();
        }
        run.Add("IP address", ip.ToString());
        var info = await Ask("network-info", ip.ToString());
        run.Add("Block", info.GetProperty("prefix").ToString());
        foreach (var asn in info.GetProperty("asns").EnumerateArray())
            run.Add("Network", $"AS{asn}, {(await Ask("as-overview", $"AS{asn}")).GetProperty("holder")}");
        run.Add("Report abuse", string.Join(", ", (await Ask("abuse-contact-finder", ip.ToString())).GetProperty("abuse_contacts").EnumerateArray().Select(x => x.ToString())));
        run.Say("Data from RIPEstat (RIPE NCC).");
    }

    private static async Task PlacesAsync(ToolRun run)
    {
        run.Say("Loading list…");
        var places = await run.Places!();
        if (run["host"].Length > 0)
        {
            var ip = await run.ResolveAsync(ToolRun.HostOf(run["host"]));
            run.Add("IP address", ip.ToString());
            run.Add("Country", Subnet.IsPrivate(ip) ? "local network" : IpPlaces.CountryName(places.Country(ip)));
            run.Add("Provider", places.Provider(ip));
        }
        run.Say($"List of {Day(places.Date)}. {IpPlaces.Credit}.");
    }

    // ---- Privacy ----

    private static async Task PasswordAsync(ToolRun run)
    {
        var password = run.Raw("password");
        if (password.Length == 0) throw new FormatException("Enter a password first.");
        var hash = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(password)));
        using var http = run.Http();
        http.DefaultRequestHeaders.Add("Add-Padding", "true"); // Ook de grootte van het antwoord verraadt dan niets.
        run.OnRequest($"GET     https://api.pwnedpasswords.com/range/{hash[..5]}");
        var count = PwnedCount(await http.GetStringAsync($"https://api.pwnedpasswords.com/range/{hash[..5]}", run.Stop), hash[5..]);
        run.Add(count > 0 ? $"LEAKED: seen {count.ToString("N0", Numbers)} times in data breaches. Never use this password anywhere again." : "Not found in known data breaches. That does not mean it is a strong password.");
    }

    public static long PwnedCount(string answer, string rest) => answer.Split('\n')
        .Select(l => l.Trim().Split(':')).Where(p => p.Length == 2 && p[0].Equals(rest, StringComparison.OrdinalIgnoreCase)).Select(p => long.Parse(p[1])).FirstOrDefault();

    private static async Task LeakAsync(ToolRun run)
    {
        bool vpn = run.Route is not null;
        async Task<string> Try(Func<Task<string>> ask)
        {
            try { return (await ask()).Trim(); }
            catch (Exception ex) when (!run.Stop.IsCancellationRequested && ex is HttpRequestException or IOException or OperationCanceledException or JsonException or KeyNotFoundException or TimeoutException) { return ""; }
        }
        static string Resolver(string json) => JsonDocument.Parse(json).RootElement.GetProperty("dns") is var d ? $"{d.GetProperty("ip")} ({d.GetProperty("geo")})" : "";
        string DnsUrl() => $"http://{RandomNumberGenerator.GetString("abcdefghijklmnopqrstuvwxyz0123456789", 32)}.edns.ip-api.com/json";
        static string OnlyIp(string text) => IPAddress.TryParse(text, out var ip) ? ip.ToString() : "";

        var direct = new Dictionary<string, string>();
        async Task Compare(string name, Func<Task<string>> browser, Func<Task<string>>? without)
        {
            var row = run.Add(name, "…", "", "");
            var (a, b) = (await Try(browser), without is null ? direct.GetValueOrDefault(name, "") : await Try(without));
            direct[name] = b;
            (row[1], row[2]) = (a.Length > 0 ? a : "none", without is null ? "" : b.Length > 0 ? b : "none");
            row[3] = Verdict(vpn, a, b);
            // Een DNS-dienst heeft veel servers: een ander adres bij dezelfde provider is dus geen geruststelling.
            if (row[3] == "no leak" && name == "DNS server" && SameProvider(a, b))
                row[3] = "possible leak: same DNS provider as without VPN";
        }
        await Compare("Public IPv4 address", async () => OnlyIp(await run.BrowserText!("https://api.ipify.org/", run.Stop)), async () => OnlyIp(await run.GetAsync("https://api.ipify.org/", direct: true)));
        await Compare("Public IPv6 address", async () => OnlyIp(await run.BrowserText!("https://api6.ipify.org/", run.Stop)), async () => OnlyIp(await run.GetAsync("https://api6.ipify.org/", direct: true)));
        await Compare("DNS server", async () => Resolver(await run.BrowserText!(DnsUrl(), run.Stop)), async () => Resolver(await run.GetAsync(DnsUrl(), direct: true)));

        var rtc = run.Add("WebRTC", "…", "", "");
        var found = await run.BrowserWebRtc!(run.Stop);
        var open = found.Where(f => IPAddress.TryParse(f, out var ip) && !Subnet.IsPrivate(ip)).ToList();
        rtc[1] = found.Length == 0 ? "no addresses" : string.Join(", ", found);
        rtc[3] = !vpn ? "VPN is off" : open.Any(direct.ContainsValue) ? "LEAK: shows your real address" : "no leak";
        run.Say(vpn ? "Done." : "The VPN is off, so both columns should be the same. Turn on the VPN and test again to find leaks.");
    }

    /// <summary>Vergelijkt "1.2.3.4 (Belgium - Proximus NV)" op land en het eerste woord van de provider; dezelfde provider staat soms anders gespeld.</summary>
    public static bool SameProvider(string a, string b)
    {
        static string Key(string x) => System.Text.RegularExpressions.Regex.Match(x, @"\((.+? - [^\s,)]+)") is { Success: true } m ? m.Groups[1].Value.ToLowerInvariant() : "";
        return Key(a).Length > 0 && Key(a) == Key(b);
    }

    public static string Verdict(bool vpn, string browser, string without) =>
        !vpn ? "VPN is off" : browser.Length == 0 ? "no leak" : without.Length == 0 ? "cannot be compared" : browser == without ? "LEAK: same as without VPN" : "no leak";
}
