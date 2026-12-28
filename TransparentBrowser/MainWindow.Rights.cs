using Microsoft.Web.WebView2.Core;
using System.Runtime.InteropServices;
using System.Windows;

namespace TransparentBrowser;

// Een site die je camera, microfoon, locatie of zo wil: vragen in een balk boven de pagina.
public partial class MainWindow
{
    private sealed record RightAsked(BrowserTab Tab, string Key, string Text, Action<bool> Answer);

    private readonly List<RightAsked> _rightsAsked = [];
    private readonly Dictionary<string, bool> _privateRights = []; // In Privacy: tot je die uitzet of FreeW3 sluit.

    private Dictionary<string, bool> Rights => _settings.PrivacyEnabled ? _privateRights : _settings.SiteRights;

    private void OnPermission(BrowserTab tab, CoreWebView2 core, CoreWebView2PermissionRequestedEventArgs args)
    {
        if (!SiteRights.Asks(args.PermissionKind.ToString())) return;
        args.SavesInProfile = false; // FreeW3 houdt het zelf bij, zodat je het op één plaats terugvindt.
        args.Handled = true;
        if (StartPage.Is(args.Uri)) { args.State = args.PermissionKind == CoreWebView2PermissionKind.ClipboardRead ? CoreWebView2PermissionState.Allow : CoreWebView2PermissionState.Deny; return; }
        if (tab.ForTool || SiteRights.Key(args.Uri, core.Source, args.PermissionKind.ToString()) is not { } key) { args.State = CoreWebView2PermissionState.Deny; return; }
        if (Rights.TryGetValue(key, out var known)) { args.State = known ? CoreWebView2PermissionState.Allow : CoreWebView2PermissionState.Deny; return; }

        var deferral = args.GetDeferral();
        RightAsked asked = null!;
        Action refuse = null!;
        void Finish(bool allow)
        {
            if (!_rightsAsked.Remove(asked)) return;
            tab.Waiting.Remove(refuse);
            try { args.State = allow ? CoreWebView2PermissionState.Allow : CoreWebView2PermissionState.Deny; deferral.Complete(); }
            catch (Exception ex) when (ex is InvalidOperationException or COMException) { } // De pagina is al weg.
            ShowRights();
        }
        refuse = () => Finish(false);
        var site = key[..key.IndexOf('|')].Replace("https://", "");
        asked = new(tab, key, $"{site} wants to {SiteRights.Question(args.PermissionKind.ToString())}.", Finish);
        _rightsAsked.Add(asked);
        tab.Waiting.Add(refuse);
        ShowRights();
    }

    /// <summary>Een andere pagina in dit tabblad: de oude vraag is weg.</summary>
    private void DropRights(BrowserTab tab) { foreach (var asked in _rightsAsked.Where(r => r.Tab == tab).ToList()) asked.Answer(false); }

    private RightAsked? _rightShown;

    private void ShowRights()
    {
        _rightShown = _rightsAsked.FirstOrDefault(r => r.Tab == _tab || r.Tab.Float is not null || r.Tab == _panelTab);
        RightsBar.Visibility = _rightShown is null ? Visibility.Collapsed : Visibility.Visible;
        RightsText.Text = _rightShown?.Text ?? "";
    }

    private void Right(bool allow, bool always)
    {
        if (_rightShown is not { } shown) return;
        if (always)
        {
            Rights[shown.Key] = allow;
            if (!_settings.PrivacyEnabled) _settings.Save();
            foreach (var page in AllTabs.Select(t => t.Inner).OfType<RightsPage>()) page.ShowList();
        }
        foreach (var same in _rightsAsked.Where(r => r == shown || always && r.Key == shown.Key).ToList()) same.Answer(allow);
    }

    private void RightsOnce_Click(object sender, RoutedEventArgs e) => Right(true, false);
    private void RightsAlways_Click(object sender, RoutedEventArgs e) => Right(true, true);
    private void RightsBlock_Click(object sender, RoutedEventArgs e) => Right(false, true);
    private void RightsClose_Click(object sender, RoutedEventArgs e) => Right(false, false);

    private async void Rights_Click(object sender, RoutedEventArgs e)
    {
        if (AllTabs.FirstOrDefault(t => t.Inner is RightsPage) is { } open) { (open.Inner as RightsPage)!.ShowList(); await ShowTabAsync(open); return; }
        await OpenInnerAsync(new RightsPage(() => Rights, () => { if (!_settings.PrivacyEnabled) _settings.Save(); }), "Site permissions");
    }

    /// <summary>Wat de motor vroeger zelf onthield, wordt een regel van FreeW3. Anders zou die er niet meer naar vragen en stond het nergens.</summary>
    private async Task TakeOverRightsAsync(CoreWebView2 core)
    {
        if (_settings.PrivacyEnabled) return;
        try
        {
            bool found = false;
            foreach (var old in await core.Profile.GetNonDefaultPermissionSettingsAsync())
            {
                if (!SiteRights.Asks(old.PermissionKind.ToString()) || SiteRights.Key(old.PermissionOrigin, old.PermissionOrigin, old.PermissionKind.ToString()) is not { } key) continue;
                if (old.PermissionState != CoreWebView2PermissionState.Default) { _settings.SiteRights.TryAdd(key, old.PermissionState == CoreWebView2PermissionState.Allow); found = true; }
                await core.Profile.SetPermissionStateAsync(old.PermissionKind, old.PermissionOrigin, CoreWebView2PermissionState.Default);
            }
            if (found) _settings.Save();
        }
        catch (Exception ex) when (ex is InvalidOperationException or COMException or ArgumentException or System.IO.IOException or UnauthorizedAccessException) { Log.FileOnly($"Site permissions not taken over: {ex.GetType().Name}"); }
    }
}
