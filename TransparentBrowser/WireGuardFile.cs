using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace TransparentBrowser;

/// <summary>Een WireGuard-bestand met je privésleutel, versleuteld bewaard in FreeW3 in plaats van leesbaar in je downloads.</summary>
public static class WireGuardFile
{
    public const int Largest = 64 * 1024;

    /// <summary>Zo staat het in de instellingen als het bestand in FreeW3 zelf zit.</summary>
    public const string Inside = "vpn.dat";

    public static bool IsInside(string setting) => setting == Inside;

    public static void Save(string root, string text) => Secrets.Write(Path.Combine(root, Inside), Secrets.Protect(Encoding.UTF8.GetBytes(text)));

    /// <returns>null als er niets bewaard is.</returns>
    public static string? Load(string root)
    {
        var path = Path.Combine(root, Inside);
        try { return File.Exists(path) ? Encoding.UTF8.GetString(Secrets.Unprotect(File.ReadAllBytes(path))) : null; }
        catch (CryptographicException ex) { throw new InvalidDataException("The stored WireGuard file cannot be read. Choose it again in VPN settings.", ex); }
    }

    /// <summary>Een klein tekstbestand dat een volledige WireGuard-configuratie is.</summary>
    public static string? Recognise(string name, Stream data)
    {
        if (!name.EndsWith(".conf", StringComparison.OrdinalIgnoreCase)) return null;
        var bytes = new byte[Largest + 1];
        int length = data.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false);
        if (length > Largest) return null;
        using var reader = new StreamReader(new MemoryStream(bytes, 0, length), Encoding.UTF8);
        var text = reader.ReadToEnd();
        return VpnRoute.ValidateWireGuardText(text) is null ? text : null;
    }

    /// <summary>Alleen wat wireproxy nodig heeft. Opdrachten zoals PostUp gaan er niet in mee.</summary>
    public static string ForProxy(string text, int port)
    {
        string[] known = ["privatekey", "address", "dns", "mtu", "listenport", "publickey", "presharedkey", "endpoint", "persistentkeepalive", "allowedips", "checkalive", "checkaliveinterval"];
        var result = new StringBuilder();
        bool wanted = false;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Split('#')[0].Trim();
            if (line.StartsWith('[')) { wanted = line.ToLowerInvariant() is "[interface]" or "[peer]"; if (wanted) result.Append(line).Append('\n'); continue; }
            int equals = line.IndexOf('=');
            if (wanted && equals > 0 && known.Contains(line[..equals].Trim().ToLowerInvariant())) result.Append(line).Append('\n');
        }
        return result.Append($"\n[Socks5]\nBindAddress = 127.0.0.1:{port}\n").ToString();
    }
}
