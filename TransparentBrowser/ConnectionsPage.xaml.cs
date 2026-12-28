using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace TransparentBrowser;

/// <summary>Wat dit tabblad van de browser nodig heeft.</summary>
/// <param name="Allowed">Mag er nu gekoppeld worden? Vraagt zo nodig eerst een slot.</param>
public sealed record CloudActions(Func<CloudBook> Book, CloudApps Apps, Func<HttpClient?> Http, Func<bool> Allowed, Func<CloudKind, Task> SignIn, Action<CloudLink> MakeBackup, Func<string, bool> Restore, string Work);

/// <summary>Koppelingen met Google Drive, OneDrive en je eigen server: maken, bekijken en weer verbreken.</summary>
public partial class ConnectionsPage : UserControl
{
    private readonly CloudActions _do;
    private CancellationTokenSource? _busy;
    private CloudLink? _shown;

    public ConnectionsPage(CloudActions actions)
    {
        _do = actions;
        InitializeComponent();
        ShowCards();
    }

    public void Stop() => _busy?.Cancel();

    public static bool Known(Exception ex) => ex is HttpRequestException or IOException or UnauthorizedAccessException or InvalidDataException or CryptographicException or JsonException or System.Xml.XmlException or KeyNotFoundException or InvalidOperationException or FormatException or OperationCanceledException;

    public void ShowCards(string? state = null)
    {
        Cards.Children.Clear();
        foreach (var kind in Enum.GetValues<CloudKind>())
        {
            var link = _do.Book().Links.FirstOrDefault(l => l.Kind == kind);
            var name = new CloudLink { Kind = kind }.Name;
            var buttons = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
            void Add(string id, string text, Action action, bool main = false)
            {
                var button = new Button { Content = text, Margin = new Thickness(0, 0, 8, 0), IsEnabled = _busy is null };
                if (main) button.SetResourceReference(StyleProperty, "AccentButtonStyle");
                AutomationProperties.SetAutomationId(button, id + kind);
                AutomationProperties.SetName(button, $"{text}: {name}");
                button.Click += (_, _) => action();
                buttons.Children.Add(button);
            }
            string text = kind switch
            {
                CloudKind.Google => "FreeW3 only sees files it made itself, not the rest of your Drive.",
                CloudKind.OneDrive => "FreeW3 only gets its own folder under Apps, not the rest of your OneDrive.",
                _ => "Your own server. FreeW3 makes a folder 'FreeW3 backups' there."
            };
            if (link is not null)
            {
                text = $"Connected{(link.Account.Length > 0 ? $" as {link.Account}" : "")} since {link.Since:dd/MM/yyyy}. {(link.LastBackup == default ? "No backup made yet." : $"Last backup: {link.LastBackup:dd/MM/yyyy HH:mm}.")}";
                Add("CloudBackup", "Make backup", () => _do.MakeBackup(link), true);
                Add("CloudShow", "Show backups", async () => await ShowFilesAsync(link));
                Add("CloudDisconnect", "Disconnect", async () => await DisconnectAsync(link));
            }
            else if (_do.Apps.Has(kind)) Add("CloudConnect", "Connect", async () => await ConnectAsync(kind), true);
            else text += " Not available yet: FreeW3 still has to be registered there.";
            var panel = new StackPanel();
            panel.Children.Add(new TextBlock { Text = name, FontSize = 16, FontWeight = FontWeights.SemiBold });
            var about = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
            AutomationProperties.SetAutomationId(about, "CloudText" + kind);
            panel.Children.Add(about);
            if (buttons.Children.Count > 0) panel.Children.Add(buttons);
            var card = new Border { Child = panel, Padding = new Thickness(16), Margin = new Thickness(0, 0, 0, 12), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1) };
            card.SetResourceReference(Border.BorderBrushProperty, "DividerStrokeColorDefaultBrush");
            card.SetResourceReference(Border.BackgroundProperty, "LayerFillColorDefaultBrush");
            Cards.Children.Add(card);
        }
        if (state is not null) CloudState.Text = state;
        if (_shown is not null && !_do.Book().Links.Contains(_shown)) { _shown = null; FilesPanel.Visibility = Visibility.Collapsed; }
        Files_Changed(this, null!);
    }

    private async Task RunAsync(string text, Func<HttpClient, IProgress<double>, CancellationToken, Task<string>> work)
    {
        if (_busy is not null) return;
        if (_do.Http() is not { } http) { CloudState.Text = "The VPN is on but not connected, so FreeW3 sends nothing."; return; }
        _busy = new();
        string done;
        ShowCards(text);
        CloudBar.Value = 0;
        try { done = await work(http, new Progress<double>(v => { CloudBar.Visibility = _busy is null ? Visibility.Collapsed : Visibility.Visible; CloudBar.Value = v; }), _busy.Token); }
        catch (OperationCanceledException ex) when (ex.InnerException is TimeoutException) { done = "The server does not answer."; }
        catch (OperationCanceledException) { done = "Stopped."; }
        catch (Exception ex) when (Known(ex)) { done = ex.Message; }
        finally { _busy = null; http.Dispose(); CloudBar.Visibility = Visibility.Collapsed; }
        ShowCards(done);
    }

    private async Task ConnectAsync(CloudKind kind)
    {
        if (!_do.Allowed()) return;
        if (kind == CloudKind.WebDav) { DavForm.Visibility = Visibility.Visible; DavAddress.Focus(); return; }
        CloudState.Text = "Sign in on the tab that opens. FreeW3 does not see your password.";
        await _do.SignIn(kind);
    }

    private void DavCancel_Click(object sender, RoutedEventArgs e) => CloseDav();
    private void CloseDav() { DavForm.Visibility = Visibility.Collapsed; DavPassword.Clear(); }

    private async void DavConnect_Click(object sender, RoutedEventArgs e)
    {
        if (!_do.Allowed()) { CloseDav(); return; } // Sinds het formulier openging, kan het slot weg zijn of Privacy aan.
        var (address, user, password) = (DavAddress.Text.Trim(), DavUser.Text.Trim(), DavPassword.Password);
        if (CloudClient.DavProblem(address) is { } problem) { CloudState.Text = problem; return; }
        if (user.Length == 0 || password.Length == 0 || user.Contains(':')) { CloudState.Text = "Fill in your user name and app password."; return; }
        await RunAsync("Connecting…", async (http, _, stop) =>
        {
            var link = new CloudLink { Kind = CloudKind.WebDav, Account = user, Secret = password, Since = DateTime.Now, Address = CloudClient.DavAddress(address, user) };
            await new CloudClient(http, link, _do.Apps).AccountAsync(stop);
            if (!_do.Allowed()) return "Not connected.";
            _do.Book().Links.RemoveAll(l => l.Kind == CloudKind.WebDav);
            _do.Book().Links.Add(link);
            _do.Book().Save();
            CloseDav();
            return "Connected.";
        });
    }

    private async Task DisconnectAsync(CloudLink link)
    {
        if (MessageBox.Show(Window.GetWindow(this)!, $"Disconnect {link.Name}? FreeW3 forgets its access. Your backups stay there until you delete them.", "Disconnect", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        await RunAsync("Disconnecting…", async (http, _, stop) =>
        {
            // Eerst hier weg: ook zonder internet moet verbreken lukken.
            _do.Book().Links.Remove(link);
            _do.Book().Save();
            if (link.Kind == CloudKind.WebDav) return "Disconnected. Also withdraw the app password on your server.";
            if (link.Kind == CloudKind.OneDrive) return "Disconnected. To withdraw the permission at Microsoft too, open account.live.com/consent/Manage.";
            try { await new CloudClient(http, link, _do.Apps).RevokeAsync(stop); return "Disconnected, also at Google."; }
            catch (Exception ex) when (Known(ex)) { return "Disconnected here. Google could not be reached; also withdraw it at myaccount.google.com/connections."; }
        });
    }

    private Task ShowFilesAsync(CloudLink link) => RunAsync("Looking…", async (http, _, stop) =>
    {
        var files = await new CloudClient(http, link, _do.Apps, _do.Book().Save).ListAsync(stop);
        _shown = link;
        FilesHead.Text = $"Backups in {link.Name}";
        FilesList.ItemsSource = files;
        FilesPanel.Visibility = Visibility.Visible;
        return files.Count == 0 ? "There are no backups here yet." : $"{files.Count} {(files.Count == 1 ? "backup" : "backups")}, {FileKinds.SizeText(files.Sum(f => f.Size))} in total.";
    });

    private void Files_Changed(object sender, SelectionChangedEventArgs e) => CloudRestoreButton.IsEnabled = CloudDeleteButton.IsEnabled = _busy is null && FilesList.SelectedItem is not null;

    private async void Restore_Click(object sender, RoutedEventArgs e)
    {
        if (_shown is not { } link || FilesList.SelectedItem is not CloudFile file) return;
        string? path = null;
        await RunAsync($"Getting {file.Name}…", async (http, progress, stop) =>
        {
            var folder = Directory.CreateDirectory(Path.Combine(_do.Work, Guid.NewGuid().ToString("N"))).FullName;
            var to = Path.Combine(folder, "backup" + Backup.Extension);
            await new CloudClient(http, link, _do.Apps, _do.Book().Save).DownloadAsync(file, to, progress, stop);
            path = to;
            return "Got the backup. Type its password.";
        });
        if (path is null || _do.Restore(path)) return;
        try { Directory.Delete(Path.GetDirectoryName(path)!, true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // Gaat weg bij het sluiten.
        CloudState.Text = "Nothing was restored.";
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (_shown is not { } link || FilesList.SelectedItem is not CloudFile file) return;
        if (MessageBox.Show(Window.GetWindow(this)!, $"Delete this backup from {link.Name}?\n\n{file.Text}", "Delete backup", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        bool gone = false;
        await RunAsync("Deleting…", async (http, _, stop) => { await new CloudClient(http, link, _do.Apps, _do.Book().Save).DeleteAsync(file, stop); gone = true; return "Deleted."; });
        if (gone) await ShowFilesAsync(link);
    }
}
