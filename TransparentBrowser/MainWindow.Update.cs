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

    /// <param name="asked">Je klikte zelf op Update: dan zeggen we ook dat er niets is, of wat er misging.</param>
    private async Task CheckAppAsync(bool asked)
    {
        if (!UpdateSource.Built.Ready || _updating || _settings.VpnEnabled && _route is null) return;
        try
        {
            using var http = VpnRoute.CreateHttpClient(_route);
            http.Timeout = TimeSpan.FromSeconds(30);
            AddTraffic($"BROWSER  GET     {UpdateSource.Built.Latest}{Updater.ManifestName}");
            _offer = await Updater.CheckAsync(http, UpdateSource.Built);
            _settings.LastAppCheckUtc = DateTime.UtcNow;
            _settings.Save();
            if (_offer is not null) StatusText.Text = $"FreeW3 {_offer.Version} is here. Click 'Update' to install it.";
            else if (asked) StatusText.Text += $" FreeW3 {Updater.Current} is the latest version.";
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException or OperationCanceledException)
        {
            Log.Warn(Log.Problem, $"Could not look for a new FreeW3: {ex.Message}");
            if (asked || ex is InvalidDataException) StatusText.Text = $"Could not look for a new FreeW3: {ex.Message}";
        }
        ShowButtons();
    }

    private async Task InstallAppAsync()
    {
        if (_offer is not { } offer || _updating) return;
        if (!Updater.Installed) { StatusText.Text = $"FreeW3 {offer.Version} is here. This FreeW3 was not installed with the MSI and cannot update itself."; return; }
        var notes = offer.Notes.Length > 900 ? offer.Notes[..900] + "…" : offer.Notes;
        if (MessageBox.Show(this, $"Install FreeW3 {offer.Version}? You now have {Updater.Current}.\n\n{notes}\n\nWindows asks for your permission. FreeW3 then closes and starts again. Your data stays.", "New version", MessageBoxButton.YesNo, MessageBoxImage.Information, MessageBoxResult.Yes) != MessageBoxResult.Yes) return;
        _updating = true;
        EngineButton.IsEnabled = false;
        try
        {
            using var http = VpnRoute.CreateHttpClient(_route);
            http.Timeout = TimeSpan.FromMinutes(30);
            var progress = new Progress<double>(v => { if (_updating) StatusText.Text = $"Downloading FreeW3 {offer.Version}: {v:0%}"; });
            var folder = await Updater.DownloadAsync(http, UpdateSource.Built, offer, Path.Combine(DataFolder, "updates"), progress, default);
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
