using Microsoft.Web.WebView2.Core;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;

namespace TransparentBrowser;

// Volledig scherm: een video op een site, de videospeler, of de hele browser met F11.
public partial class MainWindow
{
    private FullScreen? _full;
    private BrowserTab? _fullTab; // Het tabblad dat groot staat.

    private FullScreen Full => _full ??= new FullScreen(this, on =>
    {
        TopArea.Visibility = BottomArea.Visibility = BarsArea.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        if (_strictMode && _trafficWindow is null) PlaceTraffic(visible: !on);
    });

    private FullScreen FullOf(BrowserTab tab) => tab.Float?.Full ?? Full;

    /// <summary>De pagina zelf vraagt het, bijvoorbeeld met de knop in een video. Esc en de knop in de video werken gewoon.</summary>
    private void PageFullScreen(BrowserTab tab, CoreWebView2 core)
    {
        if (tab == _panelTab) return; // De chat in het zijpaneel vult alleen dat paneel.
        bool visible = tab.Float is not null || tab == _tab;
        if (core.ContainsFullScreenElement && visible) EnterFull(tab, $"{(Uri.TryCreate(core.Source, UriKind.Absolute, out var uri) && uri.Host.Length > 0 && !StartPage.Is(core.Source) && !DocPage.Is(core.Source) ? uri.Host : "This page")} is now full screen. Press Esc to exit.");
        else if (core.ContainsFullScreenElement) LeavePage(tab);
        else if (tab.PageIsFull) LeaveFull(tab);
        tab.PageIsFull = core.ContainsFullScreenElement && visible;
    }

    private void EnterFull(BrowserTab tab, string hint)
    {
        var full = FullOf(tab);
        if (full.On) return;
        if (tab.Float is null) _fullTab = tab;
        full.Enter(hint);
        if (tab.Inner is PlayerPage player) player.ShowFull(true);
    }

    private void LeaveFull(BrowserTab tab)
    {
        if (tab.Float is null) _fullTab = null;
        if (tab.Inner is PlayerPage player) player.ShowFull(false);
        if (tab.PageIsFull) { tab.PageIsFull = false; LeavePage(tab); }
        FullOf(tab).Leave();
    }

    private static void LeavePage(BrowserTab tab)
    {
        try { if (tab.Core is { ContainsFullScreenElement: true } core) _ = core.ExecuteScriptAsync("document.exitFullscreen()"); }
        catch (Exception ex) when (ex is InvalidOperationException or COMException) { }
    }

    /// <summary>F11, of de knop en de toetsen van de speler.</summary>
    internal void ToggleFull(BrowserTab tab)
    {
        if (FullOf(tab).On) LeaveFull(tab);
        else EnterFull(tab, tab.Inner is PlayerPage ? "Press Esc to exit full screen." : "Press F11 to exit full screen.");
    }

    /// <summary>Alles terug naar gewoon: bij het vergrendelen en als de motor stopt.</summary>
    private void LeaveAllFull()
    {
        if (_fullTab is { } tab) LeaveFull(tab);
        foreach (var window in _floats) if (window.Full.On) LeaveFull(window.Tab);
    }

    internal bool FullKey(BrowserTab? tab, KeyEventArgs e)
    {
        if (e.Key != Key.F11 || tab is null) return false;
        e.Handled = true;
        if (!e.IsRepeat) ToggleFull(tab);
        return true;
    }
}
