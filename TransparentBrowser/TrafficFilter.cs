using System.Text;
using System.Text.Json;

namespace TransparentBrowser;

/// <summary>Filteren en exporteren van de verkeerslijst. Adressen en headers zijn al gemaskeerd voor ze in de lijst komen.</summary>
public static class TrafficFilter
{
    public static readonly string[] Kinds = ["Everything", "Allowed", "Everything denied", "Ads and trackers", "Firewall", "Blocked by you", "Edited", "Errors (4xx and 5xx)"];

    public static bool Match(TrafficEntry entry, string search, int kind, string site)
    {
        bool fits = kind switch
        {
            1 => entry.Kind is "" or "Edited",
            2 => entry.Kind is "Ad" or "Firewall" or "Blocked",
            3 => entry.Kind == "Ad",
            4 => entry.Kind == "Firewall",
            5 => entry.Kind == "Blocked",
            6 => entry.Kind == "Edited",
            7 => entry.Answer.Length >= 3 && entry.Answer[0] is '4' or '5' && char.IsDigit(entry.Answer[1]) && char.IsDigit(entry.Answer[2]),
            _ => true
        };
        if (!fits || site.Length > 0 && Domains.Registrable(entry.Page) != site) return false;
        // Elk woord moet ergens voorkomen; een min ervoor sluit uit.
        return search.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(word =>
        {
            bool not = word.Length > 1 && word[0] == '-';
            var wanted = not ? word[1..] : word;
            return not != (entry.Line.Contains(wanted, StringComparison.OrdinalIgnoreCase) || entry.Detail.Contains(wanted, StringComparison.OrdinalIgnoreCase) || entry.Answer.Contains(wanted, StringComparison.OrdinalIgnoreCase));
        });
    }

    public static string Result(TrafficEntry entry) => entry.Kind switch
    {
        "Ad" => "ad denied", "Firewall" => "firewall denied", "Blocked" => "blocked", "Edited" => "edited", "Own" => "FreeW3 itself", _ => "allowed"
    };

    /// <summary>Met puntkomma's, zoals Excel met Belgische of Nederlandse instellingen verwacht.</summary>
    public static string Csv(IEnumerable<TrafficEntry> entries)
    {
        static string Cell(string text)
        {
            // Een cel die met = + - of @ begint, zou Excel als formule uitvoeren; adressen komen van websites.
            if (text.Length > 0 && "=+-@\t\r".Contains(text[0])) text = "'" + text;
            return $"\"{text.Replace("\"", "\"\"")}\"";
        }
        var csv = new StringBuilder("Time;Result;Method;Address;Page;Response;Server;Details\r\n");
        foreach (var e in entries) csv.AppendJoin(';', new[] { $"{e.Time:yyyy-MM-dd HH:mm:ss}", Result(e), e.Method, e.Address, e.Page, e.Answer, e.Place, e.Detail }.Select(Cell)).Append("\r\n");
        return csv.ToString();
    }

    public static string Json(IEnumerable<TrafficEntry> entries) => JsonSerializer.Serialize(entries.Select(e => new
    {
        time = e.Time, result = Result(e), method = e.Method, address = e.Address, page = e.Page, response = e.Answer, server = e.Place, details = e.Detail,
        headers = e.Headers.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
    }), new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
}
