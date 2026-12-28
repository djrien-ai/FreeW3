namespace TransparentBrowser;

/// <summary>Wat een site mag: camera, microfoon, locatie en zo. Zonder regel vraagt FreeW3 het telkens.</summary>
public static class SiteRights
{
    private static readonly Dictionary<string, (string Name, string Ask)> Kinds = new()
    {
        ["Camera"] = ("Camera", "use your camera"),
        ["Microphone"] = ("Microphone", "use your microphone"),
        ["Geolocation"] = ("Location", "know where you are"),
        ["Notifications"] = ("Notifications", "send you notifications"),
        ["ClipboardRead"] = ("Clipboard", "read what you copied"),
        ["MultipleAutomaticDownloads"] = ("Several downloads", "download several files by itself"),
        ["FileReadWrite"] = ("Files", "change files on this PC"),
        ["LocalFonts"] = ("Fonts", "see which fonts you have"),
        ["OtherSensors"] = ("Sensors", "use the motion and light sensors"),
        ["MidiSystemExclusiveMessages"] = ("MIDI", "control your MIDI devices"),
        ["WindowManagement"] = ("Windows", "place windows on all your screens")
    };

    public static bool Asks(string kind) => Kinds.ContainsKey(kind);
    public static string Question(string kind) => Kinds[kind].Ask;
    public static string NameOf(string kind) => Kinds.TryGetValue(kind, out var text) ? text.Name : kind;

    /// <summary>Een pagina die in een andere site zit, krijgt een eigen regel: wat ze op zichzelf mag, mag ze daar niet.</summary>
    public static string? Key(string asker, string page, string kind)
    {
        if (Origin(asker) is not { } origin || Origin(page) is not { } top) return null;
        return origin == top ? $"{origin}|{kind}" : $"{origin} in {top}|{kind}";
    }

    public static string? Origin(string url) => Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" ? uri.GetLeftPart(UriPartial.Authority).Replace(uri.UserInfo.Length > 0 ? uri.UserInfo + "@" : "\0", "") : null;
}
