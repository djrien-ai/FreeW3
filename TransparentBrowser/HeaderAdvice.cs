namespace TransparentBrowser;

/// <summary>Het antwoord van de server op de pagina zelf.</summary>
public sealed record SiteAnswer(string Url, int Status, string Reason, IReadOnlyList<KeyValuePair<string, string>> Headers)
{
    public string Get(string name) => string.Join(", ", Headers.Where(h => h.Key.Equals(name, StringComparison.OrdinalIgnoreCase)).Select(h => h.Value));
}

public enum HeaderState { Good, Note, Bad }
public sealed record HeaderCheck(HeaderState State, string Name, string Text);

/// <summary>Leest de beveiligingsheaders van een site en legt ze in gewone taal uit.</summary>
public static class HeaderAdvice
{
    public static List<HeaderCheck> Check(SiteAnswer answer)
    {
        var checks = new List<HeaderCheck>();
        void Add(bool good, string name, string yes, string no, HeaderState otherwise = HeaderState.Note) => checks.Add(new(good ? HeaderState.Good : otherwise, name, good ? yes : no));
        bool https = answer.Url.StartsWith("https:", StringComparison.OrdinalIgnoreCase);
        Add(https, "HTTPS", "The connection is encrypted.", "The connection is not encrypted: others on the network can read along.", HeaderState.Bad);
        var hsts = answer.Get("Strict-Transport-Security");
        if (https) Add(hsts.Contains("max-age", StringComparison.OrdinalIgnoreCase) && !hsts.Replace(" ", "").Contains("max-age=0", StringComparison.OrdinalIgnoreCase), "HSTS",
            "The site makes your browser always use HTTPS.", "The site does not enforce HTTPS; a first visit over http remains possible.");
        var csp = answer.Get("Content-Security-Policy");
        Add(csp.Length > 0, "Content-Security-Policy", "The site defines where scripts may come from. That limits injected code.", "No rules about which scripts may run.");
        Add(csp.Contains("frame-ancestors", StringComparison.OrdinalIgnoreCase) || answer.Get("X-Frame-Options").Length > 0, "Embedding",
            "Other sites cannot simply lay this page invisibly over their own buttons.", "Other sites may show this page inside their own page.");
        Add(answer.Get("X-Content-Type-Options").Contains("nosniff", StringComparison.OrdinalIgnoreCase), "File types",
            "The browser does not have to guess what kind of file it gets.", "The browser may guess what kind of file it gets.");
        var referrer = answer.Get("Referrer-Policy");
        checks.Add(referrer.Contains("unsafe-url", StringComparison.OrdinalIgnoreCase)
            ? new(HeaderState.Bad, "Referrer", "When you click a link, the next site gets the full address of this page.")
            : new(HeaderState.Good, "Referrer", referrer.Length > 0 ? $"The site decides what a next site gets to know ({referrer})." : "Nothing set; your browser only gives a next site the name of this site."));
        var software = string.Join(", ", new[] { answer.Get("Server"), answer.Get("X-Powered-By") }.Where(x => x.Any(char.IsDigit)));
        if (software.Length > 0) checks.Add(new(HeaderState.Note, "Version visible", $"The server reveals what software it runs: {software}."));
        return checks;
    }

    /// <summary>De headers zelf, met waarden zoals cookies gemaskeerd.</summary>
    public static string Text(SiteAnswer answer) => string.Join(Environment.NewLine,
        answer.Headers.Select(h => $"{h.Key}: {Redactor.Header(h.Key, h.Value)}").Prepend($"{answer.Status} {answer.Reason}".TrimEnd()));

    public static string Summary(SiteAnswer answer, string security) => string.Join('\n',
        Check(answer).Select(c => $"- {c.Name}: {c.Text}").Prepend(security.Length > 0 ? $"- Connection: {security}" : "").Where(l => l.Length > 0)) + "\n\n" + Text(answer);
}
