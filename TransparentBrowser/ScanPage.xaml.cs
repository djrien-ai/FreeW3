using System.ComponentModel;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;

namespace TransparentBrowser;

/// <summary>De pc laten nakijken met een verse scanner, of buiten Windows om.</summary>
public partial class ScanPage : UserControl
{
    private readonly Func<HttpClient?> _http;
    private readonly string _root;
    private CancellationTokenSource? _stop;

    public ScanPage(string root, Func<HttpClient?> http)
    {
        (_root, _http) = (root, http);
        InitializeComponent();
    }

    public bool Busy => _stop is not null;
    public void Stop() => _stop?.Cancel();

    /// <summary>De VPN verandert: de download stopt. Eens de scanner loopt, gebruikt FreeW3 het netwerk niet meer.</summary>
    public void StopDownload() { if (!_scanning) Stop(); }
    private bool _scanning;

    private async void Scan_Click(object sender, RoutedEventArgs e)
    {
        if (_http() is not { } http) { ScanState.Text = "The VPN is on but not connected, so nothing can be downloaded."; return; }
        _stop = new CancellationTokenSource();
        ScanButton.IsEnabled = false;
        ScanCancelButton.Visibility = Visibility.Visible;
        try
        {
            http.Timeout = Timeout.InfiniteTimeSpan;
            var (outcome, text) = await SafetyScan.RunAsync(http, _root, t => Dispatcher.InvokeAsync(() =>
            {
                if (_stop is null) return;
                ScanState.Text = t;
                if (_scanning = t.StartsWith("Scanning")) ScanCancelButton.Visibility = Visibility.Collapsed;
            }), _stop.Token);
            _stop = null;
            ScanState.Text = text + outcome switch { ScanOutcome.Found => " Do not set a password or lock yet. A scanner can also be wrong; the scan outside Windows gives a second opinion and can remove it.", _ => "" };
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { ScanState.Text = "Not scanned: you did not give Windows permission."; }
        catch (OperationCanceledException) { ScanState.Text = "Stopped."; }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException or Win32Exception) { ScanState.Text = $"Could not scan: {ex.Message}"; }
        finally { _stop = null; _scanning = false; http.Dispose(); ScanButton.IsEnabled = true; ScanCancelButton.Visibility = Visibility.Collapsed; }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Stop();

    private void Offline_Click(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(Window.GetWindow(this)!, "Windows restarts within a minute. Save your work in all programs first. Restart and scan?", "Scan outside Windows", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        try { SafetyScan.StartOffline(); OfflineState.Text = "Asked Microsoft Defender. If the PC does not restart, open Windows Security, Virus and threat protection, Scan options, and choose the offline scan there."; }
        catch (Win32Exception ex) { OfflineState.Text = ex.NativeErrorCode == 1223 ? "Nothing done: you did not give Windows permission." : $"Could not start: {ex.Message}"; }
    }
}
