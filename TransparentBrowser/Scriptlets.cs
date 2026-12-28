using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TransparentBrowser;

/// <summary>De scripts en vervangbestanden van uBlock Origin. Een filterlijst kiest welke er lopen en met welke gegevens; de code zelf komt altijd uit FreeW3.</summary>
public sealed class ScriptLibrary
{
    private sealed record Part(string Fn, string Code, string[] Needs);
    private sealed record Entry(string Name, bool Trust);
    private readonly Dictionary<string, Part> _parts = [];
    private readonly Dictionary<string, Entry> _scripts = [], _files = [];
    private readonly string _folder;

    public static ScriptLibrary? Shared { get; set; }

    public ScriptLibrary(string folder)
    {
        _folder = Path.Combine(folder, "bestanden");
        using var json = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(folder, "scriptlets.json")));
        var root = json.RootElement;
        foreach (var f in root.GetProperty("functions").EnumerateObject())
            _parts[f.Name] = new(f.Value.GetProperty("fn").GetString()!, f.Value.GetProperty("code").GetString()!, f.Value.GetProperty("needs").EnumerateArray().Select(n => n.GetString()!).ToArray());
        void Read(string group, Dictionary<string, Entry> into)
        {
            foreach (var s in root.GetProperty(group).EnumerateObject())
            {
                var entry = new Entry(s.Name, s.Value.GetProperty("trust").GetBoolean());
                into[s.Name] = entry;
                foreach (var alias in s.Value.GetProperty("aliases").EnumerateArray()) into.TryAdd(alias.GetString()!, entry);
            }
        }
        Read("files", _files);
        Read("scriptlets", _scripts);
        // Enkele vervangbestanden zijn zelf ook een script dat een lijst mag kiezen, zoals nofab.js.
        foreach (var f in root.GetProperty("files").EnumerateObject())
            if (f.Value.GetProperty("script").GetBoolean())
            {
                var entry = _files[f.Name];
                _scripts.TryAdd(f.Name, entry);
                foreach (var alias in f.Value.GetProperty("aliases").EnumerateArray()) _scripts.TryAdd(alias.GetString()!, entry);
            }
    }

    /// <summary>De echte naam, of null als dit script niet bestaat of als alleen een lijst van uBlock Origin zelf het mag gebruiken.</summary>
    public string? Resolve(string name, bool trusted) => (_scripts.GetValueOrDefault(name.EndsWith(".js") ? name : name + ".js") ?? _scripts.GetValueOrDefault(name)) is { } s && (trusted || !s.Trust) ? s.Name : null;

    /// <summary>Het bestand dat een site krijgt in plaats van een geblokkeerd script. Alleen namen uit onze eigen lijst.</summary>
    public (byte[] Data, string Type)? Replacement(string name, bool trusted)
    {
        if (!_files.TryGetValue(name, out var file) || file.Trust && !trusted) return null;
        var data = File.ReadAllBytes(Path.Combine(_folder, file.Name));
        return (data, Path.GetExtension(file.Name) switch
        {
            ".js" => "text/javascript; charset=utf-8", ".css" => "text/css; charset=utf-8", ".html" => "text/html; charset=utf-8", ".json" => "application/json; charset=utf-8", ".xml" => "text/xml; charset=utf-8",
            ".gif" => "image/gif", ".png" => "image/png", ".mp3" => "audio/mp3", ".mp4" => "video/mp4", _ => "text/plain; charset=utf-8"
        });
    }

    /// <summary>Eén script voor een paar sites. In elke andere site doet het niets.</summary>
    /// <param name="off">Sites waar je reclame toelaat: daar loopt er geen enkel, ook niet in een ingebed kader.</param>
    public string Assemble(IReadOnlyDictionary<string, IReadOnlyList<string[]>> hosts, IEnumerable<string> off)
    {
        var needed = new List<string>();
        void Need(string name) { if (needed.Contains(name) || !_parts.TryGetValue(name, out var part)) return; needed.Add(name); foreach (var other in part.Needs) Need(other); }
        var calls = new StringBuilder();
        foreach (var (host, rules) in hosts)
        {
            calls.Append($"if (here === {JsonSerializer.Serialize(host)}) {{\n");
            foreach (var rule in rules)
            {
                calls.Append("try { ");
                if (_parts.TryGetValue(rule[0], out var part)) { Need(rule[0]); calls.Append($"{part.Fn}({string.Join(", ", rule.Skip(1).Select(a => JsonSerializer.Serialize(a)))});"); }
                else calls.Append(File.ReadAllText(Path.Combine(_folder, rule[0]))); // Een heel bestand, zoals nofab.js.
                calls.Append("\n} catch { }\n");
            }
            calls.Append("}\n");
        }
        return $$"""
            (() => {
            if (!/^https?:$/.test(location.protocol)) return;
            const here = location.hostname, chain = location.ancestorOrigins;
            let top = here;
            try { if (chain && chain.length) top = new URL(chain[chain.length - 1]).hostname; } catch { }
            if ({{JsonSerializer.Serialize(off)}}.some(o => top === o || top.endsWith('.' + o))) return;
            const scriptletGlobals = {};
            {{string.Join('\n', needed.Select(n => _parts[n].Code))}}
            {{calls}}
            })();
            """;
    }
}

/// <summary>Regels als example.com##+js(naam, gegeven).</summary>
public sealed class ScriptIndex
{
    private sealed record Rule(string Key, string[] Call, string[] Exclude);
    private readonly Dictionary<string, List<Rule>> _byDomain = [];
    private readonly Dictionary<string, HashSet<string>> _exceptions = []; // regel → domeinen; "" als regel: alles uit

    public int Count { get; private set; }

    public bool Add(string domainText, bool exception, string text, bool trusted)
    {
        if (ScriptLibrary.Shared is not { } library || !text.StartsWith("+js(") || !text.EndsWith(')')) return false;
        var call = Split(text[4..^1]);
        if (call.Length == 0 && !exception) return false;
        if (call.Length > 0)
        {
            if (library.Resolve(call[0], trusted || exception) is not { } name) return false;
            call[0] = name;
        }
        var key = JsonSerializer.Serialize(call);
        var domains = domainText.ToLowerInvariant().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (exception)
        {
            if (!_exceptions.TryGetValue(call.Length == 0 ? "" : key, out var set)) _exceptions[call.Length == 0 ? "" : key] = set = [];
            if (domains.Length == 0) set.Add("");
            foreach (var d in domains) set.Add(d);
            return true;
        }
        // Zonder site zou het overal lopen; dat laat uBlock Origin ook niet toe.
        var rule = new Rule(key, call, domains.Where(d => d[0] == '~').Select(d => d[1..]).ToArray());
        bool any = false;
        foreach (var d in domains.Where(d => d[0] != '~' && !d.Contains('>') && !d.Contains('/')))
        {
            any = true;
            if (!_byDomain.TryGetValue(d, out var list)) _byDomain[d] = list = [];
            list.Add(rule);
        }
        if (any) Count++;
        return any;
    }

    public List<string[]> For(string host)
    {
        var names = Domains.Suffixes(host).Append("*").ToList();
        bool Off(string key) => _exceptions.TryGetValue(key, out var set) && (set.Contains("") || names.Any(set.Contains));
        if (Off("")) return [];
        return names.SelectMany(n => _byDomain.GetValueOrDefault(n) ?? []).Where(r => Domains.BestMatch(r.Exclude, host) == 0 && !Off(r.Key)).DistinctBy(r => r.Key).Select(r => r.Call).ToList();
    }

    /// <summary>Komma's scheiden, tenzij met \ ervoor of tussen aanhalingstekens. Dezelfde regels als uBlock Origin.</summary>
    public static string[] Split(string text)
    {
        var parts = new List<string>();
        for (int at = 0; at < text.Length || at == text.Length && parts.Count > 0 && text.EndsWith(',');)
        {
            int start = at;
            while (start < text.Length && char.IsWhiteSpace(text[start])) start++;
            if (start < text.Length && text[start] is '"' or '\'' or '`')
            {
                int end = Find(text, start + 1, text[start]), after = end + 1;
                while (after < text.Length && char.IsWhiteSpace(text[after])) after++;
                if (end < text.Length && (after >= text.Length || text[after] == ','))
                {
                    parts.Add(Plain(text[(start + 1)..end], text[start]));
                    if (after >= text.Length) return [.. parts];
                    at = after + 1;
                    if (at == text.Length) { parts.Add(""); return [.. parts]; }
                    continue;
                }
            }
            int stop = Find(text, start, ',');
            parts.Add(Plain(text[start..stop].TrimEnd(), ','));
            if (stop >= text.Length) return [.. parts];
            at = stop + 1;
            if (at == text.Length) { parts.Add(""); return [.. parts]; }
        }
        return [.. parts];
    }

    private static int Find(string text, int from, char what)
    {
        for (int i = from; i < text.Length; i++)
        {
            if (text[i] != what) continue;
            int slashes = 0;
            while (i - slashes - 1 >= from && text[i - slashes - 1] == '\\') slashes++;
            if (slashes % 2 == 0) return i;
        }
        return text.Length;
    }

    private static string Plain(string text, char mark) => Regex.Replace(text, $@"(\\+){Regex.Escape(mark.ToString())}", m => (m.Groups[1].Length % 2 == 1 ? m.Groups[1].Value[..^1] : m.Groups[1].Value) + mark);
}

/// <summary>Lijsten bevatten stukken voor andere browsers. Wat niet voor ons is, valt weg.</summary>
public static class FilterConditions
{
    private static readonly HashSet<string> True = ["ext_ublock", "env_chromium", "env_edge", "cap_user_stylesheet", "true"];

    public static IEnumerable<string> Read(string text)
    {
        var stack = new Stack<bool>();
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith("!#if ")) { stack.Push(Holds(line[5..])); continue; }
            if (line.StartsWith("!#else")) { if (stack.Count > 0) stack.Push(!stack.Pop()); continue; }
            if (line.StartsWith("!#endif")) { if (stack.Count > 0) stack.Pop(); continue; }
            if (stack.All(x => x)) yield return line;
        }
    }

    public static bool Holds(string condition) => condition.Split("||").Any(part => part.Split("&&").All(one =>
    {
        var name = one.Trim().Trim('(', ')').Trim();
        bool not = name.StartsWith('!');
        return True.Contains(not ? name[1..].Trim() : name) != not;
    }));
}
