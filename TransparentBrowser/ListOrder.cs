using System.Collections;
using System.Globalization;
using System.Text.RegularExpressions;

namespace TransparentBrowser;

/// <summary>Vergelijkt wat er in een lijst staat zoals je het leest: groottes, getallen, datums en duur op waarde, tekst van A tot Z. Leeg komt altijd laatst.</summary>
public sealed partial class ListOrder(Func<object, object?> read, bool down) : IComparer
{
    public int Compare(object? x, object? y)
    {
        string a = Text(x), b = Text(y);
        if (a.Length == 0 || b.Length == 0) return (a.Length == 0 ? 1 : 0) - (b.Length == 0 ? 1 : 0);
        return down ? CompareText(b, a) : CompareText(a, b);
    }

    private string Text(object? row) => row is null ? "" : Convert.ToString(read(row), CultureInfo.InvariantCulture)?.Trim() ?? "";

    private static readonly string[] Dates = ["dd/MM/yyyy HH:mm:ss", "dd/MM/yyyy HH:mm", "dd/MM/yyyy", "HH:mm:ss", "HH:mm", "d MMMM yyyy"];

    [GeneratedRegex(@"^([+-]?[0-9]+(?:[.,][0-9]+)?)\s*(%|B|kB|MB|GB|TB|ms|s)?(?:/s)?$", RegexOptions.IgnoreCase)] private static partial Regex Amount();
    [GeneratedRegex(@"^(?:([0-9]+) ?d)? ?(?:([0-9]+) ?h)? ?(?:([0-9]+) ?m(?:in)?)? ?(?:([0-9]+) ?s)?$")] private static partial Regex Duration();

    /// <summary>Groep en waarde; een getal komt vóór tekst.</summary>
    private static (int Group, double Value) Weigh(string text)
    {
        if (text == "∞") return (1, double.MaxValue);
        if (Amount().Match(text) is { Success: true } m)
        {
            double value = double.Parse(m.Groups[1].Value.Replace(',', '.'), CultureInfo.InvariantCulture);
            return (1, value * m.Groups[2].Value.ToLowerInvariant() switch { "kb" => 1024d, "mb" => 1048576d, "gb" => 1073741824d, "tb" => 1099511627776d, "s" => 1000d, _ => 1d });
        }
        if (Duration().Match(text) is { Success: true } d)
        {
            double Part(int i) => d.Groups[i].Success ? double.Parse(d.Groups[i].Value, CultureInfo.InvariantCulture) : 0;
            return (1, ((Part(1) * 24 + Part(2)) * 60 + Part(3)) * 60_000 + Part(4) * 1000);
        }
        return DateTime.TryParseExact(text, Dates, CultureInfo.InvariantCulture, DateTimeStyles.NoCurrentDateDefault, out var date) ? (0, date.Ticks) : (2, 0);
    }

    public static int CompareText(string a, string b)
    {
        var (first, second) = (Weigh(a), Weigh(b));
        return first.Group != second.Group ? first.Group.CompareTo(second.Group) : first.Group < 2 ? first.Value.CompareTo(second.Value) : Natural(a, b);
    }

    /// <summary>Cijfers in de tekst tellen als getal: deel 2 komt vóór deel 10, en 10.0.0.9 vóór 10.0.0.10.</summary>
    private static int Natural(string a, string b)
    {
        int i = 0, j = 0;
        while (i < a.Length && j < b.Length)
        {
            bool digits = char.IsAsciiDigit(a[i]);
            if (digits != char.IsAsciiDigit(b[j])) return digits ? -1 : 1;
            var (x, y) = (Piece(a, ref i, digits), Piece(b, ref j, digits));
            int order;
            if (digits) { x = x.TrimStart('0'); y = y.TrimStart('0'); order = x.Length != y.Length ? x.Length.CompareTo(y.Length) : string.CompareOrdinal(x, y); }
            else order = string.Compare(x, y, StringComparison.CurrentCultureIgnoreCase);
            if (order != 0) return order;
        }
        return (a.Length - i).CompareTo(b.Length - j);
    }

    private static string Piece(string text, ref int at, bool digits)
    {
        int from = at;
        while (at < text.Length && char.IsAsciiDigit(text[at]) == digits) at++;
        return text[from..at];
    }
}
