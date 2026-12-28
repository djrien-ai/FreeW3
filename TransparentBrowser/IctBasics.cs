namespace TransparentBrowser;

/// <summary>Wat er over de zichtbare site bekend is op het moment van de uitleg.</summary>
public sealed record SiteFacts(string Host, bool Https, int Cookies = 0, int Blocked = 0, bool AdBlock = true, bool ThirdPartyBlocked = true, bool Vpn = false);

public sealed record Lesson(string Id, string Title, Func<SiteFacts, string> Text);

/// <summary>Korte uitleg in gewone taal boven de pagina, met cijfers van de site die je bekijkt. Elk onderwerp heeft een langere versie op de pagina ICT-basics.</summary>
public static class IctBasics
{
    public static readonly Lesson Unsafe = new("https", "NO HTTPS", f =>
        $"Careful: your connection to {f.Host} is not encrypted. Anyone on the same network can read along. Do not enter passwords or card details here.");

    public static readonly Lesson[] All =
    [
        new("https", "HTTPS ENCRYPTION", f => !f.Https ? $"{f.Host} is your own PC. Nothing goes over the network, so encryption is not needed here."
            : $"Your connection to {f.Host} is encrypted. Others on the same network cannot read along. It does not tell you whether the site itself can be trusted."),
        new("dns", "DNS", f => f.Vpn
            ? $"To find {f.Host}, its IP address was needed first. That lookup is called DNS. With your VPN on it goes through the tunnel, so your provider does not see it."
            : $"To find {f.Host}, your PC first asked a DNS server, a kind of phone book, for the IP address. So that server knows which sites you visit."),
        new("cookies", "COOKIES", f => (f.Cookies == 0 ? $"{f.Host} currently keeps no cookies with you." : $"{f.Host} keeps {f.Cookies} {(f.Cookies == 1 ? "cookie" : "cookies")} on your PC, for example to keep you signed in.")
            + (f.ThirdPartyBlocked ? " FreeW3 blocks cookies from other sites on this page." : " Cookies from other sites are currently allowed on this page.")),
        new("trackers", "TRACKERS", f => !f.AdBlock ? "Trackers follow you from site to site to build a profile. The ad blocker is off here, so they are not stopped now."
            : f.Blocked > 0 ? $"FreeW3 stopped {f.Blocked} {(f.Blocked == 1 ? "ad or tracker" : "ads and trackers")} on this page. Trackers follow you from site to site to build a profile."
            : "Trackers follow you from site to site to build a profile. On this page there has been nothing to stop so far."),
        new("adres", "READING THE ADDRESS", f => $"Look at the part right before the first /: here that is {f.Host}. On a fake site the familiar name is often in another place, such as yourbank.example.com."),
        new("ip", "IP ADDRESS", f => f.Vpn
            ? $"{f.Host} sees the IP address of your VPN, not that of your own connection."
            : $"{f.Host} sees the IP address of your internet connection. That reveals your provider and roughly your region, but not your name or street."),
        new("headers", "HEADERS", f => $"On every visit your browser sends some data to {f.Host}, such as your language and the type of browser. In Pro Mode you can read it yourself."),
        new("cache", "CACHE", f => $"Your PC keeps parts of {f.Host}, such as photos, so the page opens faster next time. Old parts are sometimes why a site looks odd.")
    ];

    /// <summary>Een onveilige verbinding gaat altijd voor; anders elke site het volgende onderwerp.</summary>
    public static Lesson For(SiteFacts facts, int turn) =>
        !facts.Https && !(facts.Host is "localhost" or "[::1]" || facts.Host.StartsWith("127.")) ? Unsafe : All[(turn % All.Length + All.Length) % All.Length];
}
