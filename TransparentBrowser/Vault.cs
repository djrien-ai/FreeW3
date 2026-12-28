using System.Buffers.Binary;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace TransparentBrowser;

/// <summary>Wat je nodig hebt om te openen. Combinaties kunnen.</summary>
[Flags]
public enum LockKind { None = 0, Password = 1, Pin = 2, Usb = 4 }

/// <summary>Waar de sleutel aan vast zit.</summary>
public enum DeviceKind { None, Tpm, Board }

/// <summary>Eén manier om de kluis te openen. Bevat geen geheimen: zonder wachtwoord, stick of code is dit waardeloos.</summary>
public sealed class VaultSlot
{
    public string Kind { get; set; } = "";       // "gewoon" of "herstel"
    public LockKind Lock { get; set; }
    public DeviceKind Device { get; set; }
    public byte[]? DeviceData { get; set; }      // Alleen te openen door de TPM van deze pc.
    public string UsbId { get; set; } = "";
    public byte[] Salt { get; set; } = [];
    public int N { get; set; }
    public byte[] Wrapped { get; set; } = [];    // De hoofdsleutel, versleuteld.
}

public sealed class VaultHeader
{
    public int Version { get; set; } = 1;
    public List<VaultSlot> Slots { get; set; } = [];

    /// <summary>Oudere hoofdsleutels, versleuteld met de nieuwste. Nodig tot alles opnieuw versleuteld is.</summary>
    public byte[] Older { get; set; } = [];

    /// <summary>Bewijst dat de hele kop klopt. Leeg bij een kop van voor 0.21.1.</summary>
    public byte[] Check { get; set; } = [];
}

/// <summary>De invoer bij het openen.</summary>
public sealed record VaultInput(string Secret, byte[]? UsbKey, byte[]? DeviceKey);

/// <summary>
/// De kluis: AES-256-GCM met een willekeurige hoofdsleutel. Die ligt versleuteld in de kop, per manier van openen één keer.
/// Er is geen achterdeur: zonder een van die manieren of de herstelcode is er niets te lezen.
/// </summary>
public sealed class Vault
{
    private static readonly byte[] Magic = "FW3K"u8.ToArray();
    private const int IdSize = 8, NonceSize = 12, TagSize = 16;
    public const int Cost = 1 << 18; // 256 MB per poging.

    private readonly string _file;
    private readonly Dictionary<string, byte[]> _ring = [];
    private string _current = "";

    private Vault(string file) => _file = file;

    public static bool Exists(string file) => File.Exists(file) || File.Exists(Secrets.MirrorOf(file));

    /// <summary>De kop, uit het eerste exemplaar dat te lezen is. Wijzigt niets op schijf: of hij echt klopt, blijkt pas bij het openen.</summary>
    public static VaultHeader ReadHeader(string file) => Headers(file, out _)[0].Header;

    /// <summary>Alle verschillende koppen die te lezen zijn. Eén onleesbaar exemplaar houdt het andere niet tegen.</summary>
    /// <param name="complete">false: er is nog een exemplaar, maar dat was niet te lezen.</param>
    private static List<(VaultHeader Header, byte[] Data)> Headers(string file, out bool complete)
    {
        Exception? problem = null;
        complete = true;
        var found = new List<(VaultHeader Header, byte[] Data)>();
        foreach (var copy in new[] { file, Secrets.MirrorOf(file) })
        {
            if (!File.Exists(copy)) continue;
            byte[] data;
            try { data = Secrets.Read(copy); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { problem ??= ex; complete = false; continue; }
            if (found.Any(f => f.Data.AsSpan().SequenceEqual(data))) continue;
            try { found.Add((JsonSerializer.Deserialize<VaultHeader>(data) is { Slots.Count: > 0 } header ? header : throw new InvalidDataException("The vault header is empty."), data)); }
            catch (Exception ex) when (ex is JsonException or InvalidDataException) { problem ??= ex; }
        }
        return found.Count > 0 ? found : throw problem ?? new FileNotFoundException("The vault header is missing.");
    }

    /// <summary>Probeert beide exemplaren. Pas als de hele kop bewezen klopt, vervangt hij het andere: zo verdringt een beschadigde nooit een goede.</summary>
    private static Vault? OpenEither(string file, string kind, VaultInput input)
    {
        Vault? unsure = null;
        var all = Headers(file, out bool complete);
        foreach (var (header, data) in all)
        {
            var vault = header.Slots.Where(s => s.Kind == kind).Select(slot => TryOpen(file, header, slot, KeyOf(slot, input))).FirstOrDefault(v => v is not null);
            if (vault is null) continue;
            if (header.Check.Length > 0 && CheckOf(header, vault._ring[vault._current]).AsSpan().SequenceEqual(header.Check))
            {
                try { if (!File.Exists(file) || !Secrets.Read(file).AsSpan().SequenceEqual(data)) Secrets.Replace(file, data); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn(Log.Problem, $"The lock was not repaired: {ex.GetType().Name}"); }
                Secrets.Mirror(file, data);
                return vault;
            }
            unsure ??= vault;
        }
        // Een kop van voor 0.21.1 heeft nog geen controlegetal. Alleen als er zeker geen ander exemplaar is dat iets anders zegt, krijgt hij er nu een.
        if (unsure is { Header.Check.Length: 0 } && complete && all.Count == 1)
        {
            try { unsure.WriteHeader(unsure.Header, unsure._ring[unsure._current]); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn(Log.Problem, $"No second copy of the lock: {ex.GetType().Name}"); }
        }
        return unsure;
    }

    /// <summary>Alleen te maken met de hoofdsleutel; dekt ook het deel van de herstelcode, dat bij gewoon openen niet gebruikt wordt.</summary>
    private static byte[] CheckOf(VaultHeader header, byte[] master) => HMACSHA256.HashData(HKDF.Expand(HashAlgorithmName.SHA256, master, 32, "FreeW3 header"u8.ToArray()),
        JsonSerializer.SerializeToUtf8Bytes(new VaultHeader { Version = header.Version, Slots = header.Slots, Older = header.Older }));

    /// <summary>Het tweede exemplaar eerst: anders zou het slot na een stroompanne terugkomen.</summary>
    public static void Delete(string file)
    {
        File.Delete(Secrets.MirrorOf(file));
        File.Delete(file);
    }

    public VaultHeader Header { get; private set; } = new();
    public VaultSlot Slot => Header.Slots.First(s => s.Kind == "gewoon");

    // ---- Herstelcode ----

    private const string Letters = "ABCDEFGHJKMNPQRSTUVWXYZ23456789"; // Zonder tekens die op elkaar lijken.

    /// <summary>8 groepen van 4 tekens: ruim 158 bits.</summary>
    public static string NewCode() => string.Join("-", Enumerable.Range(0, 8).Select(_ => RandomNumberGenerator.GetString(Letters, 4)));
    public static string CleanCode(string code) => new(code.ToUpperInvariant().Where(char.IsAsciiLetterOrDigit).ToArray());

    // ---- Maken, openen, wijzigen ----

    public static Vault Create(string file, VaultSlot slot, VaultInput input, string code, int cost = Cost)
    {
        var vault = new Vault(file);
        vault.Rekey(slot, input, code, cost);
        return vault;
    }

    /// <returns>null als de invoer niet klopt.</returns>
    public static Vault? Open(string file, VaultInput input)
        => OpenEither(file, "gewoon", input);

    public static Vault? OpenWithCode(string file, string code)
        => OpenEither(file, "herstel", new(CleanCode(code), null, null));

    private static Vault? TryOpen(string file, VaultHeader header, VaultSlot slot, byte[]? key)
    {
        if (key is null || Decrypt(key, slot.Wrapped, "hoofdsleutel"u8) is not { } master) return null;
        var vault = new Vault(file) { Header = header, _current = IdOf(master) };
        vault._ring[vault._current] = master;
        if (header.Older.Length > 0 && Decrypt(master, header.Older, "oudere"u8) is { } older)
            for (int i = 0; i + 32 <= older.Length; i += 32) vault._ring[IdOf(older[i..(i + 32)])] = older[i..(i + 32)];
        return vault;
    }

    /// <summary>
    /// Een nieuwe hoofdsleutel met een nieuwe manier van openen en een nieuwe herstelcode. In één keer weggeschreven: tot dan werkt de oude
    /// manier nog, daarna alleen de nieuwe.
    /// </summary>
    public void Rekey(VaultSlot slot, VaultInput input, string code, int cost = Cost)
    {
        var master = RandomNumberGenerator.GetBytes(32);
        (slot.Kind, slot.Salt, slot.N) = ("gewoon", RandomNumberGenerator.GetBytes(32), cost);
        var recovery = new VaultSlot { Kind = "herstel", Salt = RandomNumberGenerator.GetBytes(32), N = cost };
        slot.Wrapped = Encrypt(KeyOf(slot, input) ?? throw new ArgumentException("A key is missing."), master, "hoofdsleutel"u8);
        recovery.Wrapped = Encrypt(KeyOf(recovery, new(CleanCode(code), null, null))!, master, "hoofdsleutel"u8);
        var older = _ring.Values.SelectMany(k => k).ToArray();
        var header = new VaultHeader { Slots = [slot, recovery], Older = older.Length == 0 ? [] : Encrypt(master, older, "oudere"u8) };
        WriteHeader(header, master);
        Header = header;
        _ring[_current = IdOf(master)] = master;
    }

    /// <summary>Pas aanroepen als alles met de nieuwste sleutel versleuteld is.</summary>
    public void ForgetOlder()
    {
        if (Header.Older.Length == 0) return;
        var header = new VaultHeader { Slots = Header.Slots };
        WriteHeader(header, _ring[_current]);
        Header = header;
        foreach (var id in _ring.Keys.Where(id => id != _current).ToList()) { CryptographicOperations.ZeroMemory(_ring[id]); _ring.Remove(id); }
    }

    public bool HasOlder => Header.Older.Length > 0;

    private void WriteHeader(VaultHeader header, byte[] master)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
        header.Check = CheckOf(header, master);
        var data = JsonSerializer.SerializeToUtf8Bytes(header);
        // Het tweede exemplaar eerst: mislukt dat, dan is er niets veranderd en werkt de oude sleutel gewoon verder.
        // Beide oude exemplaren worden vooraf gelezen, zodat terugdraaien geen enkele leesfout meer kan geven.
        var mirror = Secrets.MirrorOf(_file);
        if (File.Exists(_file)) Secrets.Read(_file);
        var before = File.Exists(mirror) ? Secrets.Read(mirror) : null;
        Secrets.MirrorOrFail(_file, data);
        try { Secrets.Replace(_file, data); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (before is not null) Secrets.Mirror(_file, before);
            else try { File.Delete(mirror); } catch (Exception inner) when (inner is IOException or UnauthorizedAccessException) { Log.Warn(Log.Problem, $"The second copy of the lock was not removed: {inner.GetType().Name}"); }
            throw;
        }
    }

    private static byte[]? KeyOf(VaultSlot slot, VaultInput input)
    {
        if (slot.Lock.HasFlag(LockKind.Usb) && input.UsbKey is null || slot.Device != DeviceKind.None && input.DeviceKey is null) return null;
        if (slot.N is < 1024 or > 1 << 20) return null;
        bool typed = slot.Kind == "herstel" || slot.Lock.HasFlag(LockKind.Password) || slot.Lock.HasFlag(LockKind.Pin);
        var secret = typed ? Scrypt.Derive(Encoding.UTF8.GetBytes(input.Secret.Normalize()), slot.Salt, slot.N, 8, 1, 32) : new byte[32];
        // Elk deel heeft een vaste plaats en lengte, dus twee verschillende combinaties geven nooit dezelfde invoer.
        byte[] all = [.. secret, .. slot.Lock.HasFlag(LockKind.Usb) ? SHA256.HashData(input.UsbKey!) : new byte[32], .. slot.Device != DeviceKind.None ? SHA256.HashData(input.DeviceKey!) : new byte[32]];
        return HKDF.DeriveKey(HashAlgorithmName.SHA256, all, 32, slot.Salt, Encoding.ASCII.GetBytes($"FreeW3 kluis {slot.Kind} {(int)slot.Lock} {(int)slot.Device}"));
    }

    private static string IdOf(byte[] key) => Convert.ToHexString(HKDF.Expand(HashAlgorithmName.SHA256, key, IdSize, "FreeW3 kenmerk"u8.ToArray()));

    // ---- Gegevens ----

    public static bool IsSealed(ReadOnlySpan<byte> data) => data.Length >= Magic.Length + IdSize + NonceSize + TagSize && data[..4].SequenceEqual(Magic);

    public byte[] Protect(byte[] data) => [.. Magic, .. Convert.FromHexString(_current), .. Encrypt(_ring[_current], data, "bestand"u8)];

    public byte[] Unprotect(byte[] data)
    {
        if (!IsSealed(data)) throw new CryptographicException("This is not an encrypted FreeW3 file.");
        return _ring.TryGetValue(Convert.ToHexString(data, 4, IdSize), out var key) && Decrypt(key, data.AsSpan(4 + IdSize), "bestand"u8) is { } plain
            ? plain : throw new CryptographicException("This file belongs to another key or is damaged.");
    }

    public bool IsCurrent(byte[] data) => IsSealed(data) && Convert.ToHexString(data, 4, IdSize) == _current;

    private static byte[] Encrypt(byte[] key, ReadOnlySpan<byte> data, ReadOnlySpan<byte> about)
    {
        var result = new byte[NonceSize + data.Length + TagSize];
        RandomNumberGenerator.Fill(result.AsSpan(0, NonceSize));
        using var aes = new AesGcm(key, TagSize);
        aes.Encrypt(result.AsSpan(0, NonceSize), data, result.AsSpan(NonceSize, data.Length), result.AsSpan(NonceSize + data.Length), about);
        return result;
    }

    private static byte[]? Decrypt(byte[] key, ReadOnlySpan<byte> data, ReadOnlySpan<byte> about)
    {
        if (data.Length < NonceSize + TagSize) return null;
        var result = new byte[data.Length - NonceSize - TagSize];
        try
        {
            using var aes = new AesGcm(key, TagSize);
            aes.Decrypt(data[..NonceSize], data[NonceSize..^TagSize], data[^TagSize..], result, about);
            return result;
        }
        catch (AuthenticationTagMismatchException) { return null; }
    }
}

/// <summary>
/// Een groot bestand in versleutelde stukken van 1 MB, zodat video's kunnen beginnen zonder alles te lezen. Elk bestand heeft zijn eigen sleutel;
/// volgnummer en einde zijn mee beveiligd, dus stukken weglaten of verwisselen valt op.
/// </summary>
public static class SealedFile
{
    private const int Part = 1 << 20, Tag = 16;

    public static async Task<long> WriteAsync(Stream from, string path, byte[] key, CancellationToken stop = default)
    {
        await using var to = new Writer(path, key);
        await from.CopyToAsync(to, Part, stop);
        await to.FinishAsync();
        return to.Written;
    }

    /// <summary>Een stroom die alles versleuteld wegschrijft. Zonder Finish is het bestand onvolledig, en dat valt bij het lezen op.</summary>
    public sealed class Writer : Stream
    {
        private readonly FileStream _file;
        private readonly AesGcm _aes;
        private readonly byte[] _part = new byte[Part], _sealed = new byte[Part + Tag];
        private int _have;
        private long _index;
        private bool _done;

        /// <param name="head">Leesbare kop voor de versleutelde delen.</param>
        public Writer(string path, byte[] key, byte[]? head = null)
        {
            _file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16);
            if (head is not null) _file.Write(head);
            _aes = new AesGcm(key, Tag);
        }

        public long Written { get; private set; }

        public override void Write(ReadOnlySpan<byte> data)
        {
            while (data.Length > 0)
            {
                if (_have == Part) Emit(last: false); // Pas als er nog iets volgt; het laatste stuk krijgt een merkteken.
                int count = Math.Min(Part - _have, data.Length);
                data[..count].CopyTo(_part.AsSpan(_have));
                _have += count;
                Written += count;
                data = data[count..];
            }
        }

        private void Emit(bool last)
        {
            _aes.Encrypt(Nonce(_index++, last), _part.AsSpan(0, _have), _sealed.AsSpan(0, _have), _sealed.AsSpan(_have, Tag));
            _file.Write(_sealed, 0, _have + Tag);
            _have = 0;
        }

        public Task FinishAsync()
        {
            if (!_done) { _done = true; Emit(last: true); _file.Flush(true); }
            return Task.CompletedTask;
        }

        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));
        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken stop) { stop.ThrowIfCancellationRequested(); Write(buffer.AsSpan(offset, count)); return Task.CompletedTask; }
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken stop = default) { stop.ThrowIfCancellationRequested(); Write(buffer.Span); return ValueTask.CompletedTask; }
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing) { _file.Dispose(); _aes.Dispose(); CryptographicOperations.ZeroMemory(_part); }
            base.Dispose(disposing);
        }
    }

    // Een bestand krijgt altijd een nieuwe sleutel, dus een teller als nonce is veilig.
    private static byte[] Nonce(long index, bool last)
    {
        var nonce = new byte[12];
        nonce[0] = last ? (byte)1 : (byte)0;
        BinaryPrimitives.WriteInt64BigEndian(nonce.AsSpan(4), index);
        return nonce;
    }

    /// <param name="head">Zoveel bytes kop overslaan.</param>
    public static Stream OpenRead(string path, byte[] key, int head = 0) => new Reader(path, key, head);

    private sealed class Reader : Stream
    {
        private readonly FileStream _file;
        private readonly AesGcm _aes;
        private readonly byte[] _part = new byte[Part];
        private readonly long _length, _parts;
        private readonly int _head;
        private long _index = -1, _position;

        public Reader(string path, byte[] key, int head)
        {
            _head = head;
            _file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            _aes = new AesGcm(key, Tag);
            _parts = Math.Max(1, (_file.Length - head + Part + Tag - 1) / (Part + Tag));
            _length = _file.Length - head - _parts * Tag;
            if (_length < 0) throw new InvalidDataException("The file is incomplete.");
        }

        public override long Length => _length;
        public override long Position { get => _position; set => _position = value >= 0 ? value : throw new IOException("Invalid location."); }
        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;

        public override int Read(Span<byte> buffer)
        {
            if (buffer.Length == 0) return 0;
            Load(Math.Min(_position / Part, _parts - 1)); // Ook aan het einde: zo is het laatste stuk altijd gecontroleerd.
            if (_position >= _length) return 0;
            int start = (int)(_position % Part), count = (int)Math.Min(Math.Min(Part - start, buffer.Length), _length - _position);
            _part.AsSpan(start, count).CopyTo(buffer);
            _position += count;
            return count;
        }

        private void Load(long index)
        {
            if (index == _index) return;
            int size = (int)Math.Min(Part, _length - index * Part);
            var data = new byte[size + Tag];
            _file.Position = _head + index * (Part + Tag);
            _file.ReadExactly(data);
            _index = -1;
            try { _aes.Decrypt(Nonce(index, index == _parts - 1), data.AsSpan(0, size), data.AsSpan(size), _part.AsSpan(0, size)); }
            catch (AuthenticationTagMismatchException) { throw new InvalidDataException("The file is damaged or incomplete."); }
            _index = index;
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
        public override long Seek(long offset, SeekOrigin origin) => Position = origin switch { SeekOrigin.Begin => offset, SeekOrigin.Current => _position + offset, _ => _length + offset };
        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing) { _file.Dispose(); _aes.Dispose(); CryptographicOperations.ZeroMemory(_part); }
            base.Dispose(disposing);
        }
    }
}

/// <summary>Hoe goed een wachtwoord tegen raden kan. Een ruwe schatting, bewust streng.</summary>
public static class Strength
{
    private static readonly string[] Common = ["wachtwoord", "password", "welkom", "qwerty", "azerty", "admin", "freew3", "iloveyou", "zomer", "winter", "belgie", "letmein", "abc123", "123456"];

    public static (int Level, string Text) Of(string text)
    {
        var lower = text.ToLowerInvariant();
        int distinct = lower.Distinct().Count(), effective = text.Length;
        foreach (var word in Common) if (lower.Contains(word)) effective -= word.Length - 1;
        for (int i = 2; i < lower.Length; i++) if (lower[i] - lower[i - 1] == lower[i - 1] - lower[i - 2] && Math.Abs(lower[i] - lower[i - 1]) <= 1) effective--; // aaa, abc, 321
        int pool = (text.Any(char.IsAsciiLetterLower) ? 26 : 0) + (text.Any(char.IsAsciiLetterUpper) ? 26 : 0) + (text.Any(char.IsAsciiDigit) ? 10 : 0) + (text.Any(c => !char.IsAsciiLetterOrDigit(c)) ? 30 : 0);
        double bits = pool == 0 ? 0 : Math.Max(0, Math.Min(effective, distinct * 1.6)) * Math.Log2(pool);
        return bits switch { < 40 => (0, "weak"), < 60 => (1, "fair"), < 80 => (2, "strong"), _ => (3, "very strong") };
    }

    public const int MinimumPassword = 10;
    public static string? Problem(LockKind kind, string text) =>
        kind.HasFlag(LockKind.Pin) ? text.Length is < 4 or > 12 || !text.All(char.IsAsciiDigit) ? "A PIN has 4 to 12 digits." : null
        : kind.HasFlag(LockKind.Password) ? text.Length < MinimumPassword ? $"Use at least {MinimumPassword} characters." : Of(text).Level == 0 ? "This password is too easy to guess. Use four random words, for example." : null : null;
}
