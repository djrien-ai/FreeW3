using System.Text;
using System.Text.RegularExpressions;

namespace TransparentBrowser;

[Flags]
public enum RequestType
{
    None = 0,
    Script = 1, Image = 2, Stylesheet = 4, Font = 8, Media = 16, Xhr = 32,
    Subdocument = 64, WebSocket = 128, Ping = 256, Object = 512, Other = 1024,
    // Alleen van toepassing als het filter ze uitdrukkelijk noemt:
    Document = 2048, Popup = 4096, ElemHide = 8192, GenericHide = 16384, GenericBlock = 32768,
    Default = Script | Image | Stylesheet | Font | Media | Xhr | Subdocument | WebSocket | Ping | Object | Other
}

/// <summary>
/// Eigen adblocker die de filtersyntaxis van Adblock Plus/EasyList leest: blokkeerregels (||advertentie.be^),
/// uitzonderingen (@@) en verbergregels (##.reclame). Filters met onbekende opties worden overgeslagen,
/// omdat ze anders te veel zouden blokkeren.
/// </summary>
public sealed class FilterEngine
{
    private readonly FilterIndex _block = new(), _important = new(), _allow = new(), _pageAllow = new();
    private readonly FilterIndex _redirect = new(), _noRedirect = new();
    private readonly CosmeticIndex _cosmetic = new();
    private readonly ScriptIndex _scripts = new();

    public int NetworkCount { get; private set; }
    public int CosmeticCount { get; private set; }
    public int ScriptCount => _scripts.Count;
    public int SkippedCount { get; private set; }
    /// <summary>Elke regel die we begrijpen, ook een uitzondering of een badfilter.</summary>
    public int UnderstoodCount { get; private set; }

    public static FilterEngine Load(IEnumerable<string> lists) => Load(lists.Select(l => (l, false)));

    /// <param name="lists">Trusted: een lijst van uBlock Origin zelf. Alleen die mag de krachtigste scripts gebruiken.</param>
    public static FilterEngine Load(IEnumerable<(string Text, bool Trusted)> lists)
    {
        var engine = new FilterEngine();
        var all = lists.Select(l => (Lines: FilterConditions.Read(l.Text).ToList(), l.Trusted)).ToList();
        // Een regel met badfilter schakelt precies die ene andere regel uit, in welke lijst die ook staat.
        var bad = all.SelectMany(l => l.Lines).Where(IsBadFilter).Select(Normal).ToHashSet();
        foreach (var (lines, trusted) in all)
            foreach (var line in lines)
                if (IsBadFilter(line)) engine.UnderstoodCount++;
                else if (bad.Count == 0 || !bad.Contains(Normal(line))) engine.Add(line, trusted);
        return engine;
    }

    /// <summary>Alleen als optie: in een adres of een script is het een gewoon woord.</summary>
    private static bool IsBadFilter(string line) =>
        line.Contains("badfilter") && line[0] != '!' && CosmeticIndex.FindMarker(line, out _) < 0 && line.LastIndexOf('$') is >= 0 and var at && line[(at + 1)..].Split(',').Contains("badfilter");

    /// <summary>Dezelfde regel met de opties in een vaste volgorde, zonder badfilter.</summary>
    private static string Normal(string line)
    {
        int at = line.LastIndexOf('$');
        if (at < 0 || line.Contains("##")) return line;
        var options = line[(at + 1)..].Split(',').Where(o => o != "badfilter").Order(StringComparer.Ordinal).ToList();
        return options.Count == 0 ? line[..at] : $"{line[..at]}${string.Join(',', options)}";
    }

    /// <summary>True als het verzoek als reclame of tracker geblokkeerd moet worden.</summary>
    public bool ShouldBlock(string url, string? pageUrl, RequestType type, string method = "GET") => Decide(url, pageUrl, type, method).Block;

    /// <summary>Redirect: een onschuldig bestand dat de site in de plaats krijgt, want sommige sites haperen als hun script er niet is.</summary>
    public (bool Block, string? Redirect, bool Trusted) Decide(string url, string? pageUrl, RequestType type, string method = "GET")
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https" or "ws" or "wss"))
            return default;
        var page = HostOf(pageUrl);
        var request = new FilterRequest(uri, page, type, method);

        if (_important.Match(request) is not null) return Replaced(request);
        var hit = _block.Match(request);
        if (hit is null) return default;
        if (pageUrl is not null)
        {
            if (PageAllows(pageUrl, RequestType.Document)) return default;
            if (hit.IsGeneric && PageAllows(pageUrl, RequestType.GenericBlock)) return default;
        }
        return _allow.Match(request) is null ? Replaced(request) : default;
    }

    private (bool, string?, bool) Replaced(FilterRequest request)
    {
        var no = _noRedirect.MatchAll(request).ToList();
        if (no.Any(f => f.Redirect!.Length == 0)) return (true, null, false);
        var best = _redirect.MatchAll(request).Where(f => no.All(n => n.Redirect != f.Redirect)).MaxBy(f => f.Priority);
        return (true, best?.Redirect, best?.Trusted == true);
    }

    /// <summary>De scripts die op deze site nodig zijn tegen hardnekkige reclame.</summary>
    public List<string[]> ScriptsFor(string pageUrl) => HostOf(pageUrl) is { } host && !PageAllows(pageUrl, RequestType.Document) ? _scripts.For(host) : [];

    /// <summary>Verbergregels die verder kijken dan css kan, bijvoorbeeld naar de tekst. De pagina voert ze zelf uit.</summary>
    public List<string> Procedures(string pageUrl) => HostOf(pageUrl) is { } host && !PageAllows(pageUrl, RequestType.Document) && !PageAllows(pageUrl, RequestType.ElemHide) ? _cosmetic.Procedures(host) : [];

    /// <summary>CSS die reclameblokken verbergt, voor de klassen en id's die op de pagina voorkomen.</summary>
    public string HidingCss(string pageUrl, IReadOnlyCollection<string> classes, IReadOnlyCollection<string> ids, bool first)
    {
        var host = HostOf(pageUrl);
        if (host is null || PageAllows(pageUrl, RequestType.Document) || PageAllows(pageUrl, RequestType.ElemHide)) return "";
        var css = new StringBuilder();
        foreach (var selector in _cosmetic.Select(host, classes, ids, first, !PageAllows(pageUrl, RequestType.GenericHide)))
            css.Append(selector.EndsWith('}') ? selector : selector + "{display:none!important}").Append('\n'); // Per selector: één ongeldige breekt de rest niet.
        return css.ToString();
    }

    private bool PageAllows(string pageUrl, RequestType type) =>
        Uri.TryCreate(pageUrl, UriKind.Absolute, out var uri)
        && _pageAllow.Match(new FilterRequest(uri, uri.Host, type)) is not null;

    private static string? HostOf(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Host.Length > 0 ? uri.IdnHost.ToLowerInvariant() : null;

    /// <summary>Een eigen regel die meteen geldt.</summary>
    public void AddOwn(string line) => Add(line);

    private void Add(string line, bool trusted = false)
    {
        if (line.Length < 3 || line[0] == '!' || line.StartsWith("[Adblock", StringComparison.OrdinalIgnoreCase)) return;

        int hash = CosmeticIndex.FindMarker(line, out var marker);
        if (hash >= 0)
        {
            var rest = line[(hash + marker.Length)..];
            if (rest.StartsWith("+js(")) { if (marker is not ("##" or "#@#") || !_scripts.Add(line[..hash], marker == "#@#", rest, trusted)) SkippedCount++; else UnderstoodCount++; }
            else if (_cosmetic.Add(line[..hash], marker, rest)) { CosmeticCount++; UnderstoodCount++; }
            else SkippedCount++;
            return;
        }

        if (line.Contains("##") || line.Contains("#@#")) { SkippedCount++; return; } // Een regel voor één pagina van een site: die kennen we niet.
        bool exception = line.StartsWith("@@");
        var filter = NetworkFilter.Parse(exception ? line[2..] : line);
        if (filter is null) { SkippedCount++; return; }
        NetworkCount++;
        filter.Trusted = trusted;
        if (filter.Redirect is not null)
        {
            (exception ? _noRedirect : _redirect).Add(filter);
            if (exception || filter.RedirectOnly) return;
        }

        const RequestType pageLevel = RequestType.Document | RequestType.ElemHide | RequestType.GenericHide | RequestType.GenericBlock;
        if (exception)
        {
            if ((filter.Types & pageLevel) != 0) _pageAllow.Add(filter);
            if ((filter.Types & ~pageLevel) != 0) _allow.Add(filter);
        }
        else (filter.Important ? _important : _block).Add(filter);
    }
}

public sealed class FilterRequest
{
    public readonly string Url, LowerUrl;
    public readonly string? PageHost;
    public readonly RequestType Type;
    public readonly bool ThirdParty;
    public readonly string Host, Method;
    public readonly int HostStart, HostEnd;
    public readonly List<uint> Tokens = new();

    public FilterRequest(Uri uri, string? pageHost, RequestType type, string method = "GET")
    {
        (Host, Method) = (uri.IdnHost.ToLowerInvariant(), method.ToLowerInvariant());
        Url = uri.AbsoluteUri;
        LowerUrl = Url.ToLowerInvariant();
        PageHost = pageHost;
        Type = type;
        ThirdParty = pageHost is not null && Domains.Registrable(uri.IdnHost.ToLowerInvariant()) != Domains.Registrable(pageHost);
        HostStart = LowerUrl.IndexOf("://", StringComparison.Ordinal) + 3;
        int at = LowerUrl.IndexOf('@', HostStart);
        int end = LowerUrl.IndexOfAny(['/', '?', '#'], HostStart);
        HostEnd = end < 0 ? LowerUrl.Length : end;
        if (at >= 0 && at < HostEnd) HostStart = at + 1;

        for (int i = 0; i < LowerUrl.Length;)
        {
            if (!FilterIndex.IsTokenChar(LowerUrl[i])) { i++; continue; }
            int start = i;
            while (i < LowerUrl.Length && FilterIndex.IsTokenChar(LowerUrl[i])) i++;
            Tokens.Add(FilterIndex.Hash(LowerUrl.AsSpan(start, i - start)));
        }
    }
}

public sealed class NetworkFilter
{
    private static readonly Dictionary<string, RequestType> TypeNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["script"] = RequestType.Script, ["image"] = RequestType.Image, ["stylesheet"] = RequestType.Stylesheet,
        ["css"] = RequestType.Stylesheet, ["font"] = RequestType.Font, ["media"] = RequestType.Media,
        ["xmlhttprequest"] = RequestType.Xhr, ["xhr"] = RequestType.Xhr, ["subdocument"] = RequestType.Subdocument,
        ["frame"] = RequestType.Subdocument, ["websocket"] = RequestType.WebSocket, ["ping"] = RequestType.Ping,
        ["beacon"] = RequestType.Ping, ["object"] = RequestType.Object, ["other"] = RequestType.Other,
        ["document"] = RequestType.Document, ["doc"] = RequestType.Document, ["popup"] = RequestType.Popup,
        ["elemhide"] = RequestType.ElemHide, ["ehide"] = RequestType.ElemHide,
        ["generichide"] = RequestType.GenericHide, ["ghide"] = RequestType.GenericHide,
        ["genericblock"] = RequestType.GenericBlock, ["popunder"] = RequestType.Popup, ["all"] = RequestType.Default | RequestType.Document | RequestType.Popup
    };

    private string[] _parts = [];
    private bool _hostAnchor, _startAnchor, _endAnchor, _matchCase;
    private bool? _thirdParty;
    private string[] _include = [], _exclude = [], _deny = [], _to = [], _notTo = [], _methods = [];
    private bool? _otherHost;
    private string? _regexText;
    private Regex? _regex;

    public RequestType Types { get; private set; } = RequestType.Default;
    public bool Important { get; private set; }

    /// <summary>De naam van het vervangbestand. Leeg bij een uitzondering die alle vervanging verbiedt.</summary>
    public string? Redirect { get; private set; }
    public int Priority { get; private set; }
    /// <summary>redirect-rule: vervangt alleen wat een andere regel al tegenhoudt.</summary>
    public bool RedirectOnly { get; private set; }
    public bool Trusted { get; set; }
    public bool IsGeneric => _include.Length == 0;
    public List<string> TokenCandidates { get; } = new();

    public static NetworkFilter? Parse(string text)
    {
        var filter = new NetworkFilter();
        string pattern = text;
        int slash = text.LastIndexOf('/');
        bool regex = text.StartsWith('/') && slash > 0
                     && (slash == text.Length - 1 || text[slash + 1] == '$') && text.Length > 2
                     && Regex.IsMatch(text[1..slash], @"[\\^$*+?()\[\]{}|]");
        int dollar = regex ? (slash == text.Length - 1 ? -1 : slash + 1) : text.LastIndexOf('$');
        if (dollar >= 0 && dollar < text.Length - 1)
        {
            if (!filter.ParseOptions(text[(dollar + 1)..])) return null;
            pattern = text[..dollar];
        }

        if (regex)
        {
            filter._regexText = pattern[1..^1];
            return filter;
        }
        if (pattern.Any(c => c > 127)) return null;
        if (pattern.StartsWith("||")) { filter._hostAnchor = true; pattern = pattern[2..]; }
        else if (pattern.StartsWith('|')) { filter._startAnchor = true; pattern = pattern[1..]; }
        if (pattern.EndsWith('|')) { filter._endAnchor = true; pattern = pattern[..^1]; }
        if (!filter._matchCase) pattern = pattern.ToLowerInvariant();

        filter.CollectTokens(pattern.ToLowerInvariant());
        filter._parts = pattern.Split('*');
        // Een leeg patroon zonder beperking zou alles blokkeren.
        bool empty = filter._parts.All(p => p.Length == 0);
        if (empty && filter._include.Length == 0 && filter.Types == RequestType.Default) return null;
        return filter;
    }

    private bool ParseOptions(string options)
    {
        RequestType include = 0, exclude = 0;
        foreach (var raw in options.Split(','))
        {
            var option = raw.Trim();
            bool negated = option.StartsWith('~');
            var name = negated ? option[1..] : option;
            if (TypeNames.TryGetValue(name, out var type))
            {
                if (negated) exclude |= type; else include |= type;
                continue;
            }
            switch (name.ToLowerInvariant())
            {
                case "third-party" or "3p": _thirdParty = !negated; break;
                case "first-party" or "1p": _thirdParty = negated; break;
                case "match-case": _matchCase = true; break;
                case "important": Important = true; break;
                case var n when n.StartsWith("domain=") || n.StartsWith("from="):
                    var domains = n[(n.IndexOf('=') + 1)..].Split('|', StringSplitOptions.RemoveEmptyEntries);
                    if (domains.Any(d => d.StartsWith('/'))) return false;
                    _include = domains.Where(d => d[0] != '~').ToArray();
                    _exclude = domains.Where(d => d[0] == '~').Select(d => d[1..]).ToArray();
                    break;
                case "strict3p" or "strict-third-party": _otherHost = !negated; break;
                case "strict1p" or "strict-first-party": _otherHost = negated; break;
                case "_____" or "" or "badfilter": break; // Een streepje dat het einde van de opties duidelijk maakt.
                case "empty": Redirect = "empty"; break;
                case "mp4": Redirect = "noop-1s.mp4"; break;
                case var n when n.StartsWith("reason="): break;
                case var n when n.StartsWith("denyallow="): _deny = n[10..].Split('|', StringSplitOptions.RemoveEmptyEntries); break;
                case var n when n.StartsWith("to="):
                    var places = n[3..].Split('|', StringSplitOptions.RemoveEmptyEntries);
                    if (places.Any(p => p.StartsWith('/'))) return false;
                    (_to, _notTo) = (places.Where(p => p[0] != '~').ToArray(), places.Where(p => p[0] == '~').Select(p => p[1..]).ToArray());
                    break;
                case var n when n.StartsWith("method="):
                    _methods = n[7..].Split('|', StringSplitOptions.RemoveEmptyEntries);
                    if (_methods.Any(m => m[0] == '~')) return false;
                    break;
                case "redirect" or "redirect-rule" or "rewrite": (Redirect, RedirectOnly) = ("", true); break;
                case var n when n.StartsWith("redirect=") || n.StartsWith("redirect-rule=") || n.StartsWith("rewrite="):
                    var value = option[(option.IndexOf('=') + 1)..];
                    int colon = value.LastIndexOf(':');
                    if (colon > 0 && int.TryParse(value[(colon + 1)..], out int priority)) (Priority, value) = (priority, value[..colon]);
                    (Redirect, RedirectOnly) = (value, n.StartsWith("redirect-rule="));
                    break;
                default: return false;
            }
        }
        if (include != 0) Types = include;
        Types &= ~exclude;
        return Types != 0;
    }

    private void CollectTokens(string pattern)
    {
        for (int i = 0; i < pattern.Length;)
        {
            if (!FilterIndex.IsTokenChar(pattern[i])) { i++; continue; }
            int start = i;
            while (i < pattern.Length && FilterIndex.IsTokenChar(pattern[i])) i++;
            // Alleen hele woorden: aan de rand of naast * kan het woord in de URL langer zijn.
            bool left = start > 0 ? pattern[start - 1] != '*' : _hostAnchor || _startAnchor;
            bool right = i < pattern.Length ? pattern[i] != '*' : _endAnchor;
            if (left && right) TokenCandidates.Add(pattern[start..i]);
        }
    }

    public bool Matches(FilterRequest request)
    {
        if ((Types & request.Type) == 0) return false;
        if (_methods.Length > 0 && !_methods.Contains(request.Method)) return false;
        if (_otherHost is { } other && request.PageHost is not null && other == (request.Host == request.PageHost)) return false;
        if (_deny.Length > 0 && Domains.BestMatch(_deny, request.Host) > 0) return false;
        if (_to.Length > 0 && Domains.BestMatch(_to, request.Host) <= Domains.BestMatch(_notTo, request.Host) || _to.Length == 0 && _notTo.Length > 0 && Domains.BestMatch(_notTo, request.Host) > 0) return false;
        if (_thirdParty is { } third && third != request.ThirdParty) return false;
        if (_include.Length > 0 || _exclude.Length > 0)
        {
            // Het meest specifieke domein wint: domain=a.be|~forum.a.be
            int yes = Domains.BestMatch(_include, request.PageHost), no = Domains.BestMatch(_exclude, request.PageHost);
            if (_include.Length > 0 ? yes <= no || yes == 0 : no > 0) return false;
        }
        return _regexText is not null ? MatchesRegex(request.Url) : MatchesPattern(request);
    }

    private bool MatchesRegex(string url)
    {
        try
        {
            _regex ??= new Regex(_regexText!, (_matchCase ? 0 : RegexOptions.IgnoreCase) | RegexOptions.CultureInvariant,
                TimeSpan.FromMilliseconds(50));
            return _regex.IsMatch(url);
        }
        catch (Exception ex) when (ex is ArgumentException or RegexMatchTimeoutException)
        {
            return false;
        }
    }

    private bool MatchesPattern(FilterRequest request)
    {
        var url = _matchCase ? request.Url : request.LowerUrl;
        if (_startAnchor) return MatchFrom(url, 0);
        if (!_hostAnchor)
        {
            return MatchParts(url, 0, 0);
        }
        for (int i = request.HostStart; i < request.HostEnd; i++)
            if ((i == request.HostStart || url[i - 1] == '.') && MatchFrom(url, i)) return true;
        return false;
    }

    private bool MatchFrom(string url, int start)
    {
        int end = MatchAt(url, start, _parts[0]);
        if (end < 0) return false;
        if (_parts.Length == 1) return !_endAnchor || end >= url.Length;
        return MatchParts(url, end, 1);
    }

    private bool MatchParts(string url, int pos, int index)
    {
        for (; index < _parts.Length; index++)
        {
            var part = _parts[index];
            bool last = index == _parts.Length - 1;
            if (part.Length == 0) { if (last) return true; continue; }
            int found = -1;
            for (int i = pos; i <= url.Length; i++)
            {
                int end = MatchAt(url, i, part);
                if (end < 0 || (last && _endAnchor && end < url.Length)) continue;
                found = end;
                break;
            }
            if (found < 0) return false;
            pos = found;
        }
        return true;
    }

    private static int MatchAt(string url, int pos, string part)
    {
        for (int i = 0; i < part.Length; i++, pos++)
        {
            char c = part[i];
            if (pos >= url.Length) return c == '^' && i == part.Length - 1 ? url.Length : -1;
            if (c == '^' ? !IsSeparator(url[pos]) : c != url[pos]) return -1;
        }
        return pos;
    }

    private static bool IsSeparator(char c) => !(char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.' or '%') && c < 128;
}

/// <summary>Zoekt snel: elk filter staat onder één woord uit zijn patroon, zodat per verzoek maar enkele filters getest worden.</summary>
public sealed class FilterIndex
{
    private readonly Dictionary<uint, List<NetworkFilter>> _buckets = new();
    private readonly List<NetworkFilter> _rest = new();
    private static readonly HashSet<string> TooCommon = ["http", "https", "www", "com", "net", "org"];

    public static bool IsTokenChar(char c) => char.IsAsciiLetterOrDigit(c) || c == '%';

    public static uint Hash(ReadOnlySpan<char> text)
    {
        uint hash = 2166136261;
        foreach (char c in text) hash = (hash ^ c) * 16777619;
        return hash;
    }

    public void Add(NetworkFilter filter)
    {
        List<NetworkFilter>? best = null;
        uint bestKey = 0;
        int bestSize = int.MaxValue;
        foreach (var token in filter.TokenCandidates)
        {
            if (TooCommon.Contains(token)) continue;
            uint key = Hash(token);
            int size = _buckets.TryGetValue(key, out var bucket) ? bucket.Count : 0;
            if (size >= bestSize) continue;
            (best, bestKey, bestSize) = (bucket, key, size);
        }
        if (bestSize == int.MaxValue) _rest.Add(filter);
        else if (best is not null) best.Add(filter);
        else _buckets[bestKey] = [filter];
    }

    public IEnumerable<NetworkFilter> MatchAll(FilterRequest request) => request.Tokens.Distinct().SelectMany(t => _buckets.GetValueOrDefault(t) ?? []).Concat(_rest).Where(f => f.Matches(request)).Distinct();

    public NetworkFilter? Match(FilterRequest request)
    {
        foreach (uint token in request.Tokens)
            if (_buckets.TryGetValue(token, out var bucket))
                foreach (var filter in bucket)
                    if (filter.Matches(request)) return filter;
        foreach (var filter in _rest)
            if (filter.Matches(request)) return filter;
        return null;
    }
}

public sealed class CosmeticIndex
{
    private sealed record Rule(string Selector, string[] Exclude) { public string Shown { get; init; } = Selector; }

    private readonly Dictionary<string, List<Rule>> _byClass = new(), _byId = new();
    private readonly List<Rule> _always = new();
    private readonly Dictionary<string, List<Rule>> _byDomain = new();
    private readonly Dictionary<string, List<Rule>> _procedures = new();
    private readonly Dictionary<string, HashSet<string>> _exceptions = new(); // selector → domeinen ("" = overal)

    private static readonly string[] Unsupported =
    [
        ":-abp-", ":matches-media(", ":matches-prop(", ":shadow(", ":contains(", ":watch-attr(", ":others(", ":if(", ":if-not(", ":nth-ancestor(", "{", "}"
    ];

    private static readonly string[] Procedural = [":has-text(", ":upward(", ":remove(", ":remove-attr(", ":remove-class(", ":matches-path(", ":matches-css(", ":matches-css-before(", ":matches-css-after(", ":matches-attr(", ":min-text-length(", ":xpath("];

    public static int FindMarker(string line, out string marker)
    {
        marker = "";
        int i = line.IndexOf('#');
        while (i >= 0 && i < line.Length - 1)
        {
            foreach (var candidate in (string[])["##", "#@#", "#?#", "#$#", "#@?#", "#@$#", "#%#", "#@%#", "#$?#"])
                if (string.CompareOrdinal(line, i, candidate, 0, candidate.Length) == 0
                    && line.IndexOfAny(['/', '$', '^'], 0, i) < 0)
                {
                    marker = candidate;
                    return i;
                }
            i = line.IndexOf('#', i + 1);
        }
        return -1;
    }

    public bool Add(string domainText, string marker, string selector)
    {
        // De eigen schrijfwijze van Adblock Plus voor hetzelfde.
        if (marker is "#?#" or "#@?#") (marker, selector) = (marker == "#?#" ? "##" : "#@#", selector.Replace(":-abp-has(", ":has(").Replace(":-abp-contains(", ":has-text("));
        if (marker is not ("##" or "#@#") || selector.Length == 0 || selector[0] is '+' or '^'
            || Unsupported.Any(u => selector.Contains(u, StringComparison.Ordinal))) return false;

        var domains = domainText.ToLowerInvariant().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (marker == "#@#")
        {
            if (!_exceptions.TryGetValue(selector, out var set)) _exceptions[selector] = set = new();
            if (domains.Length == 0) set.Add("");
            foreach (var d in domains) set.Add(d);
            return true;
        }

        bool procedure = Procedural.Any(p => selector.Contains(p, StringComparison.Ordinal));
        string shown = selector;
        if (!procedure && Regex.Match(selector, @"^(.*):style\(([^{}\\]*)\)$") is { Success: true } styled)
        {
            // Een lijst mag het uiterlijk aanpassen, maar daarmee nooit iets laten ophalen.
            if (styled.Groups[1].Value.Contains(":style(") || Regex.IsMatch(styled.Groups[2].Value, @"url\(|image-set|@import|expression", RegexOptions.IgnoreCase)) return false;
            shown = $"{styled.Groups[1].Value}{{{styled.Groups[2].Value}}}";
        }
        else if (selector.Contains(":style(") && Regex.IsMatch(selector, @"url\(|image-set|@import", RegexOptions.IgnoreCase) || !procedure && selector.Contains(":style(")) return false;

        var exclude = domains.Where(d => d[0] == '~').Select(d => d[1..]).ToArray();
        var rule = new Rule(selector, exclude) { Shown = shown };
        if (procedure && domains.All(d => d[0] == '~')) return false; // Overal in de tekst zoeken zou elke pagina vertragen.
        bool specific = false;
        foreach (var d in domains.Where(d => d[0] != '~'))
        {
            specific = true;
            AddTo(procedure ? _procedures : _byDomain, d, rule);
        }
        if (specific) return true;

        // Algemene regels staan onder hun eerste klasse of id, anders zou elke pagina er tienduizend krijgen.
        var key = Regex.Match(selector, @"^([.#])((?:[A-Za-z0-9_-]|[^\x00-\x7F])+)(?![\\])");
        if (key.Success && !selector.Contains(',')) AddTo(key.Groups[1].Value == "." ? _byClass : _byId, key.Groups[2].Value, rule);
        else _always.Add(rule);
        return true;
    }

    public IEnumerable<string> Select(string host, IEnumerable<string> classes, IEnumerable<string> ids, bool first, bool generic)
    {
        IEnumerable<Rule> rules = [];
        if (first)
        {
            foreach (var key in Domains.Suffixes(host))
                if (_byDomain.TryGetValue(key, out var list)) rules = rules.Concat(list);
            if (generic) rules = rules.Concat(_always);
        }
        if (generic)
        {
            foreach (var c in classes) if (_byClass.TryGetValue(c, out var list)) rules = rules.Concat(list);
            foreach (var i in ids) if (_byId.TryGetValue(i, out var list)) rules = rules.Concat(list);
        }
        return rules.Where(r => Domains.BestMatch(r.Exclude, host) == 0 && !IsExcepted(r.Selector, host))
            .Select(r => r.Shown).Distinct();
    }

    public List<string> Procedures(string host) => Domains.Suffixes(host).SelectMany(n => _procedures.GetValueOrDefault(n) ?? [])
        .Where(r => Domains.BestMatch(r.Exclude, host) == 0 && !IsExcepted(r.Selector, host)).Select(r => r.Selector).Distinct().ToList();

    private bool IsExcepted(string selector, string host) =>
        _exceptions.TryGetValue(selector, out var domains)
        && (domains.Contains("") || Domains.Suffixes(host).Any(domains.Contains));

    private static void AddTo(Dictionary<string, List<Rule>> index, string key, Rule rule)
    {
        if (!index.TryGetValue(key, out var list)) index[key] = list = new();
        list.Add(rule);
    }
}

public static class Domains
{
    // Benadering van de Public Suffix List: genoeg om bv. bbc.co.uk en ugent.ac.be juist te herkennen.
    public static IEnumerable<string> SecondLevels => SecondLevel;
    private static readonly HashSet<string> SecondLevel =
        ["co", "com", "net", "org", "ac", "gov", "edu", "or", "ne", "go", "gob", "gouv", "nom", "mil", "sch", "ltd", "plc", "me", "in", "id", "web", "blogspot"];

    /// <summary>Diensten waar iedereen een eigen site onder krijgt: jan.github.io en piet.github.io horen niet bij elkaar.</summary>
    public static readonly HashSet<string> Shared =
    [
        "github.io", "githubusercontent.com", "gitlab.io", "bitbucket.io", "codeberg.page", "sourceforge.io", "readthedocs.io", "gitbook.io",
        "pages.dev", "workers.dev", "r2.dev", "trycloudflare.com", "vercel.app", "netlify.app", "herokuapp.com", "onrender.com", "fly.dev", "deno.dev", "up.railway.app", "surge.sh",
        "azurewebsites.net", "azurestaticapps.net", "azureedge.net", "cloudapp.net", "blob.core.windows.net", "web.core.windows.net",
        "web.app", "firebaseapp.com", "appspot.com", "a.run.app", "translate.goog", "blogspot.com", "cloudfront.net", "s3.amazonaws.com", "elasticbeanstalk.com", "amplifyapp.com",
        "wordpress.com", "weebly.com", "wixsite.com", "webflow.io", "framer.app", "framer.website", "carrd.co", "myshopify.com", "neocities.org", "glitch.me", "repl.co", "replit.app", "replit.dev",
        "streamlit.app", "hf.space", "lovable.app", "webcontainer.io", "ngrok.io", "ngrok.app", "ngrok-free.app", "ngrok.dev",
        "duckdns.org", "dyndns.org", "ddns.net", "hopto.org", "zapto.org", "no-ip.org", "myfritz.net", "synology.me", "eu.org"
    ];

    public static string Registrable(string host)
    {
        if (host.Length == 0 || host.Contains(':') || char.IsAsciiDigit(host[^1])) return host; // IP-adres
        var labels = host.Split('.');
        if (labels.Length <= 2) return host;
        for (int parts = 2; parts <= 4 && parts < labels.Length; parts++)
            if (Shared.Contains(string.Join('.', labels[^parts..]))) return string.Join('.', labels[^(parts + 1)..]);
        int take = labels[^1].Length == 2 && SecondLevel.Contains(labels[^2]) ? 3 : 2;
        return string.Join('.', labels[^take..]);
    }

    /// <summary>a.b.be → a.b.be, b.be, be, en ook a.b.*, b.* voor regels als google.*</summary>
    public static IEnumerable<string> Suffixes(string host)
    {
        for (int i = 0; i >= 0 && i < host.Length;)
        {
            yield return host[i..];
            int dot = host.IndexOf('.', i);
            if (dot < 0) break;
            i = dot + 1;
        }
        var registrable = Registrable(host);
        int cut = registrable.IndexOf('.');
        if (cut < 0) yield break;
        var entity = host[..(host.Length - registrable.Length + cut)];
        for (int i = 0; i >= 0;)
        {
            yield return entity[i..] + ".*";
            int dot = entity.IndexOf('.', i);
            if (dot < 0) break;
            i = dot + 1;
        }
    }

    /// <summary>Lengte van het langste domein dat past, of 0.</summary>
    public static int BestMatch(string[] domains, string? host)
    {
        if (host is null || domains.Length == 0) return 0;
        int best = 0;
        foreach (var domain in domains)
        {
            if (domain.Length <= best) continue;
            bool match = domain.EndsWith(".*")
                ? Suffixes(host).Contains(domain)
                : host.EndsWith(domain, StringComparison.Ordinal)
                  && (host.Length == domain.Length || host[host.Length - domain.Length - 1] == '.');
            if (match) best = domain.Length;
        }
        return best;
    }
}
