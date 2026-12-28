using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace TransparentBrowser;

/// <param name="Changed">Sluit de vertaalmotor: die houdt de oude talen vast.</param>
/// <param name="Save">false: er is geen slot, dus niet bewaard.</param>
public sealed record TranslateTools(LanguageKit Languages, Func<HttpClient?> Http, Action Changed, Func<OnlineTranslator?> Load, Func<OnlineTranslator?, bool> Save);

public partial class TranslatePage : UserControl
{
    private readonly TranslateTools _tools;
    private CancellationTokenSource? _busy;

    public TranslatePage(TranslateTools tools)
    {
        InitializeComponent();
        _tools = tools;
        var now = tools.Load();
        ServiceBox.SelectedIndex = now is null ? 0 : (int)now.Kind + 1;
        if (now is not null) (AddressBox.Text, ServiceState.Text) = (now.Address, $"In use: {now.Name}.");
        ShowLanguages();
    }

    public void ShowLanguages()
    {
        LanguageList.Children.Clear();
        var pairs = _tools.Languages.Pairs;
        foreach (var (from, to, version) in pairs.OrderBy(p => LanguageCatalog.NameOf(p.From)))
        {
            var name = $"{LanguageCatalog.NameOf(from)} → {LanguageCatalog.NameOf(to)}";
            var remove = new Button { Content = "Remove", IsEnabled = _busy is null };
            AutomationProperties.SetName(remove, $"Remove {name}");
            remove.Click += (_, _) =>
            {
                _tools.Changed();
                try { _tools.Languages.Remove(from, to); LanguagesState.Text = $"{name} was removed."; }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { LanguagesState.Text = $"Could not remove it: {ex.Message}"; }
                ShowLanguages();
            };
            DockPanel.SetDock(remove, Dock.Right);
            LanguageList.Children.Add(new DockPanel { Margin = new Thickness(0, 6, 0, 0), Children = { remove, new TextBlock { Text = $"{name}   version {version}", VerticalAlignment = VerticalAlignment.Center } } });
        }
        NoneText.Visibility = pairs.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        LanguagesUpdateButton.Visibility = _busy is null && pairs.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        LanguagesStopButton.Visibility = LanguagesBar.Visibility = _busy is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private async void Update_Click(object sender, RoutedEventArgs e)
    {
        using var http = _tools.Http();
        if (http is null) { LanguagesState.Text = "The VPN is on but not connected. Nothing is downloaded."; return; }
        using var stop = _busy = new CancellationTokenSource();
        LanguagesState.Text = "Looking for newer versions…";
        ShowLanguages();
        try
        {
            _tools.Changed();
            bool fresh = await _tools.Languages.UpdateAsync(http, new Progress<(string Text, double Part)>(p => { if (_busy is not null) (LanguagesState.Text, LanguagesBar.Value) = (p.Text, p.Part); }), stop.Token);
            LanguagesState.Text = fresh ? "The languages were updated." : "You have the latest version of every language.";
        }
        catch (OperationCanceledException) { LanguagesState.Text = "Stopped. Your languages stayed as they were."; }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException or KeyNotFoundException or InvalidOperationException) { LanguagesState.Text = $"Could not update: {ex.Message}"; }
        finally { _busy = null; ShowLanguages(); }
    }

    private void Stop_Click(object sender, RoutedEventArgs e) => _busy?.Cancel();

    private void Service_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (KeyPanel is null) return;
        AddressPanel.Visibility = ServiceBox.SelectedIndex == 2 ? Visibility.Visible : Visibility.Collapsed;
        KeyPanel.Visibility = ServiceBox.SelectedIndex > 0 ? Visibility.Visible : Visibility.Collapsed;
        KeyText.Text = ServiceBox.SelectedIndex == 1 ? "API key, from your account page at deepl.com. Not your password." : "API key, if your server asks for one.";
        ServiceState.Text = "";
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (ServiceBox.SelectedIndex == 0) { _tools.Save(null); KeyBox.Clear(); ServiceState.Text = "No online service. Pages are only translated on this PC."; return; }
        var (kind, key, address) = ((OnlineKind)(ServiceBox.SelectedIndex - 1), KeyBox.Password.Trim(), AddressBox.Text.Trim());
        if (key.Length == 0 && _tools.Load() is { } now && now.Kind == kind && (kind == OnlineKind.DeepL || now.Address == address)) key = now.Key; // Een leeg vak laat de sleutel zoals hij was.
        if (OnlineTranslator.Problem(kind, key, address) is { } problem) { ServiceState.Text = problem; return; }
        var service = new OnlineTranslator(kind, key, kind == OnlineKind.DeepL ? "" : address);
        if (!_tools.Save(service)) { ServiceState.Text = "Not saved. FreeW3 only keeps this behind a lock."; return; }
        KeyBox.Clear();
        ServiceState.Text = $"Saved. You can now choose {service.Name} in the translation bar. FreeW3 still translates on this PC unless you choose otherwise.";
    }
}
