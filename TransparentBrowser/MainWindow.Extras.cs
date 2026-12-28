using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;
using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace TransparentBrowser;

// SSH, VLC, torrents en IRC.
public partial class MainWindow
{
    private VlcSuite? _vlcSuite;
    private VlcSuite Vlc => _vlcSuite ??= new VlcSuite(DataFolder);

    private void StopInner(BrowserTab tab)
    {
        if (tab.Inner is PlayerPage player) player.Stop();
        if (tab.Inner is ScanPage scan) scan.Stop();
        if (tab.Inner is ConnectionsPage cloud) cloud.Stop();
        if (tab.Inner is IrcPage irc) irc.Stop();
        if (tab.Inner is SshPage ssh) ssh.Stop();
        if (tab.Inner is CheckPage check) _closingChecks.Add(check.CloseAsync());
    }

    private void Apps_Click(object sender, RoutedEventArgs e)
    {
        var menu = new System.Windows.Controls.ContextMenu { PlacementTarget = AppsButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom, FontFamily = SystemFonts.MessageFontFamily, FontSize = 14 };
        void Add(string text, string keys, Action action)
        {
            var item = new System.Windows.Controls.MenuItem { Header = text, InputGestureText = keys };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
        Add("Open file from PC…", "Ctrl+O", AskOpenFile);
        Add("Files in FreeW3", "Ctrl+J", () => _ = ShowFilesAsync());
        menu.Items.Add(new System.Windows.Controls.Separator());
        Add("Translate page", "Ctrl+Shift+Y", ShowTranslateBar);
        Add("Passwords", "", () => _ = ShowPasswordsAsync());
        Add("SSH terminal", "", () => _ = ShowSshAsync());
        Add("Torrents", "", () => _ = ShowTorrentsAsync());
        Add("IRC", "", () => _ = ShowIrcAsync());
        Add("Tor Browser", "", () => _ = OpenInTorAsync(null));
        Add("Components: ZetaOffice, VLC and more", "", () => _ = OpenComponentsAsync());
        menu.Items.Add(new System.Windows.Controls.Separator());
        Add("Help and FAQ", "F1", () => _ = OpenTabAsync(StartPage.Help));
        menu.IsOpen = true;
    }

    // ---- VLC ----

    /// <summary>Formaten die de browser zeker niet kent, gaan meteen naar VLC.</summary>
    private static bool NeedsVlc(string name) => Path.GetExtension(name).ToLowerInvariant() is ".avi" or ".wmv" or ".flv" or ".mpg" or ".mpeg" or ".ts" or ".m2ts" or ".3gp" or ".wma" or ".mka";

    private async Task PlayAsync(OpenDocument document)
    {
        if (Vlc.Program is not { } folder)
        {
            StatusText.Text = $"FreeW3 needs VLC for {document.Name}. Click Add and then open the file again.";
            await OpenComponentsAsync();
            return;
        }
        if (document.Stored is { } stored && AllTabs.FirstOrDefault(t => t.Inner is PlayerPage p && p.File == stored) is { } open) { await ShowTabAsync(open); return; }
        try
        {
            var player = new PlayerPage(folder, document.Open(), document.Stored);
            player.FullScreenAsked += () => { if (AllTabs.FirstOrDefault(t => t.Inner == player) is { } tab) ToggleFull(tab); };
            await OpenInnerAsync(player, document.Name);
            StatusText.Text = $"{document.Name}, played by VLC.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { StatusText.Text = $"Could not play: {ex.Message}"; }
    }

    /// <summary>Een magneetlink op een site. Andere programma's start een site nooit zonder dat Windows het vraagt.</summary>
    private void OnExternalLink(CoreWebView2LaunchingExternalUriSchemeEventArgs args)
    {
        if (!args.Uri.StartsWith("magnet:", StringComparison.OrdinalIgnoreCase)) return;
        args.Cancel = true;
        var link = args.Uri;
        bool clicked = args.IsUserInitiated;
        Dispatcher.InvokeAsync(async () =>
        {
            if (clicked && MessageBox.Show(this, $"Add this torrent?\n\n{(link.Length > 200 ? link[..200] + "…" : link)}", "Magnet link", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes) await AddTorrentAsync(link, null);
        });
    }

    // ---- IRC ----

    private async Task ShowIrcAsync()
    {
        if (AllTabs.FirstOrDefault(t => t.Inner is IrcPage) is { } open) { await ShowTabAsync(open); return; }
        await OpenInnerAsync(new IrcPage(_settings, () => (!_settings.VpnEnabled || _route is not null, _route)), "IRC");
    }

    /// <summary>De weg naar buiten is veranderd: wat nog langs de oude ging, stopt.</summary>
    private void StopDirect()
    {
        _signInStop?.Cancel();
        _addingLanguage?.Cancel();
        foreach (var tab in AllTabs) if (tab.Translation is { Online: not null } job) { job.Stop.Cancel(); job.Text = "Stopped, because the connection changed. Press Translate to go on."; }
        foreach (var page in AllTabs.Select(t => t.Inner)) { (page as ConnectionsPage)?.Stop(); (page as ScanPage)?.StopDownload(); (page as FavoritesPage)?.StopCare(); }
    }

    private async Task RouteChangedAsync()
    {
        StopDirect();
        foreach (var page in AllTabs.Select(t => t.Inner).OfType<IrcPage>()) if (page.Connected) page.Stop("the VPN has changed. Connect again.");
        foreach (var page in AllTabs.Select(t => t.Inner).OfType<SshPage>()) if (page.ViaVpn) page.Stop("The VPN has changed. Connect again.");
        await RestartTorrentsAsync();
    }

    // ---- SSH ----

    // Elke verbinding heeft haar eigen tabblad.
    private SshBook? _sshBook;
    private async Task ShowSshAsync(string host = "")
    {
        if (AllTabs.FirstOrDefault(t => t.Inner is SshPage { Connected: false }) is { } open) { await ShowTabAsync(open); if (host.Length > 0) ((SshPage)open.Inner!).Prepare(host); return; }
        SshPage? page = null;
        page = new SshPage(_sshBook ??= SshBook.Load(Path.Combine(DataFolder, "ssh.dat")), () => (!_settings.VpnEnabled || _route is not null, _route), () => _environment, title => { if (AllTabs.FirstOrDefault(t => t.Inner == page) is { } tab) tab.Title = title; });
        await OpenInnerAsync(page, "SSH terminal");
        if (host.Length > 0) page.Prepare(host);
    }
}
