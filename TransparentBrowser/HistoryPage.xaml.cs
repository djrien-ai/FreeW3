using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace TransparentBrowser;

public sealed record HistoryRow(string When, string What, string Title, string Detail, HistoryEntry? Entry, string? Rule)
{
    public override string ToString() => string.Join("  ", new[] { When, What, Title, Detail }.Where(x => x.Length > 0));
}

/// <summary>Geschiedenis bekijken, doorzoeken, opnieuw openen en verwijderen; ook de onthouden keuzes van de Expertmodus.</summary>
public partial class HistoryPage : UserControl
{
    private static readonly (string Name, HistoryKind? Kind)[] Kinds = [("Everything", null), ("Websites", HistoryKind.Page), ("Tools", HistoryKind.Tool), ("Pro sessions", HistoryKind.Expert), ("Remembered choices", null)];
    private static readonly (string Name, int Days)[] Terms = [("1 week", 7), ("30 days", 30), ("90 days", 90), ("1 year", 365), ("Forever", 0)];
    private readonly HistoryStore _history;
    private readonly PermissionStore _permissions;
    private readonly BrowserSettings _settings;
    private readonly Action<HistoryEntry> _open;
    private readonly Action<bool> _removed; // true: er zijn websites bij.
    private readonly Func<Task> _clearCache;
    private readonly Action _clearAll;
    private readonly bool _ready;

    public HistoryPage(HistoryStore history, PermissionStore permissions, BrowserSettings settings, Action<HistoryEntry> open, Action<bool> removed, Func<Task> clearCache, Action clearAll)
    {
        InitializeComponent();
        (_history, _permissions, _settings, _open, _removed, _clearCache, _clearAll) = (history, permissions, settings, open, removed, clearCache, clearAll);
        KindBox.ItemsSource = Kinds.Select(k => k.Name);
        KindBox.SelectedIndex = 0;
        DaysBox.ItemsSource = Terms.Select(t => t.Name);
        DaysBox.SelectedIndex = Math.Max(0, Array.FindIndex(Terms, t => t.Days == settings.HistoryDays));
        (PagesBox.IsChecked, ToolsBox.IsChecked, ExpertBox.IsChecked) = (settings.KeepPages, settings.KeepTools, settings.KeepExpert);
        _ready = true;
        ShowList();
    }

    private bool ShowsRules => KindBox.SelectedIndex == 4;

    public void ShowList()
    {
        if (!_ready) return;
        ModeText.Text = ShowsRules ? "Requests for which you ticked 'Remember my choice' in Step by step. If you remove a choice, Step by step asks again. These choices are kept in private mode too."
            : _settings.PrivacyEnabled ? "Privacy is on: what you do now is only listed here until you close the browser and is never written to your disk."
            : Secrets.Vault is null ? "The history is stored encrypted on this PC and can only be read with your Windows account." : "The history is stored encrypted on this PC, behind your lock.";
        var search = SearchBox.Text.Trim();
        var rows = ShowsRules
            ? _permissions.All.Select(r => Rule(r.Key, r.Value)).Where(r => search.Length == 0 || r.Detail.Contains(search, StringComparison.OrdinalIgnoreCase)).OrderBy(r => r.Detail).ToList()
            : _history.Find(Kinds[KindBox.SelectedIndex].Kind, search, DateTime.MinValue).Take(5000).Select(e => new HistoryRow($"{e.Time:dd/MM/yyyy HH:mm}",
                e.Kind switch { HistoryKind.Page => "Website", HistoryKind.Tool => "Tool", _ => "Pro" }, e.Title, e.Detail, e, null)).ToList();
        List.ItemsSource = rows;
        StateText.Text = rows.Count == 1 ? "1 entry" : $"{rows.Count} entries";
        List_SelectionChanged(this, null!);
    }

    private static HistoryRow Rule(string key, bool allowed)
    {
        var parts = key.Split('|');
        var query = parts.Length > 2 && parts[2] != PermissionStore.NoQuery ? "  (with a specific query string)" : "";
        return new("", "Choice", allowed ? "Always allow" : "Always block", $"{(parts.Length > 1 ? parts[1] : "")} {parts[0].Replace(":443/", "/").Replace(":80/", "/")}{query}", null, key);
    }

    private List<HistoryRow> Selected => List.SelectedItems.Cast<HistoryRow>().ToList();

    private void Filter_Changed(object sender, EventArgs e) => ShowList();

    private void List_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var selected = Selected;
        RemoveButton.IsEnabled = selected.Count > 0;
        OpenButton.IsEnabled = selected is [{ Entry.Kind: HistoryKind.Page or HistoryKind.Tool }];
        ClearButton.IsEnabled = List.Items.Count > 0;
        var entry = selected.Count == 1 ? selected[0].Entry : null;
        DetailBox.Visibility = entry?.Rows is null ? Visibility.Collapsed : Visibility.Visible;
        DetailBox.Text = entry?.Rows is null ? "" : string.Join(Environment.NewLine, entry.Rows.Select(r => string.Join("   ", r)).Prepend($"{entry.Title}, {entry.Time:dd/MM/yyyy HH:mm}   {entry.Detail}"));
    }

    private void List_MouseDoubleClick(object sender, MouseButtonEventArgs e) { if (OnRow(e)) Open_Click(sender, e); }
    private bool OnRow(MouseButtonEventArgs e) => e.OriginalSource is DependencyObject source && ItemsControl.ContainerFromElement(List, source) is not null; // Niet op een kolomtitel.

    private void List_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Delete) Remove_Click(sender, e);
        if (e.Key == Key.Enter) Open_Click(sender, e);
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        if (OpenButton.IsEnabled && Selected is [{ Entry: { } entry }]) _open(entry);
    }

    private void Remove_Click(object sender, RoutedEventArgs e) => Remove(Selected);

    private void Remove(List<HistoryRow> rows)
    {
        if (rows.Count == 0) return;
        try
        {
            if (rows[0].Rule is not null) _permissions.Remove(rows.Select(r => r.Rule!));
            else
            {
                _history.Remove(rows.Select(r => r.Entry!).ToList());
                _history.Save();
                _removed(rows.Any(r => r.Entry!.Kind == HistoryKind.Page));
            }
            ShowList();
            StateText.Text = rows.Count == 1 ? "1 entry removed." : $"{rows.Count} rules removed.";
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { StateText.Text = $"Could not remove: {ex.Message}"; }
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        var what = KindBox.SelectedIndex == 0 ? "the entire history" : Kinds[KindBox.SelectedIndex].Name.ToLowerInvariant();
        if (ShowsRules) { Confirm("all remembered choices", _permissions.All.Select(r => Rule(r.Key, r.Value)).ToList()); return; }
        var menu = new ContextMenu { PlacementTarget = ClearButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        foreach (var (name, since) in ((string, DateTime)[])[("Last hour", DateTime.Now.AddHours(-1)), ("Today", DateTime.Today), ("Last 7 days", DateTime.Now.AddDays(-7)), ("Everything", DateTime.MinValue)])
        {
            var item = new MenuItem { Header = $"{name}: {what}" };
            item.Click += (_, _) => Confirm($"{what} ({name.ToLowerInvariant()})", _history.Find(Kinds[KindBox.SelectedIndex].Kind, "", since).Select(x => new HistoryRow("", "", "", "", x, null)).ToList());
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    private async void Cache_Click(object sender, RoutedEventArgs e)
    {
        CacheButton.IsEnabled = false;
        try { await _clearCache(); }
        finally { CacheButton.IsEnabled = true; }
    }

    private void Everything_Click(object sender, RoutedEventArgs e) => _clearAll();

    private void Confirm(string what, List<HistoryRow> rows)
    {
        if (rows.Count == 0) { StateText.Text = "There is nothing to erase."; return; }
        if (MessageBox.Show(Window.GetWindow(this)!, $"Erase {what}? This concerns {rows.Count} {(rows.Count == 1 ? "entry" : "entries")}. This cannot be undone.",
                "Erase history", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes) Remove(rows);
    }

    private void Setting_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        (_settings.KeepPages, _settings.KeepTools, _settings.KeepExpert) = (PagesBox.IsChecked == true, ToolsBox.IsChecked == true, ExpertBox.IsChecked == true);
        _settings.HistoryDays = Terms[DaysBox.SelectedIndex].Days;
        _settings.Save();
        _history.Prune(_settings.HistoryDays, DateTime.Now);
        ShowList();
    }
}
