using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace TransparentBrowser;

public sealed record FirewallRow(string When, string Site, string Target, int Count, string Why, string Kinds, FirewallHit Hit)
{
    public override string ToString() => string.Join("  ", new[] { Site, Target, $"{Count}", Why, Kinds }.Where(x => x.Length > 0));
}

public sealed record FirewallRuleRow(string What, string Target, string Where, Action Remove)
{
    public override string ToString() => $"{What}  {Target}  {Where}";
}

/// <summary>Wat de firewall weigerde, en je eigen regels.</summary>
public partial class FirewallPage : UserControl
{
    private readonly BrowserSettings _settings;
    private readonly List<FirewallHit> _hits;
    private readonly Action _changed;

    /// <param name="changed">Na een andere regel: opslaan en de open pagina opnieuw laden.</param>
    public FirewallPage(BrowserSettings settings, List<FirewallHit> hits, Action changed)
    {
        InitializeComponent();
        (_settings, _hits, _changed) = (settings, hits, changed);
        KindBox.ItemsSource = new[] { "All types" }.Concat(Firewall.Parts.Where(p => FirewallParts.Kinds.HasFlag(p.Part)).Select(p => p.Name)).ToList();
        KindBox.SelectedIndex = 0;
        foreach (var (part, name, text) in Firewall.Parts)
        {
            var box = new CheckBox { Content = name, ToolTip = text, Tag = part, Width = 215, Margin = new Thickness(0, 0, 0, 2) };
            System.Windows.Automation.AutomationProperties.SetAutomationId(box, "Part" + part);
            box.Click += Part_Click;
            (FirewallParts.Kinds.HasFlag(part) ? KindParts : GeneralParts).Children.Add(box);
        }
        IsVisibleChanged += (_, _) => { if (IsVisible) ShowList(); };
        ShowList();
    }

    public void ShowList()
    {
        ModeText.Text = Firewall.Describe(_settings);
        var parts = Firewall.PartsOf(_settings);
        foreach (var box in PartBoxes) box.IsChecked = parts.HasFlag((FirewallParts)box.Tag);
        var chosen = Hits.SelectedItems.Cast<FirewallRow>().Select(r => r.Hit).ToHashSet();
        var rows = _hits.OrderByDescending(h => h.Last).Select(h => new FirewallRow($"{h.Last:HH:mm:ss}", h.Site.Length > 0 ? h.Site : "(opened by you)", h.Target, h.Count, Firewall.Explain(h.Reason), string.Join(", ", h.Kinds), h)).ToList();
        Hits.ItemsSource = rows;
        foreach (var row in rows.Where(r => chosen.Contains(r.Hit))) Hits.SelectedItems.Add(row);

        Rules.ItemsSource = _settings.AllFirewallRules.Select(r => new FirewallRuleRow(r.Allow ? "Allow" : "Deny", r.What, (r.Site == Firewall.Everywhere ? "on all sites" : $"on {r.Site}") + (_settings.FirewallTemporary.Contains(r) ? ", until closing" : ""), () => { if (!_settings.FirewallTemporary.Remove(r)) _settings.FirewallRules.Remove(r); }))
            .Concat(_settings.FirewallSites.Select(s => new FirewallRuleRow("On my list", s, "may open in Lockdown", () => _settings.FirewallSites.Remove(s))))
            .Concat(_settings.FirewallInsecure.Select(s => new FirewallRuleRow("Allow without HTTPS", s, "in Strict and Lockdown", () => _settings.FirewallInsecure.Remove(s)))).ToList();
        ShowButtons();
    }

    private IEnumerable<CheckBox> PartBoxes => GeneralParts.Children.OfType<CheckBox>().Concat(KindParts.Children.OfType<CheckBox>());

    private void Preset_Click(object sender, RoutedEventArgs e)
    {
        (_settings.Firewall, _settings.FirewallCustom) = ((FirewallMode)int.Parse((string)((Button)sender).Tag), null);
        Done($"The firewall is set to {Firewall.Name(_settings)}.");
    }

    private void Part_Click(object sender, RoutedEventArgs e)
    {
        var box = (CheckBox)sender;
        var part = (FirewallParts)box.Tag;
        if (part == FirewallParts.Home && box.IsChecked != true && MessageBox.Show(Window.GetWindow(this)!, "Any website can then try to reach your router, NAS, cameras and programs on your PC. A rule for one device is safer.\n\nTurn it off anyway?", "Open up home network", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
        {
            box.IsChecked = true;
            return;
        }
        var parts = PartBoxes.Where(b => b.IsChecked == true).Aggregate(FirewallParts.None, (sum, b) => sum | (FirewallParts)b.Tag);
        // Is het weer precies een van de standen, dan heet het ook zo.
        var same = Enum.GetValues<FirewallMode>().Where(m => Firewall.PartsOf(m) == parts).ToList();
        if (same.Count > 0) (_settings.Firewall, _settings.FirewallCustom) = (same[0], null); else _settings.FirewallCustom = parts;
        Done($"{box.Content}: {(box.IsChecked == true ? "denied" : "allowed")}.");
    }

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog { Title = "Export firewall rules", FileName = "freew3-firewall.json", Filter = "JSON|*.json" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        try { System.IO.File.WriteAllText(dialog.FileName, Firewall.ToJson(_settings)); StateText.Text = $"Saved: {dialog.FileName}. Rules that last until closing are not included."; }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { StateText.Text = $"Could not export: {ex.Message}"; }
    }

    private void Import_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = "Import firewall rules", Filter = "JSON|*.json" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        try
        {
            if (Firewall.Import(_settings, System.IO.File.ReadAllText(dialog.FileName)) is { } count) Done($"{(count == 1 ? "1 rule" : $"{count} rules")} added. The level has not changed.");
            else StateText.Text = "This is not a FreeW3 firewall rules file.";
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { StateText.Text = $"Could not import: {ex.Message}"; }
    }

    private List<FirewallHit> Selected => Hits.SelectedItems.Cast<FirewallRow>().Select(r => r.Hit).ToList();

    private void ShowButtons()
    {
        var hits = Selected;
        AllowHereButton.IsEnabled = hits.Count > 0;
        AllowAllButton.IsEnabled = hits.Any(h => h.Site.Length > 0);
        EmptyButton.IsEnabled = _hits.Count > 0;
        RemoveButton.IsEnabled = Rules.SelectedItems.Count > 0;
        ListButton.IsEnabled = Host(TargetBox.Text) is not null;
        DenyButton.IsEnabled = AllowButton.IsEnabled = ListButton.IsEnabled || TargetBox.Text.Trim() == Firewall.Everywhere;
        FavoritesButton.IsEnabled = _settings.Favorites.Count > 0;
    }

    private void Selection_Changed(object sender, SelectionChangedEventArgs e) => ShowButtons();
    private void Input_Changed(object sender, TextChangedEventArgs e) => ShowButtons();

    /// <summary>facebook.com, https://www.facebook.com/x of 192.168.1.10 → waar de regel over gaat.</summary>
    private static string? Host(string text)
    {
        text = text.Trim();
        return text.Length > 0 && Uri.TryCreate(text.Contains("://") ? text : "http://" + text, UriKind.Absolute, out var uri) && uri.Host.Length > 0 && !text.Contains(' ') ? Firewall.TargetOf(uri.IdnHost) : null;
    }

    private void Done(string state)
    {
        _changed();
        ShowList();
        StateText.Text = state;
    }

    private void AllowHere_Click(object sender, RoutedEventArgs e) => Allow(everywhere: false);
    private void AllowAll_Click(object sender, RoutedEventArgs e) => Allow(everywhere: true);

    private void Allow(bool everywhere)
    {
        var hits = Selected;
        foreach (var hit in hits)
        {
            if (hit.Site.Length > 0) _settings.SetFirewallRule(everywhere ? Firewall.Everywhere : hit.Site, hit.Target, true);
            else _settings.TrustSite(hit.Target, hit.Reason);
            _hits.Remove(hit);
        }
        Done(hits.Count == 1 ? $"{hits[0].Target} is allowed." : $"{hits.Count} rules added.");
    }

    private void Empty_Click(object sender, RoutedEventArgs e)
    {
        _hits.Clear();
        ShowList();
    }

    private void Deny_Click(object sender, RoutedEventArgs e) => Add(false);
    private void Allow_Click(object sender, RoutedEventArgs e) => Add(true);

    private void Add(bool allow)
    {
        if ((TargetBox.Text.Trim() == Firewall.Everywhere ? Firewall.Everywhere : Host(TargetBox.Text)) is not { } target) return;
        int port = 0;
        if (PortBox.Text.Trim().Length > 0 && (!int.TryParse(PortBox.Text.Trim(), out port) || port is < 1 or > 65535)) { StateText.Text = "A port is a number from 1 to 65535, or empty for all ports."; return; }
        var kind = Firewall.Parts.FirstOrDefault(p => p.Name == KindBox.SelectedItem as string).Part;
        var site = SiteBox.Text.Trim().Length == 0 ? Firewall.Everywhere : Host(SiteBox.Text);
        if (site is null) { StateText.Text = "That site is not valid. Use for example example.com, or leave the box empty for all sites."; return; }
        var rule = new FirewallRule(site, target, allow, kind, port);
        bool temporary = TemporaryBox.IsChecked == true;
        _settings.SetFirewallRule(rule, temporary);
        TargetBox.Clear();
        PortBox.Clear();
        KindBox.SelectedIndex = 0;
        Done($"{rule}{(temporary ? ", until you close FreeW3" : "")}.");
    }

    private void List_Click(object sender, RoutedEventArgs e)
    {
        if (Host(TargetBox.Text) is not { } site) return;
        _settings.TrustSite(site, FirewallReason.NotListed);
        TargetBox.Clear();
        Done($"{site} is on your list.");
    }

    private void Favorites_Click(object sender, RoutedEventArgs e)
    {
        int before = _settings.FirewallSites.Count;
        foreach (var favorite in _settings.Favorites) if (Host(favorite.Url) is { } site) _settings.TrustSite(site, FirewallReason.NotListed);
        Done($"{_settings.FirewallSites.Count - before} sites added to your list.");
    }

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        var rows = Rules.SelectedItems.Cast<FirewallRuleRow>().ToList();
        foreach (var row in rows) row.Remove();
        Done(rows.Count == 1 ? "Rule removed." : $"{rows.Count} rules removed.");
    }

    private void Rules_KeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Delete && RemoveButton.IsEnabled) Remove_Click(sender, e); }
}
