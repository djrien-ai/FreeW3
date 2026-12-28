using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TransparentBrowser;

/// <summary>Eén richting, bijvoorbeeld nl naar en, zoals Mozilla die aanbiedt.</summary>
public sealed record LanguagePair(string From, string To, string Version, IReadOnlyList<LanguagePart> Parts)
{
    public string Key => $"{From}_{To}";
    public long Size => Parts.Sum(p => p.Size);
}

public sealed record LanguagePart(string Kind, long Size, string Sha256, string Location);

/// <summary>De taalbestanden van Firefox: de lijst van Mozilla lezen en de beste volledige versie kiezen.</summary>
public static class LanguageCatalog
{
    public const string Address = "https://firefox.settings.services.mozilla.com/v1/buckets/main/collections/translations-models/records";
    public const string Files = "https://firefox-settings-attachments.cdn.mozilla.net/";
    private static readonly string[] Kinds = ["model", "lex", "vocab", "srcvocab", "trgvocab"];
    private static readonly Regex Code = new(@"^[a-z]{2,3}(-[A-Z][a-z]{3})?$"), Place = new(@"^[\w./-]+$"), Sum = new("^[0-9a-f]{64}$");

    public static List<LanguagePair> Read(string json)
    {
        using var data = JsonDocument.Parse(json);
        var parts = new List<(string From, string To, string Version, bool Other, LanguagePart Part)>();
        foreach (var record in data.RootElement.GetProperty("data").EnumerateArray())
        {
            string Text(string name) => record.TryGetProperty(name, out var value) ? value.GetString() ?? "" : "";
            var (from, to, version, kind, filter) = (Text("fromLang"), Text("toLang"), Text("version"), Text("fileType"), Text("filter_expression"));
            if (!Regex.IsMatch(version, @"^\d+\.\d+$") || !Kinds.Contains(kind) || !Code.IsMatch(from) || !Code.IsMatch(to)) continue; // 2.0a1 is een proefversie.
            var file = record.GetProperty("attachment");
            var part = new LanguagePart(kind, file.GetProperty("size").GetInt64(), file.GetProperty("hash").GetString() ?? "", file.GetProperty("location").GetString() ?? "");
            if (part.Size is <= 0 or > 200_000_000 || !Sum.IsMatch(part.Sha256) || !Place.IsMatch(part.Location) || part.Location.Contains("..")) continue;
            parts.Add((from, to, version, filter.Contains("== 'Android'"), part));
        }
        return parts.GroupBy(p => (p.From, p.To)).Select(pair => pair.GroupBy(p => (p.Version, p.Other)).OrderBy(g => g.Key.Other).ThenByDescending(g => Version.Parse(g.Key.Version))
                .Select(g => new LanguagePair(pair.Key.From, pair.Key.To, g.Key.Version, g.Select(p => p.Part).DistinctBy(p => p.Kind).OrderBy(p => p.Kind).ToList())).FirstOrDefault(Complete))
            .OfType<LanguagePair>().OrderBy(p => p.Key).ToList();
    }

    private static bool Complete(LanguagePair pair)
    {
        bool Has(string kind) => pair.Parts.Any(p => p.Kind == kind);
        return Has("model") && Has("lex") && (Has("vocab") || Has("srcvocab") && Has("trgvocab"));
    }

    /// <summary>Rechtstreeks, of met Engels ertussen. Null: die taal is er niet.</summary>
    public static List<LanguagePair>? Path(IEnumerable<LanguagePair> all, string from, string to)
    {
        LanguagePair? One(string a, string b) => all.FirstOrDefault(p => p.From == a && p.To == b);
        if (from == to) return null;
        if (One(from, to) is { } direct) return [direct];
        return One(from, "en") is { } first && One("en", to) is { } second ? [first, second] : null;
    }

    public static string NameOf(string code)
    {
        if (code == "zh-Hans") return "Chinese (simplified)";
        if (code == "zh-Hant") return "Chinese (traditional)";
        try { return CultureInfo.GetCultureInfo(code).EnglishName; }
        catch (CultureNotFoundException) { return code; }
    }

    /// <summary>nl-BE wordt nl; nb en no zijn hier hetzelfde.</summary>
    public static string Plain(string tag)
    {
        var parts = tag.Trim().Split('-', '_');
        var code = parts[0].ToLowerInvariant();
        if (code is "no" or "nn") return "nb";
        if (code == "zh") return parts.Skip(1).Any(p => p.ToLowerInvariant() is "tw" or "hk" or "mo" or "hant") ? "zh-Hant" : "zh-Hans";
        return Regex.IsMatch(code, "^[a-z]{2,3}$") ? code : "";
    }
}

/// <summary>Raadt de taal van een stuk tekst, aan het schrift en aan kleine woorden die in elke zin staan.</summary>
public static class LanguageGuess
{
    private static readonly Dictionary<string, string> Words = new()
    {
        ["nl"] = "de het een van en dat niet is op te zijn voor met die aan ook er maar bij naar om uit wordt", ["en"] = "the of and to in is that for it with as was on are be this by from or have you",
        ["de"] = "der die und das ist nicht ein eine mit den von zu auf für sich dem auch wird bei sind im", ["fr"] = "le la les des et est une dans que pour qui sur pas au avec plus par ce sont du vous",
        ["es"] = "el la los las que de y en un una es por con para no se del su al más como", ["it"] = "il di che la e per un una è sono non con del della si da le dei alla nel più",
        ["pt"] = "o a os as que de e em um uma é não para com do da se por mais no na dos ao", ["da"] = "og det at en den til er som på de med han af for ikke der var et har men",
        ["sv"] = "och att det som en på är av för med den till inte har de ett om vi var jag", ["nb"] = "og det er som på en av for med til den ikke at har de et om jeg var fra seg",
        ["fi"] = "ja on ei se että oli hän mutta ovat joka kun niin myös tai jos kuin sen", ["pl"] = "i w na z do nie się że to jest o jak ale po co tak za od przez dla",
        ["cs"] = "a se v na je že to s z do o i jsem ale jako za by pro tak jsou které", ["sk"] = "a sa v na je že to s z do o aj som ale ako za by pre tak sú ktoré",
        ["hu"] = "a az és hogy nem is egy ez van de meg csak volt mint már még ki el lesz", ["ro"] = "și de în la a că nu o un pe cu este mai pentru din care sunt au fost",
        ["tr"] = "ve bir bu da de için ile çok ne daha gibi olarak var olan sonra kadar ama", ["hr"] = "i je u se na da su za od s kao koji ali što bi sam nije ne iz",
        ["sl"] = "in je v se na da so za od z kot ki pa tudi bi sem ni ne iz po", ["et"] = "ja on ei see et oli ta aga kui ka ning mis või oma selle nii", ["lt"] = "ir yra kad į ne tai su iš bet kaip jis buvo o ar už dėl",
        ["lv"] = "un ir ka uz ar no par bet kā to tas nav bija vai kas arī", ["ca"] = "el la els les que de i en un una és per amb no es del més com al dels", ["id"] = "yang dan di ini itu dengan untuk tidak dari dalam pada adalah akan ke juga",
        ["vi"] = "và của là có không được trong cho một người với các này đã", ["is"] = "og að er í á það sem en við ekki var til um hann með", ["sq"] = "dhe në të e një për që nga me është si nuk ka"
    };
    private static readonly Dictionary<string, HashSet<string>> Sets = Words.ToDictionary(w => w.Key, w => w.Value.Split(' ').ToHashSet());

    private static readonly (string Code, char From, char To)[] Scripts =
    [
        ("ja", '\u3040', '\u30ff'), ("ko", '\uac00', '\ud7a3'), ("zh-Hans", '\u4e00', '\u9fff'), ("ru", '\u0400', '\u04ff'), ("el", '\u0370', '\u03ff'), ("ar", '\u0600', '\u06ff'), ("he", '\u0590', '\u05ff'),
        ("hi", '\u0900', '\u097f'), ("bn", '\u0980', '\u09ff'), ("gu", '\u0a80', '\u0aff'), ("ta", '\u0b80', '\u0bff'), ("te", '\u0c00', '\u0c7f'), ("kn", '\u0c80', '\u0cff'), ("ml", '\u0d00', '\u0d7f'), ("th", '\u0e00', '\u0e7f')
    ];

    /// <param name="said">Wat de pagina zelf zegt. Dat klopt vaak niet, dus de tekst weegt zwaarder.</param>
    public static string Of(string text, string said = "")
    {
        said = LanguageCatalog.Plain(said);
        int letters = text.Count(char.IsLetter);
        if (letters > 0)
            foreach (var (code, from, to) in Scripts)
            {
                if (text.Count(c => c >= from && c <= to) * (code == "ja" ? 10 : 3) < letters) continue;
                // Hetzelfde schrift, andere taal: dan weet de pagina het beter.
                if (code == "ru") return said is "uk" or "bg" or "sr" or "be" ? said : text.Any(c => c is 'і' or 'ї' or 'є') ? "uk" : "ru";
                if (code == "ar") return said is "fa" or "ur" or "ug" ? said : "ar";
                if (code == "hi") return said is "mr" ? said : "hi";
                return code == "zh-Hans" && said == "zh-Hant" ? said : code;
            }
        var words = Regex.Matches(text.ToLowerInvariant(), @"\p{L}+").Select(m => m.Value).ToList();
        var best = Sets.Select(s => (Code: s.Key, Hits: words.Count(s.Value.Contains))).OrderByDescending(s => s.Hits).ThenByDescending(s => s.Code == said).ToList();
        if (words.Count < 12 || best[0].Hits * 12 < words.Count) return said;
        // Nauw verwant (Deens en Noors, Tsjechisch en Slowaaks): alleen bij een duidelijk verschil van de pagina afwijken.
        return best.FirstOrDefault(b => b.Code == said) is { Hits: > 0 } own && own.Hits * 5 >= best[0].Hits * 4 ? said : best[0].Code;
    }
}

/// <summary>De talen op deze pc. Alles in één map, zodat een update ze samen vervangt.</summary>
public sealed class LanguageKit(string root) : Component(root)
{
    private sealed record Kept(string From, string To, string Version, string[] Parts);
    private List<LanguagePair>? _all;
    private DateTime _read;
    private readonly HashSet<string> _wanted = [];

    public override string Name => "Languages";
    public override string Text => "Translates pages on this PC. The text goes nowhere.";
    public override string Size => "about 25 to 50 MB per direction";
    public override string Publisher => "Mozilla";
    public override string? Program => Installed().Count > 0 ? Folder : null;
    private string ListFile => Path.Combine(Folder, "talen.json");

    private List<Kept> Installed()
    {
        try { return File.Exists(ListFile) ? JsonSerializer.Deserialize<List<Kept>>(File.ReadAllText(ListFile)) ?? [] : []; }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return []; }
    }

    public List<(string From, string To, string Version)> Pairs => Installed().Select(k => (k.From, k.To, k.Version)).ToList();
    public bool Has(LanguagePair pair) => Installed().Any(k => k.From == pair.From && k.To == pair.To);

    /// <summary>Voor de vertaalmotor: wat er is, en uit welke stukken.</summary>
    public byte[] Index() => JsonSerializer.SerializeToUtf8Bytes(Installed().Select(k => new { from = k.From, to = k.To, parts = k.Parts }));

    /// <summary>Alleen stukken die in onze eigen lijst staan.</summary>
    public string? Find(string key, string part) => Installed().Any(k => $"{k.From}_{k.To}" == key && k.Parts.Contains(part)) && Path.Combine(Folder, key, part) is var file && File.Exists(file) ? file : null;

    public async Task<List<LanguagePair>> AllAsync(HttpClient http, CancellationToken stop)
    {
        if (_all is not null && DateTime.UtcNow - _read < TimeSpan.FromHours(6)) return _all;
        var all = LanguageCatalog.Read(await TextAsync(http, LanguageCatalog.Address, stop));
        if (all.Count == 0) throw new InvalidDataException("Mozilla's list of languages is empty or unknown to this FreeW3.");
        _read = DateTime.UtcNow;
        return _all = all;
    }

    private async Task<List<LanguagePair>> PlanAsync(HttpClient http, CancellationToken stop)
    {
        var all = await AllAsync(http, stop);
        var keep = Installed().Select(k => $"{k.From}_{k.To}").Concat(_wanted).ToHashSet();
        return all.Where(p => keep.Contains(p.Key)).ToList();
    }

    private static string VersionOf(IEnumerable<LanguagePair> pairs) => string.Join(", ", pairs.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => $"{p.Key} {p.Version}"));

    protected override async Task<(string Version, string Url, string Sha256)> LatestAsync(HttpClient http, CancellationToken stop) => (VersionOf(await PlanAsync(http, stop)), "", "");
    protected override Task UnpackAsync(string package, string folder, CancellationToken stop) => Task.CompletedTask;

    public async Task AddAsync(HttpClient http, IEnumerable<LanguagePair> pairs, IProgress<(string Text, double Part)> progress, CancellationToken stop)
    {
        foreach (var pair in pairs) _wanted.Add(pair.Key);
        try { await InstallAsync(http, progress, stop); }
        finally { _wanted.Clear(); }
    }

    /// <summary>true: er was iets nieuws. Kijkt altijd bij Mozilla zelf, niet in wat we al wisten.</summary>
    public async Task<bool> UpdateAsync(HttpClient http, IProgress<(string Text, double Part)> progress, CancellationToken stop)
    {
        _all = null;
        if (await NewestAsync(http, stop) == Version) return false;
        await InstallAsync(http, progress, stop);
        return true;
    }

    public void Remove(string from, string to)
    {
        var left = Installed().Where(k => k.From != from || k.To != to).ToList();
        if (left.Count == 0) { Remove(); return; }
        File.WriteAllText(ListFile, JsonSerializer.Serialize(left));
        File.WriteAllText(Path.Combine(Folder, "versie.txt"), string.Join(", ", left.OrderBy(k => $"{k.From}_{k.To}", StringComparer.Ordinal).Select(k => $"{k.From}_{k.To} {k.Version}")));
        if (Directory.Exists(Path.Combine(Folder, $"{from}_{to}"))) Directory.Delete(Path.Combine(Folder, $"{from}_{to}"), true);
    }

    protected override async Task<string> FillAsync(HttpClient http, string work, string folder, IProgress<(string Text, double Part)> progress, CancellationToken stop)
    {
        var plan = await PlanAsync(http, stop);
        var have = Installed();
        // Een taal die Mozilla niet meer aanbiedt, blijft gewoon werken.
        var gone = have.Where(k => !plan.Any(p => p.From == k.From && p.To == k.To)).ToList();
        var fresh = plan.Where(p => !have.Any(k => k.From == p.From && k.To == p.To && k.Version == p.Version && p.Parts.All(x => File.Exists(Path.Combine(Folder, p.Key, x.Kind))))).ToList();
        long all = Math.Max(1, fresh.Sum(p => p.Size)), done = 0;
        foreach (var key in plan.Except(fresh).Select(p => p.Key).Concat(gone.Select(k => $"{k.From}_{k.To}")))
        {
            Directory.CreateDirectory(Path.Combine(folder, key));
            foreach (var file in Directory.GetFiles(Path.Combine(Folder, key))) File.Copy(file, Path.Combine(folder, key, Path.GetFileName(file)));
        }
        foreach (var pair in fresh)
        {
            Directory.CreateDirectory(Path.Combine(folder, pair.Key));
            foreach (var part in pair.Parts)
            {
                using var response = await http.GetAsync(LanguageCatalog.Files + part.Location, HttpCompletionOption.ResponseHeadersRead, stop);
                response.EnsureSuccessStatusCode();
                await using var from = await response.Content.ReadAsStreamAsync(stop);
                await using var to = File.Create(Path.Combine(folder, pair.Key, part.Kind));
                using var sum = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                var buffer = new byte[1 << 17];
                long size = 0;
                for (int read; (read = await from.ReadAsync(buffer, stop)) > 0;)
                {
                    if ((size += read) > part.Size) break;
                    sum.AppendData(buffer, 0, read);
                    await to.WriteAsync(buffer.AsMemory(0, read), stop);
                    if ((size >> 20) != ((size - read) >> 20)) progress.Report(($"Adding {LanguageCatalog.NameOf(pair.From)} → {LanguageCatalog.NameOf(pair.To)}: {(done + size) >> 20} of {all >> 20} MB", (double)(done + size) / all));
                }
                if (size != part.Size || !Convert.ToHexString(sum.GetHashAndReset()).Equals(part.Sha256, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("A language file does not match Mozilla's checksum. Try again later.");
                done += size;
            }
        }
        var list = plan.Select(p => new Kept(p.From, p.To, p.Version, p.Parts.Select(x => x.Kind).ToArray())).Concat(gone).ToList();
        await File.WriteAllTextAsync(Path.Combine(folder, "talen.json"), JsonSerializer.Serialize(list), stop);
        return VersionOf(plan);
    }
}
