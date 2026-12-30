using Microsoft.Win32;
using System.ComponentModel;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace TransparentBrowser;

// Filteren en exporteren in het Pro-paneel.
public partial class MainWindow
{
    private ICollectionView _trafficView = null!;
    private string _trafficSite = "";

    private void StartTrafficView()
    {
        _trafficView = CollectionViewSource.GetDefaultView(_traffic);
        TrafficList.ItemsSource = _trafficView;
        TrafficKind.ItemsSource = TrafficFilter.Kinds;
        TrafficKind.SelectedIndex = 0;
        TrafficType.ItemsSource = TrafficFilter.Types;
        TrafficType.SelectedIndex = 0;
        if (_trafficView is ICollectionViewLiveShaping live)
        {
            live.LiveFilteringProperties.Add(nameof(TrafficEntry.Below)); // Een fout is pas bekend als het antwoord binnen is.
            live.IsLiveFiltering = true;
        }
        _traffic.CollectionChanged += (_, _) => ShowTrafficCount();
    }

    private void TrafficFilter_Changed(object sender, RoutedEventArgs e) => FilterTraffic();

    private void FilterTraffic()
    {
        if (_trafficView is null) return;
        string search = TrafficSearch.Text.Trim();
        int kind = Math.Max(0, TrafficKind.SelectedIndex), type = Math.Max(0, TrafficType.SelectedIndex);
        bool third = TrafficThird.IsChecked == true;
        _trafficSite = TrafficHere.IsChecked == true ? VisiblePage is { } core && Uri.TryCreate(core.Source, UriKind.Absolute, out var uri) ? Domains.Registrable(uri.Host) : "-" : "";
        var site = _trafficSite;
        _trafficView.Filter = search.Length == 0 && kind == 0 && site.Length == 0 && type == 0 && !third ? null : o => TrafficFilter.Match((TrafficEntry)o, search, kind, site, type, third);
        ClearFiltersButton.Visibility = _trafficView.Filter is null ? Visibility.Collapsed : Visibility.Visible;
        ShowTrafficCount();
    }

    private void ClearFilters_Click(object sender, RoutedEventArgs e)
    {
        TrafficSearch.Text = "";
        (TrafficKind.SelectedIndex, TrafficType.SelectedIndex) = (0, 0);
        TrafficHere.IsChecked = TrafficThird.IsChecked = false;
    }

    /// <summary>"Alleen deze site" volgt de pagina die je bekijkt.</summary>
    private void FollowTrafficSite()
    {
        if (TrafficHere.IsChecked == true && (VisiblePage is { } core && Uri.TryCreate(core.Source, UriKind.Absolute, out var uri) ? Domains.Registrable(uri.Host) : "-") != _trafficSite) FilterTraffic();
    }

    private void ShowTrafficCount()
    {
        if (!_strictMode) return;
        int shown = TrafficList.Items.Count;
        TrafficCount.Text = _trafficView.Filter is null ? $"{_traffic.Count} requests" : $"{shown} of {_traffic.Count}";
    }

    private void ClearTraffic_Click(object sender, RoutedEventArgs e) => _traffic.Clear();

    // ---- Exporteren ----

    private void ExportTraffic_Click(object sender, RoutedEventArgs e)
    {
        var chosen = TrafficList.SelectedItems.Count > 1 ? TrafficList.SelectedItems.Cast<TrafficEntry>() : TrafficList.Items.Cast<TrafficEntry>();
        var lines = chosen.OrderBy(t => t.Time).ToList();
        if (lines.Count == 0) { StatusText.Text = "There are no lines to export."; return; }
        var what = $"{lines.Count} {(TrafficList.SelectedItems.Count > 1 ? "selected " : "")}lines";
        var menu = new ContextMenu { PlacementTarget = ExportButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        void Add(string text, string extension, string filter, Func<string> content, bool mark)
        {
            var item = new MenuItem { Header = $"{what} to {text}" };
            item.Click += (_, _) => Export("traffic", extension, filter, content(), mark);
            menu.Items.Add(item);
        }
        Add("CSV (Excel)", "csv", "CSV file|*.csv", () => TrafficFilter.Csv(lines), true);
        Add("JSON", "json", "JSON file|*.json", () => TrafficFilter.Json(lines), false);
        menu.IsOpen = true;
    }

    private void ExportHeaders_Click(object sender, RoutedEventArgs e)
    {
        if (_tab?.Answer is not { } answer) { StatusText.Text = "There are no headers to export yet."; return; }
        Export($"headers {HostOfUrl(answer.Url)}", "txt", "Text file|*.txt", $"{Redactor.Url(answer.Url)}\n{DateTime.Now:yyyy-MM-dd HH:mm}\n\n{HeaderAdvice.Summary(answer, _tab.Security)}\n", false);
    }

    private void ExportDns_Click(object sender, RoutedEventArgs e)
    {
        if (DnsText.Text.Length == 0) { StatusText.Text = "There is no DNS data to export yet."; return; }
        Export($"dns {_dnsHost}", "txt", "Text file|*.txt", $"{DnsTitle.Text}\n{DateTime.Now:yyyy-MM-dd HH:mm}\n\n{DnsText.Text}\n", false);
    }

    /// <param name="mark">Met BOM; zonder toont Excel é en ë verkeerd.</param>
    private void Export(string name, string extension, string filter, string content, bool mark)
    {
        var dialog = new SaveFileDialog { FileName = $"FreeW3 {name} {DateTime.Now:yyyy-MM-dd HHmm}.{extension}", DefaultExt = extension, Filter = filter, AddExtension = true };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            File.WriteAllText(dialog.FileName, content.ReplaceLineEndings("\r\n"), new UTF8Encoding(mark));
            StatusText.Text = $"Saved: {dialog.FileName}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { StatusText.Text = $"Could not save: {ex.Message}"; }
    }
}
