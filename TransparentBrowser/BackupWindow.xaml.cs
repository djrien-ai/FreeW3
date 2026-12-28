using System.ComponentModel;
using System.IO;
using System.Security.Cryptography;
using System.Windows;

namespace TransparentBrowser;

/// <summary>Een back-up maken of terugzetten.</summary>
public partial class BackupWindow : Window
{
    private readonly string _root;
    private readonly FileStore _store;
    private readonly string? _source; // Terugzetten uit dit bestand.
    private readonly CancellationTokenSource _stop = new();
    private byte[]? _key;
    private bool _busy;

    /// <summary>Gelukt: waar de back-up staat.</summary>
    public string Target { get; private set; } = "";
    /// <summary>De gekozen map, voor de volgende keer.</summary>
    public string Place { get; private set; } = "";
    private readonly string _last, _work;
    private readonly Func<string, string, CloudLink, IProgress<double>, CancellationToken, Task>? _upload;

    /// <param name="source">null: een nieuwe back-up maken.</param>
    /// <param name="last">De plaats van vorige keer.</param>
    public BackupWindow(string root, FileStore store, string? source, string last = "", IReadOnlyList<CloudLink>? links = null, CloudLink? chosen = null, Func<string, string, CloudLink, IProgress<double>, CancellationToken, Task>? upload = null, string work = "")
    {
        InitializeComponent();
        (_root, _store, _source, _last, _upload, _work) = (root, store, source, last, upload, work);
        bool make = source is null;
        Title = HeadText.Text = make ? "Make backup" : "Restore backup";
        IntroText.Text = make
            ? "Settings, favorites, firewall rules, SSH servers with their keys, the password vault and extensions are always included.\n\nNot in the backup: cookies and passwords kept by the browser engine (you sign in again), incomplete torrents, translation languages and added components such as ZetaOffice, VLC and Tor Browser."
            : $"{Path.GetFileName(source)}\n\nYour settings, favorites, rules, history, SSH servers and extensions are replaced by those in the backup. Files in FreeW3 stay; those in the backup are added.";
        FilesBox.Content = $"Files in FreeW3 ({store.Files.Count}, {FileKinds.SizeText(store.Files.Sum(f => f.Size))} in total)";
        PasswordLabel.Text = make ? "Password for this backup. Without it, nobody can open the backup, not even you." : "Backup password";
        Options.Visibility = AgainLabel.Visibility = AgainBox.Visibility = make ? Visibility.Visible : Visibility.Collapsed;
        PlacePanel.Visibility = make ? Visibility.Visible : Visibility.Collapsed;
        GoButton.Content = "Open";
        if (make)
        {
            foreach (var link in links ?? []) PlaceBox.Items.Add(new System.Windows.Controls.ComboBoxItem { Content = link.Name, Tag = link });
            PlaceBox.Items.Add(new System.Windows.Controls.ComboBoxItem { Content = "USB stick, NAS or folder" });
            PlaceBox.SelectedItem = PlaceBox.Items.Cast<System.Windows.Controls.ComboBoxItem>().FirstOrDefault(i => chosen is not null && i.Tag == chosen) ?? PlaceBox.Items[^1];
        }
        Loaded += (_, _) => PasswordBox.Focus();
        ShowButtons();
    }

    private void Password_Changed(object sender, RoutedEventArgs e)
    {
        if (_source is null && PasswordBox.Password.Length > 0) MessageText.Text = $"Strength: {Strength.Of(PasswordBox.Password).Text}";
        ShowButtons();
    }

    private CloudLink? Chosen => (PlaceBox.SelectedItem as System.Windows.Controls.ComboBoxItem)?.Tag as CloudLink;

    private void Place_Changed(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        bool cloud = Chosen is not null;
        GoButton.Content = cloud ? "Make backup" : "Choose location…";
        PlaceText.Text = cloud ? "Encrypted before it leaves this PC. The service only sees its name and size." : "Keep it away from this PC, so you still have it if the PC breaks.";
    }

    private void ShowButtons() => GoButton.IsEnabled = !_busy && (_key is not null || PasswordBox.Password.Length > 0 && (_source is not null || AgainBox.Password.Length > 0));

    private void Busy(bool on)
    {
        _busy = on;
        Bar.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        PasswordBox.IsEnabled = AgainBox.IsEnabled = Options.IsEnabled = PlaceBox.IsEnabled = !on && _key is null;
        CancelButton.Content = on ? "Stop" : "Cancel";
        ShowButtons();
    }

    private async void Go_Click(object sender, RoutedEventArgs e)
    {
        if (_source is null) await MakeAsync();
        else if (_key is null) await OpenAsync();
        else await RestoreAsync();
    }

    private async Task MakeAsync()
    {
        var password = PasswordBox.Password;
        if (Strength.Problem(LockKind.Password, password) is { } problem) { MessageText.Text = problem; return; }
        if (password != AgainBox.Password) { MessageText.Text = "The two passwords do not match."; return; }
        var dialog = new Microsoft.Win32.SaveFileDialog { Title = "Where should the backup go?", FileName = $"FreeW3-backup-{DateTime.Now:yyyy-MM-dd}{Backup.Extension}", Filter = $"FreeW3 backup|*{Backup.Extension}" };
        string file;
        var link = Chosen;
        if (link is not null) file = Path.Combine(Directory.CreateDirectory(Path.Combine(_work, Guid.NewGuid().ToString("N"))).FullName, $"FreeW3-backup-{DateTime.Now:yyyy-MM-dd-HHmmss}{Backup.Extension}");
        else
        {
            if (Directory.Exists(_last)) dialog.InitialDirectory = _last;
            if (dialog.ShowDialog(this) != true) return;
            (file, Place) = (dialog.FileName, Path.GetDirectoryName(dialog.FileName) ?? "");
        }
        Busy(true);
        MessageText.Text = "Making and verifying the backup…";
        var progress = new Progress<double>(v => Bar.Value = v);
        var (history, files) = (HistoryBox.IsChecked == true, FilesBox.IsChecked == true);
        var version = typeof(Backup).Assembly.GetName().Version?.ToString(3) ?? "";
        try
        {
            await Task.Run(() => Backup.MakeAsync(_root, _store, file, password, history, files, version, progress, _stop.Token));
            Target = file;
            if (link is not null)
            {
                MessageText.Text = $"Sending the backup to {link.Name}…";
                await _upload!(file, Path.GetFileName(file), link, progress, _stop.Token);
                Target = $"{link.Name}, {Path.GetFileName(file)}";
            }
            _busy = false;
            DialogResult = true;
        }
        catch (Exception ex) when (Known(ex)) { Failed(ex, "No backup was made."); }
        finally { if (link is not null) try { Directory.Delete(Path.GetDirectoryName(file)!, true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } }
    }

    private async Task OpenAsync()
    {
        var password = PasswordBox.Password;
        Busy(true);
        Bar.IsIndeterminate = true;
        MessageText.Text = "Opening…";
        try
        {
            var found = await Task.Run(() => Backup.Open(_source!, password));
            if (found is not { } opened) { MessageText.Text = "This password is wrong, or the file is damaged."; return; }
            _key = opened.Key;
            var i = opened.Info;
            FoundText.Text = $"Made on {i.Made:dd/MM/yyyy HH:mm} with FreeW3 {i.Program}.\n{i.Files} files ({FileKinds.SizeText(i.Bytes)}), {i.Favorites} favorites, {i.Servers} SSH servers, {i.Extensions} extensions, {(i.History ? "with" : "without")} history.";
            FoundText.Visibility = Visibility.Visible;
            GoButton.Content = "Restore";
            MessageText.Text = "FreeW3 restarts afterwards.";
        }
        catch (Exception ex) when (Known(ex)) { MessageText.Text = $"Could not open: {ex.Message}"; }
        finally { Bar.IsIndeterminate = false; Busy(false); }
    }

    private async Task RestoreAsync()
    {
        Busy(true);
        MessageText.Text = "Verifying and restoring…";
        var progress = new Progress<double>(v => Bar.Value = v);
        try
        {
            await Backup.RestoreAsync(_root, _store, _source!, _key!, progress, _stop.Token);
            _busy = false;
            DialogResult = true;
        }
        catch (Exception ex) when (Known(ex)) { Failed(ex, "Nothing was changed."); }
    }

    private void Failed(Exception ex, string result)
    {
        Busy(false);
        if (ex is OperationCanceledException) { DialogResult = false; return; }
        MessageText.Text = $"{ex.Message} {result}{(ex is IOException && _source is null && Chosen is null ? " Is there enough space? A USB stick with FAT32 cannot hold files larger than 4 GB." : "")}";
    }

    private static bool Known(Exception ex) => ex is IOException or System.Net.Http.HttpRequestException or UnauthorizedAccessException or InvalidDataException or CryptographicException or OperationCanceledException or System.Text.Json.JsonException;

    private void Cancel_Click(object sender, RoutedEventArgs e) { if (_busy) _stop.Cancel(); else Close(); }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (!_busy) { if (_key is not null) CryptographicOperations.ZeroMemory(_key); return; }
        e.Cancel = true; // Eerst netjes stoppen, dan pas dicht.
        _stop.Cancel();
    }
}
