using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace TransparentBrowser;

public sealed record RightRow(string Key, string Site, string Name, string Rule) { public override string ToString() => $"{Site}  {Name}  {Rule}"; }

/// <summary>Alle toestemmingen van sites op één plaats.</summary>
public partial class RightsPage : UserControl
{
    private readonly Func<Dictionary<string, bool>> _rights;
    private readonly Action _save;

    public RightsPage(Func<Dictionary<string, bool>> rights, Action save)
    {
        (_rights, _save) = (rights, save);
        InitializeComponent();
        IsVisibleChanged += (_, _) => { if (IsVisible) ShowList(); };
        ShowList();
    }

    public void ShowList()
    {
        var chosen = Selected;
        var rows = _rights().OrderBy(r => r.Key).Select(r => { int bar = r.Key.LastIndexOf('|'); return new RightRow(r.Key, r.Key[..Math.Max(0, bar)].Replace("https://", ""), SiteRights.NameOf(r.Key[(bar + 1)..]), r.Value ? "Allowed" : "Blocked"); }).ToList();
        RightsList.ItemsSource = rows;
        foreach (var row in rows.Where(r => chosen.Contains(r.Key))) RightsList.SelectedItems.Add(row);
        RightsState.Text = rows.Count == 0 ? "No site has a permission yet." : "Changes apply the next time the site asks. Reload the page to stop something that is running.";
        ShowButtons();
    }

    private List<string> Selected => RightsList.SelectedItems.Cast<RightRow>().Select(r => r.Key).ToList();
    private void ShowButtons() => AllowRightButton.IsEnabled = BlockRightButton.IsEnabled = ForgetRightButton.IsEnabled = RightsList.SelectedItems.Count > 0;
    private void List_Changed(object sender, SelectionChangedEventArgs e) => ShowButtons();
    private void List_KeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Delete) Change(null); }
    private void Allow_Click(object sender, RoutedEventArgs e) => Change(true);
    private void Block_Click(object sender, RoutedEventArgs e) => Change(false);
    private void Forget_Click(object sender, RoutedEventArgs e) => Change(null);

    private void Change(bool? allow)
    {
        foreach (var key in Selected) if (allow is { } value) _rights()[key] = value; else _rights().Remove(key);
        _save();
        ShowList();
    }
}
