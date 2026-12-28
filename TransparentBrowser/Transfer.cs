using System.ComponentModel;
using System.Diagnostics;

namespace TransparentBrowser;

/// <summary>Hoe snel het gaat, over de laatste seconden: een gemiddelde over alles zou na een haperend begin nooit meer kloppen.</summary>
public sealed class SpeedMeter
{
    private static readonly TimeSpan Window = TimeSpan.FromSeconds(5);
    private readonly Queue<(TimeSpan At, long Bytes)> _seen = new();
    private (TimeSpan At, long Bytes) _last;

    public void Add(long bytes, TimeSpan now)
    {
        // Een paar metingen per seconde is genoeg.
        if (_seen.Count == 0 || now - _last.At >= TimeSpan.FromMilliseconds(200)) { _last = (now, bytes); _seen.Enqueue(_last); }
        Trim(now);
    }

    public void Restart() => _seen.Clear();

    /// <returns>Bytes per seconde; 0 als er al even niets binnenkomt, null zolang er te weinig gemeten is.</returns>
    public double? Speed(long bytes, TimeSpan now)
    {
        Trim(now);
        if (!_seen.TryPeek(out var first) || now - first.At < TimeSpan.FromSeconds(1)) return null;
        return Math.Max(0, bytes - first.Bytes) / (now - first.At).TotalSeconds;
    }

    // De laatste meting voor het venster blijft staan: zonder nieuwe gegevens zakt de snelheid dan vanzelf naar nul.
    private void Trim(TimeSpan now) { while (_seen.Count > 1 && _seen.ElementAt(1).At <= now - Window) _seen.Dequeue(); }
}

public enum TransferPhase { Busy, Paused, Lost, Encrypting }

/// <summary>Een download die nog loopt, met wat je ervan ziet.</summary>
public sealed class ActiveDownload(string name, Action cancel, Action? pause = null, Action? resume = null, Func<TimeSpan>? clock = null) : INotifyPropertyChanged
{
    private readonly Func<TimeSpan> _now = clock ?? Clock;
    private readonly SpeedMeter _meter = new();
    private TimeSpan? _shown;
    private long _have, _total;
    private (int Done, int Count) _parts;

    private static readonly long Begin = Stopwatch.GetTimestamp();
    private static TimeSpan Clock() => Stopwatch.GetElapsedTime(Begin);

    public string Name => name;
    public string Text { get; private set; } = "Starting…";

    /// <summary>0 tot 100. Alleen zinvol als Unknown false is.</summary>
    public double Percent { get; private set; }

    /// <summary>De server zegt niet hoe groot het is.</summary>
    public bool Unknown { get; private set; } = true;
    public TransferPhase Phase { get; private set; }
    public bool CanPause => pause is not null && Phase != TransferPhase.Encrypting;
    public string PauseText => Phase is TransferPhase.Paused or TransferPhase.Lost ? "Resume" : "Pause";

    /// <summary>Wat er moet gebeuren als de browsermotor stopt: dan komt er geen bericht meer.</summary>
    public Action? EngineGone { get; set; }

    /// <summary>De pagina gaat weg; de rest komt dan ergens anders vandaan.</summary>
    public Action? PageGone { get; set; }

    /// <summary>Het tabblad waar de download vandaan komt.</summary>
    public object? Owner { get; init; }

    /// <summary>Het adres, en waar het bestand intussen staat.</summary>
    public string Source { get; init; } = "";
    public string Path { get; init; } = "";

    /// <summary>Gaat naar de container. Dat blijft zo, ook als je dat intussen omzet.</summary>
    public bool Inside { get; init; }

    /// <summary>Na een verbroken verbinding meldt de motor een hervatte download als een nieuwe. Dan neemt die het hier over.</summary>
    public Action? Replaced { get; set; }
    public bool Resuming { get; private set; }

    /// <summary>Loopt binnen de pagina zelf: die mag intussen niet naar een ander adres.</summary>
    public bool HoldsPage { get; init; }

    public event PropertyChangedEventHandler? PropertyChanged;

    public void Cancel() => cancel();
    public void PauseOrResume() 
    {
        if (!CanPause) return;
        if (Phase == TransferPhase.Lost) Resuming = true;
        (Phase == TransferPhase.Busy ? pause : resume)?.Invoke();
    }

    /// <param name="total">0: niet bekend.</param>
    public void Report(long have, long total)
    {
        if (have > _have) Resuming = false; // Hij loopt gewoon hier verder.
        (_have, _total) = (have, total);
        _meter.Add(have, _now());
        if (_shown is not { } shown || _now() - shown >= TimeSpan.FromMilliseconds(250) || total > 0 && have >= total) Show();
    }

    /// <summary>Een stream komt in stukken; de grootte is pas op het einde bekend.</summary>
    public void ReportParts(int done, int count, long bytes) { _parts = (done, count); Report(bytes, 0); }

    public void Enter(TransferPhase phase)
    {
        Phase = phase;
        if (phase == TransferPhase.Encrypting) (_have, _parts) = (0, default);
        _meter.Restart();
        _meter.Add(_have, _now());
        Show();
    }

    /// <summary>Elke seconde: ook als er niets meer binnenkomt, moet dat te zien zijn.</summary>
    public void Tick() { if (Phase is TransferPhase.Busy) Show(); }

    private void Show()
    {
        _shown = _now();
        double? part = _parts.Count > 0 ? (double)_parts.Done / _parts.Count : _total > 0 ? (double)_have / _total : null;
        Unknown = part is null;
        Percent = Math.Clamp(100 * part ?? 0, 0, 100);
        Text = Describe(part);
        PropertyChanged?.Invoke(this, new(null)); // Alles tegelijk.
    }

    private string Describe(double? part)
    {
        var percent = part is null ? "" : $"{Math.Floor(Percent):0}%";
        if (Phase == TransferPhase.Encrypting) return percent.Length > 0 ? $"Encrypting: {percent}" : "Encrypting…";
        var size = _total > 0 ? $"{FileKinds.SizeText(_have)} of {FileKinds.SizeText(_total)}" : _have > 0 ? FileKinds.SizeText(_have) : "";
        var pieces = new List<string>();
        if (Phase == TransferPhase.Paused) pieces.Add("Paused");
        if (Phase == TransferPhase.Lost) pieces.Add("Connection lost");
        if (percent.Length > 0) pieces.Add(percent);
        if (size.Length > 0) pieces.Add(size);
        if (Phase == TransferPhase.Busy)
        {
            var speed = _meter.Speed(_have, _now());
            if (speed is > 0) pieces.Add($"{FileKinds.SizeText((long)speed)}/s");
            if (speed is > 0 && _total > _have) pieces.Add(Left(TimeSpan.FromSeconds(Math.Min(1e7, (_total - _have) / speed.Value))));
            if (speed is 0) pieces.Add("waiting for the server");
        }
        return pieces.Count == 0 ? "Starting…" : string.Join(" · ", pieces);
    }

    public static string Left(TimeSpan time) => time.TotalSeconds < 60 ? $"{Math.Max(1, Math.Ceiling(time.TotalSeconds)):0} s left"
        : time.TotalMinutes < 60 ? $"{Math.Ceiling(time.TotalMinutes):0} min left"
        : time.TotalHours < 24 ? $"{(int)time.TotalHours} h {time.Minutes} min left" : "more than a day left";

    /// <summary>Alle downloads samen, 0 tot 100; null als er een bij is waarvan de grootte niet bekend is.</summary>
    public static double? Together(IReadOnlyCollection<ActiveDownload> all) => all.Count == 0 || all.Any(a => a.Unknown) ? null : all.Average(a => a.Percent);

    public override string ToString() => $"{name}: {Text}";
}
