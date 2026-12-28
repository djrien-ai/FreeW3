using Microsoft.Win32;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace TransparentBrowser;

public sealed record LoginRow(SavedLogin Login, string Advice)
{
    public string Date => Login.Changed.ToString("dd/MM/yyyy");
    public override string ToString() => Login.ToString();
}

public partial class PasswordPage : UserControl
{
    private readonly PasswordBook _book;
    private readonly Func<bool> _locked;
    private SavedLogin? _now;

    /// <param name="locked">Zorgt dat er een slot is; vraagt er zo nodig een te zetten.</param>
    public PasswordPage(PasswordBook book, Func<bool> locked)
    {
        InitializeComponent();
        (_book, _locked) = (book, locked);
        Loaded += (_, _) => ShowList();
    }

    private Window Owner => Window.GetWindow(this)!;

    public void ShowList()
    {
        IntroText.Text = "Stored encrypted, only on this PC. You fill in on the site itself with the key button next to the address."
            + (Secrets.Vault is null ? " FreeW3 has no lock yet. You need one before you can save passwords here: without it, anyone using your Windows account, and any program running under it, could read them." : "");
        var text = SearchBox.Text.Trim();
        List.ItemsSource = _book.Logins.Where(l => text.Length == 0 || $"{l.Host} {l.User} {l.Name}".Contains(text, StringComparison.CurrentCultureIgnoreCase)).Select(l => new LoginRow(l, _book.Advice(l))).ToList();
        ExportButton.IsEnabled = _book.Logins.Count > 0;
        if (_until < DateTime.UtcNow) StateText.Text = _book.Logins.Count switch { 0 => "No passwords yet.", 1 => "1 login.", var n => $"{n} logins." };
    }

    private DateTime _until;
    private void Say(string text) => (StateText.Text, _until) = (text, DateTime.UtcNow.AddSeconds(10));

    // ---- Eén aanmelding ----

    private void Edit(SavedLogin? login)
    {
        _now = login;
        EditPanel.IsEnabled = login is not null;
        ShowBox.IsChecked = false;
        (UrlBox.Text, UserBox.Text, NoteBox.Text) = (login?.Url ?? "", login?.User ?? "", login?.Note ?? "");
        Password = login?.Password ?? "";
        Show_Click(this, new());
    }

    private string Password
    {
        get => ShownBox.Visibility == Visibility.Visible ? ShownBox.Text : HiddenBox.Password;
        set { HiddenBox.Password = value; ShownBox.Text = ShownBox.Visibility == Visibility.Visible ? value : ""; }
    }

    private void Show_Click(object sender, RoutedEventArgs e)
    {
        var password = Password;
        bool show = ShowBox.IsChecked == true;
        (ShownBox.Visibility, HiddenBox.Visibility) = show ? (Visibility.Visible, Visibility.Collapsed) : (Visibility.Collapsed, Visibility.Visible);
        Password = password;
    }

    private void Selection_Changed(object sender, SelectionChangedEventArgs e) => Edit(List.SelectedItems.Count == 1 ? ((LoginRow)List.SelectedItem).Login : null);
    private void Search_Changed(object sender, TextChangedEventArgs e) { if (_book is not null) ShowList(); }
    private void New_Click(object sender, RoutedEventArgs e) { List.SelectedItem = null; Edit(new SavedLogin { Url = "https://" }); UrlBox.Focus(); UrlBox.CaretIndex = UrlBox.Text.Length; }
    private void Make_Click(object sender, RoutedEventArgs e) { ShowBox.IsChecked = true; Show_Click(sender, e); Password = PasswordBook.Generate(); Say("Not saved yet. Change it on the site itself too."); }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_now is not { } login) return;
        var url = UrlBox.Text.Trim();
        if (!url.Contains("://")) url = "https://" + url;
        if (SavedLogin.HostOf(url).Length == 0 || Password.Length == 0) { Say("Enter an address and a password."); return; }
        var fresh = new SavedLogin { Url = url, User = UserBox.Text.Trim() };
        if (_book.Logins.Any(l => l != login && l.Key == fresh.Key)) { Say("There is already a login for this site and user."); return; }
        if (!_locked()) { Say("Not saved: FreeW3 has no lock yet."); return; }
        if (login.Password != Password) login.Changed = DateTime.Now;
        (login.Url, login.User, login.Password, login.Note) = (url, fresh.User, Password, NoteBox.Text);
        if (!_book.Logins.Contains(login)) _book.Logins.Add(login);
        if (Keep()) Say("Saved.");
    }

    private bool Keep()
    {
        try { _book.Save(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException) { Say($"Could not save: {ex.Message}"); return false; }
        ShowList();
        return true;
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        var chosen = List.SelectedItems.OfType<LoginRow>().Select(r => r.Login).ToList();
        if (chosen.Count == 0 || MessageBox.Show(Owner, $"Delete {(chosen.Count == 1 ? chosen[0].ToString() : $"{chosen.Count} logins")}?", "Delete password", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        _book.Logins.RemoveAll(chosen.Contains);
        Keep();
    }

    private void CopyUser_Click(object sender, RoutedEventArgs e) => Copy(UserBox.Text, "The user");
    private void CopyPassword_Click(object sender, RoutedEventArgs e) => Copy(Password, "The password");

    /// <summary>Buiten de klembordgeschiedenis en de cloud van Windows, en na een halve minuut weer weg.</summary>
    private void Copy(string text, string what)
    {
        if (text.Length == 0) return;
        try
        {
            var data = new DataObject(DataFormats.UnicodeText, text);
            foreach (var format in (string[])["ExcludeClipboardContentFromMonitorProcessing", "CanIncludeInClipboardHistory", "CanUploadToCloudClipboard"]) data.SetData(format, new MemoryStream(new byte[4]));
            Clipboard.SetDataObject(data, false);
            Say($"{what} is on the clipboard for 30 seconds.");
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
            timer.Tick += (_, _) => { timer.Stop(); try { if (Clipboard.ContainsText() && Clipboard.GetText() == text) Clipboard.Clear(); } catch (System.Runtime.InteropServices.COMException) { } };
            timer.Start();
        }
        catch (System.Runtime.InteropServices.COMException) { Say("Another program is using the clipboard. Try again."); }
    }

    // ---- Vergelijken, in twee richtingen ----

    private void Import_Click(object sender, RoutedEventArgs e)
    {
        if (!_locked()) { Say("Not imported: FreeW3 has no lock yet."); return; }
        if (MessageBox.Show(Owner, "First make a list in the other browser:\n\nChrome: chrome://password-manager/settings, Export passwords\nEdge: edge://wallet/passwords, the three dots, Export passwords\n\nThat file is readable by anyone. FreeW3 offers to erase it afterwards.\n\nNow choose the file.",
                "Compare", MessageBoxButton.OKCancel, MessageBoxImage.Information) != MessageBoxResult.OK) return;
        var dialog = new OpenFileDialog { Title = "Password list", Filter = "Lists|*.csv" };
        if (dialog.ShowDialog(Owner) != true) return;
        try
        {
            var theirs = PasswordBook.Read(File.ReadAllText(dialog.FileName), out int skipped);
            var compare = _book.Compare(theirs, skipped);
            var result = AskCompare(compare);
            if (result is not { } r) return;
            foreach (var login in r.Add) _book.Logins.Add(login);
            foreach (var (mine, other) in r.Take) (mine.Password, mine.Changed) = (other.Password, DateTime.Now);
            if (!Keep()) return;
            var back = compare.OnlyMine.Concat(compare.Different.Where(d => !r.Take.Contains(d)).Select(d => d.Mine)).ToList();
            Say($"{r.Add.Count} added, {r.Take.Count} replaced.");
            Wipe(dialog.FileName);
            if (back.Count > 0 && MessageBox.Show(Owner, $"{back.Count} logins exist only in FreeW3 or are different here. Make a list to import into the other browser?", "Other direction", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes) Export(back);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { Say($"Could not import: {ex.Message}"); }
    }

    private (List<SavedLogin> Add, List<(SavedLogin Mine, SavedLogin Theirs)> Take)? AskCompare(LoginCompare c)
    {
        var fresh = new CheckBox { Content = $"Add {c.New.Count} new logins", IsChecked = c.New.Count > 0, IsEnabled = c.New.Count > 0 };
        var show = new CheckBox { Content = "Show passwords" };
        var boxes = c.Different.Select(d => new CheckBox { Tag = d, Margin = new(0, 2, 0, 2) }).ToList();
        void Texts() { foreach (var b in boxes) { var (mine, other) = ((SavedLogin, SavedLogin))b.Tag; b.Content = $"{mine.Host}   {mine.User}" + (show.IsChecked == true ? $"\nhere: {mine.Password}   file: {other.Password}" : ""); } }
        Texts();
        show.Click += (_, _) => Texts();
        var list = new StackPanel();
        foreach (var b in boxes) list.Children.Add(b);
        bool ok = false;
        Window? window = null;
        var go = new Button { Content = "Apply", IsDefault = true, Margin = new(0, 0, 8, 0) };
        go.SetResourceReference(StyleProperty, "AccentButtonStyle");
        go.Click += (_, _) => { ok = true; window!.Close(); };
        var panel = new StackPanel { Margin = new(20), Children = { new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new(0, 0, 0, 10), Text = $"{c.Same} are the same. {c.OnlyMine.Count} exist only in FreeW3." + (c.Skipped > 0 ? $" {c.Skipped} without a web address or password, for example from an app, were skipped." : "") }, fresh } };
        if (boxes.Count > 0)
        {
            panel.Children.Add(new TextBlock { Text = $"{boxes.Count} have a different password. Tick where the one from the file is right; the rest stays as in FreeW3.", TextWrapping = TextWrapping.Wrap, Margin = new(0, 12, 0, 4) });
            panel.Children.Add(show);
            panel.Children.Add(new ScrollViewer { MaxHeight = 300, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = list });
        }
        panel.Children.Add(new WrapPanel { Margin = new(0, 16, 0, 0), Children = { go, new Button { Content = "Cancel", IsCancel = true } } });
        window = new Window { Title = "Differences", Owner = Owner, Icon = Owner.Icon, Width = 560, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner, Content = panel };
        window.ShowDialog();
        return ok ? (fresh.IsChecked == true ? c.New : [], boxes.Where(b => b.IsChecked == true).Select(b => ((SavedLogin, SavedLogin))b.Tag).ToList()) : null;
    }

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        var chosen = List.SelectedItems.OfType<LoginRow>().Select(r => r.Login).ToList();
        Export(chosen.Count > 1 ? chosen : _book.Logins);
    }

    private void Export(IReadOnlyCollection<SavedLogin> logins)
    {
        if (MessageBox.Show(Owner, $"FreeW3 puts {logins.Count} passwords READABLE in a file. Anyone who can reach it has them. Import it into Chrome or Edge right away; FreeW3 then erases it.\n\nContinue?", "Readable file", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        var dialog = new SaveFileDialog { Title = "Export passwords", Filter = "Lists|*.csv", FileName = "passwords.csv" };
        if (dialog.ShowDialog(Owner) != true) return;
        try
        {
            File.WriteAllText(dialog.FileName, PasswordBook.Write(logins), new UTF8Encoding(false));
            MessageBox.Show(Owner, "Now import the file into Chrome or Edge, in the password settings.\n\nOnly click OK when that is done.", "Import now", MessageBoxButton.OK, MessageBoxImage.Information);
            Wipe(dialog.FileName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Say($"Could not export: {ex.Message}"); }
    }

    private void Wipe(string path)
    {
        if (!File.Exists(path) || MessageBox.Show(Owner, $"Erase {Path.GetFileName(path)}? It contains all passwords in readable form.\n\nIt does not go to the Recycle Bin. On an SSD, remains can persist until the disk reuses the space.", "Erase readable file", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.Yes) != MessageBoxResult.Yes) return;
        try
        {
            using (var file = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.None)) { var noise = new byte[file.Length]; RandomNumberGenerator.Fill(noise); file.Write(noise); file.Flush(true); }
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Say($"Could not erase it, do it yourself: {ex.Message}"); }
    }
}
