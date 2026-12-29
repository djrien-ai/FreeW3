using System.Windows;
using System.Windows.Controls;

namespace TransparentBrowser;

/// <summary>Met wie de motor praat, en wat daarvan niet mag.</summary>
public partial class EnginePage : UserControl
{
    private sealed record Line(string Host, string What, string State, int Times, string Down, string Up, string Last);

    private readonly BrowserSettings _settings;
    private readonly Func<Gatekeeper?> _gate;
    private readonly Func<string> _state;

    public EnginePage(BrowserSettings settings, Func<Gatekeeper?> gate, Func<string> state)
    {
        InitializeComponent();
        (_settings, _gate, _state) = (settings, gate, state);
        IsVisibleChanged += (_, _) => { if (IsVisible) Show(); };
        Show();
    }

    private bool Denied(string host) => EngineServices.Denied(host, _settings.BlockTelemetry, _settings.EngineBlocked, _settings.EngineAllowed);

    public void Show()
    {
        var chosen = (ContactList.SelectedItem as Line)?.Host;
        TelemetryBox.IsChecked = _settings.BlockTelemetry;
        StateText.Text = _state();
        var all = _gate()?.Contacts ?? [];
        // Wat je zelf blokkeerde, blijft zichtbaar, ook als de motor er nu niet om vraagt.
        var lines = all.Where(c => EngineOnlyBox.IsChecked != true || c.ByEngine).Select(c => new Line(c.Host, EngineServices.Of(c.Host)?.Text ?? (c.ByEngine ? "No page asked for this" : "Asked for by a page"),
                Denied(c.Host) ? "blocked" : c.Problem.Length > 0 ? "failed" : "allowed", c.Count, Size(c.Down), Size(c.Up), c.Last.ToString("HH:mm:ss")))
            .Concat(_settings.EngineBlocked.Where(h => all.All(c => c.Host != h)).Select(h => new Line(h, EngineServices.Of(h)?.Text ?? "Your choice", "blocked", 0, "", "", ""))).ToList();
        ContactList.ItemsSource = lines;
        ContactList.SelectedItem = lines.FirstOrDefault(l => l.Host == chosen);
        ResetButton.IsEnabled = _settings.EngineBlocked.Count + _settings.EngineAllowed.Count > 0;
        List_Changed(this, null);
    }

    private static string Size(long bytes) => bytes < 1024 ? $"{bytes} B" : bytes < 1 << 20 ? $"{bytes / 1024.0:0.#} kB" : $"{bytes / 1048576.0:0.#} MB";

    private void List_Changed(object sender, SelectionChangedEventArgs? e)
    {
        BlockButton.IsEnabled = ContactList.SelectedItem is Line;
        BlockButton.Content = ContactList.SelectedItem is Line line && Denied(line.Host) ? "Allow" : "Block";
    }

    private void Block_Click(object sender, RoutedEventArgs e)
    {
        if (ContactList.SelectedItem is not Line { Host: var host }) return;
        bool block = !Denied(host);
        if (block && EngineServices.Of(host) is { Keep: true } service && MessageBox.Show(Window.GetWindow(this)!, $"{host}\n{service.Text}.\n\nBlocking this makes browsing less safe. Block it anyway?", "Engine traffic", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        // Een nieuwe lijst: de poortwachter leest ze op een andere draad.
        _settings.EngineBlocked = [.. _settings.EngineBlocked.Where(h => h != host), .. block ? new[] { host } : []];
        _settings.EngineAllowed = [.. _settings.EngineAllowed.Where(h => h != host)];
        if (!block && Denied(host)) _settings.EngineAllowed = [.. _settings.EngineAllowed, host];
        Apply();
    }

    private void Apply() { _settings.Save(); _gate()?.Recheck(); Show(); }
    private void Reset_Click(object sender, RoutedEventArgs e) { (_settings.EngineBlocked, _settings.EngineAllowed) = ([], []); Apply(); }
    private void Telemetry_Click(object sender, RoutedEventArgs e) { _settings.BlockTelemetry = TelemetryBox.IsChecked == true; Apply(); }
    private void Filter_Click(object sender, RoutedEventArgs e) => Show();
    private void Refresh_Click(object sender, RoutedEventArgs e) => Show();
}
