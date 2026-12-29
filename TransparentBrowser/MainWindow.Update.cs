using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Windows;

namespace TransparentBrowser;

// Nieuwe versies van FreeW3 zelf.
public partial class MainWindow
{
    private UpdateOffer? _offer;
    private bool _updating;
    /// <summary>Gaat de VPN aan of uit, dan mag een download niet langs de oude weg doorlopen.</summary>
    private CancellationTokenSource _updateStop = new();
    /// <summary>Deze versie is al opgehaald en nagekeken.</summary>
    private UpdateOffer? _ready;
    private string UpdateFolder => Path.Combine(DataFolder, "updates");
    private readonly System.Windows.Threading.DispatcherTimer _appTimer = new() { Interval = TimeSpan.FromHours(1) };

    /// <summary>Bij het starten en daarna elk uur: is het weer een dag geleden?</summary>
    private async Task FollowAppAsync()
    {
        if (!UpdateSource.Built.Ready) return;
        if (Updater.Installed && await Task.Run(() => Updater.Waiting(UpdateFolder, UpdateSource.Built.Key, Updater.Current)) is { } waiting)
        {
            _offer = _ready = waiting;
            StatusText.Text = $"FreeW3 {waiting.Version} is ready. Click 'Update' to install it.";
            ShowButtons();
        }
        async Task Look() { if (_settings.AutoUpdateApp && !_leaving && DateTime.UtcNow - _settings.LastAppCheckUtc > TimeSpan.FromHours(24)) await CheckAppAsync(asked: false); }
        _appTimer.Tick += async (_, _) => await Look();
        _appTimer.Start();
        await Look();
    }

    /// <param name="asked">Je klikte zelf op Update: dan zeggen we ook dat er niets is, of wat er misging.</param>
    private async Task CheckAppAsync(bool asked)
    {
        if (!UpdateSource.Built.Ready || _updating || _settings.VpnEnabled && _route is null) return;
        _updating = true; // Voor het hele werk: twee tegelijk zouden in dezelfde map schrijven.
        var stop = _updateStop = new();
        try
        {
            using var http = VpnRoute.CreateHttpClient(_route);
            http.Timeout = TimeSpan.FromSeconds(30);
            AddTraffic($"BROWSER  GET     {UpdateSource.Built.Latest}{Updater.ManifestName}");
            var offer = await Updater.CheckAsync(http, UpdateSource.Built, stop.Token);
            _settings.LastAppCheckUtc = DateTime.UtcNow;
            _settings.Save();
            if (offer is not null && _ready != offer && Updater.Installed && _settings.AutoUpdateApp)
            {
                // Alvast ophalen en nakijken; installeren gebeurt pas als jij dat vraagt.
                if (asked) StatusText.Text = $"Downloading FreeW3 {offer.Version}…";
                try
                {
                    using var slow = VpnRoute.CreateHttpClient(_route);
                    slow.Timeout = TimeSpan.FromMinutes(30);
                    await Updater.DownloadAsync(slow, UpdateSource.Built, offer, UpdateFolder, null, stop.Token);
                    _ready = offer;
                }
                catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException or OperationCanceledException) { Log.Warn(Log.Problem, $"Could not download FreeW3 {offer.Version} yet: {ex.Message}"); } // Bij het installeren volgt een nieuwe poging.
            }
            (_offer, _ready) = (offer, _ready == offer ? _ready : null);
            if (_offer is not null) StatusText.Text = $"FreeW3 {_offer.Version} is here{(_ready == _offer ? " and has been verified" : "")}. Click 'Update' to install it.";
            else if (asked) StatusText.Text += $" FreeW3 {Updater.Current} is the latest version.";
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException or InvalidDataException or OperationCanceledException)
        {
            Log.Warn(Log.Problem, $"Could not look for a new FreeW3: {ex.Message}");
            if (asked || ex is InvalidDataException) StatusText.Text = $"Could not look for a new FreeW3: {ex.Message}";
        }
        finally { _updating = false; }
        ShowButtons();
    }

    private async Task InstallAppAsync()
    {
        if (_offer is not { } offer) return;
        if (_updating) { StatusText.Text = "FreeW3 is still busy with the update. Try again in a moment."; return; }
        if (!Updater.Installed) { StatusText.Text = $"FreeW3 {offer.Version} is here. This FreeW3 was not installed with the MSI and cannot update itself."; return; }
        var notes = offer.Notes.Length > 900 ? offer.Notes[..900] + "…" : offer.Notes;
        if (MessageBox.Show(this, $"Install FreeW3 {offer.Version}? You now have {Updater.Current}.\n\n{notes}\n\nWindows asks for your permission. FreeW3 then closes and starts again. Your data stays.", "New version", MessageBoxButton.YesNo, MessageBoxImage.Information, MessageBoxResult.Yes) != MessageBoxResult.Yes) return;
        _updating = true;
        var stop = _updateStop = new();
        EngineButton.IsEnabled = false;
        try
        {
            using var http = VpnRoute.CreateHttpClient(_route);
            http.Timeout = TimeSpan.FromMinutes(30);
            var progress = new Progress<double>(v => { if (_updating) StatusText.Text = $"Downloading FreeW3 {offer.Version}: {v:0%}"; });
            var folder = _ready == offer && await Task.Run(() => Updater.Waiting(UpdateFolder, UpdateSource.Built.Key, Updater.Current)) == offer ? Path.Combine(UpdateFolder, "freew3")
                : await Updater.DownloadAsync(http, UpdateSource.Built, offer, UpdateFolder, progress, stop.Token);
            StatusText.Text = $"FreeW3 {offer.Version} has been verified.";
            if (!Updater.Start(folder)) { StatusText.Text = "Not installed: you did not give Windows permission."; return; }
            Log.Info(Log.EngineUpdated, $"Updating FreeW3 from {Updater.Current} to {offer.Version}.");
            Close(); // De installatie wacht tot wij weg zijn.
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException or InvalidDataException or OperationCanceledException or CryptographicException)
        {
            Log.Warn(Log.Problem, $"Could not update FreeW3: {ex.Message}");
            StatusText.Text = $"Could not update: {ex.Message}";
        }
        finally
        {
            _updating = false;
            EngineButton.IsEnabled = true;
        }
    }
}
