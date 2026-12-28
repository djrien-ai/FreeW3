using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace TransparentBrowser;

// Gesloten tabbladen terughalen, en verdergaan waar je gebleven was.
public partial class MainWindow
{
    private static string TabsFile => Path.Combine(DataFolder, "tabbladen.dat");
    private readonly List<KeptTab> _closed = []; // De laatste achteraan; alleen in het geheugen.
    private string _tabsWritten = "";
    private bool _tabsRead, _tabsDone;

    private KeptTab? Keep(BrowserTab tab) =>
        tab is { Inner: null, ForTool: false } && tab.CurrentUrl is { } url && IsWebUri(url) && !StartPage.Is(url) ? new(WithoutLogin(url), tab.Title, _settings.PrivacyEnabled) : null;

    private void RememberClosed(BrowserTab tab)
    {
        if (Keep(tab) is not { } kept) return;
        _closed.Add(kept);
        if (_closed.Count > 25) _closed.RemoveAt(0);
    }

    private async Task ReopenAsync(KeptTab? kept = null)
    {
        kept ??= _closed.LastOrDefault();
        if (kept is null) { StatusText.Text = "No closed tabs to reopen."; return; }
        if (await OpenTabAsync(kept.Url) is not null) _closed.Remove(kept);
    }

    private void NewTabMenu_Opened(object sender, RoutedEventArgs e)
    {
        var menu = (ContextMenu)sender;
        menu.Items.Clear();
        if (_closed.Count == 0) menu.Items.Add(new MenuItem { Header = "No closed tabs", IsEnabled = false });
        foreach (var kept in Enumerable.Reverse(_closed).Take(12))
        {
            var item = new MenuItem { Header = new TextBlock { Text = kept.Title, MaxWidth = 380, TextTrimming = TextTrimming.CharacterEllipsis }, ToolTip = kept.Url };
            System.Windows.Automation.AutomationProperties.SetName(item, $"Reopen {kept.Title}");
            item.Click += async (_, _) => await ReopenAsync(kept);
            menu.Items.Add(item);
        }
    }

    /// <summary>Zet de tabbladen van de vorige keer klaar. In Privacy nooit.</summary>
    private void ReadTabs()
    {
        if (_tabsRead) return;
        _tabsRead = true;
        if (!_settings.RestoreTabs || _settings.PrivacyEnabled || _tabs.Count > 0 || KeptTabs.Read(TabsFile) is not { } kept) return;
        foreach (var tab in kept.Tabs) _tabs.Add(new BrowserTab(tab.Url) { Title = tab.Title });
        _resume = kept.Active;
    }

    /// <summary>Regelmatig en bij het sluiten, zodat je ook na een crash verder kunt.</summary>
    private void SaveTabs(bool last = false)
    {
        // Voor ze gelezen zijn, zou dit de vorige keer overschrijven. Wat in Privacy open is, komt nooit op schijf.
        if (!_tabsRead || _tabsDone || _settings.PrivacyEnabled) return;
        _tabsDone = last;
        try
        {
            if (!_settings.RestoreTabs || _settings.ClearCookiesOnExit) { File.Delete(TabsFile); _tabsWritten = ""; return; }
            var open = _tabs.Concat(_floats.Select(f => f.Tab)).Select(t => (Tab: t, Kept: Keep(t))).Where(t => t.Kept is not null).ToList();
            var tabs = new KeptTabs(open.Select(t => t.Kept!).Take(KeptTabs.Most).ToList(), Math.Max(0, open.FindIndex(t => t.Tab == _tab)));
            var now = JsonSerializer.Serialize(tabs);
            if (now == _tabsWritten) return;
            tabs.Write(TabsFile);
            _tabsWritten = now;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException) { StatusText.Text = $"Open tabs not remembered: {ex.Message}"; }
    }

    /// <summary>Hoort bij het wissen van de geschiedenis.</summary>
    private void ForgetClosed()
    {
        _closed.Clear();
        _tabsWritten = "";
        try { File.Delete(TabsFile); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
