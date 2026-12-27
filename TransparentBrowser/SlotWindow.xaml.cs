using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace TransparentBrowser;

/// <summary>Een slot kiezen of vervangen. Pas na de laatste stap verandert er iets; de oude sleutel vervalt op datzelfde moment.</summary>
public partial class SlotWindow : Window
{
    private readonly string _file;
    private readonly Vault? _vault;
    private readonly string _code = Vault.NewCode(), _usbId = UsbKeys.NewId();
    private readonly byte[] _usbKey = UsbKeys.New();
    private (DeviceKind Kind, byte[]? Data, byte[]? Key) _device;
    private VaultSlot? _slot;
    private bool _finished;

    public Vault? Result { get; private set; }

    /// <param name="vault">De open kluis als er al een slot is.</param>
    /// <param name="must">Na een herstelcode: je kunt er niet omheen.</param>
    public SlotWindow(string file, Vault? vault, bool must)
    {
        (_file, _vault) = (file, vault);
        InitializeComponent();
        IntroText.Text = must ? "You opened FreeW3 with the recovery code. Now choose a new key. The old key, your old USB sticks and the old recovery code expire."
            : vault is null ? "Choose how you open FreeW3. History, files, favorites, settings and logs are then encrypted (AES-256). Cookies and sign-ins are encrypted when you close FreeW3."
            : "Choose a new key. The old one, your USB sticks and the old recovery code expire.";
        CancelButton.Visibility = must ? Visibility.Collapsed : Visibility.Visible;
        Closing += (_, e) => { if (must && !_finished) { e.Cancel = true; MessageText.Text = "Make a new key first. Until then your old recovery code stays valid."; } };
        Closed += (_, _) => { if (!_finished) DeviceKey.Forget(_device.Data); };
        Loaded += async (_, _) =>
        {
            NextButton.IsEnabled = false;
            DeviceText.Text = "Looking for TPM chip…";
            _device = await Task.Run(DeviceKey.Create);
            DeviceText.Text = DeviceKey.TextOf(_device.Kind);
            NextButton.IsEnabled = true;
        };
        FillSticks();
        ShowKind();
    }

    private LockKind Kind => PasswordKind.IsChecked == true ? LockKind.Password : UsbPasswordKind.IsChecked == true ? LockKind.Usb | LockKind.Password
        : UsbKind.IsChecked == true ? LockKind.Usb : UsbPinKind.IsChecked == true ? LockKind.Usb | LockKind.Pin : LockKind.Pin;

    private void Kind_Checked(object sender, RoutedEventArgs e) { if (DeviceText is not null) ShowKind(); }

    private void ShowKind()
    {
        bool pin = Kind.HasFlag(LockKind.Pin), typed = pin || Kind.HasFlag(LockKind.Password), usb = Kind.HasFlag(LockKind.Usb);
        UsbPanel.Visibility = usb ? Visibility.Visible : Visibility.Collapsed;
        SecretPanel.Visibility = typed ? Visibility.Visible : Visibility.Collapsed;
        SecretLabel.Text = pin ? "PIN, 4 to 12 digits" : $"Password, at least {Strength.MinimumPassword} characters";
        KindText.Text = Kind switch
        {
            LockKind.Password => "Four random words are strong and easy to remember.",
            LockKind.Usb => "Anyone who finds your stick and can reach this PC gets in. FreeW3 puts one small file on the stick; the rest is left alone.",
            LockKind.Pin => "A PIN is quickly guessed. FreeW3 reminds you to switch at every start.",
            _ => "A found stick is not enough by itself. FreeW3 puts one small file on the stick; the rest is left alone."
        };
        Secret_Changed(this, new RoutedEventArgs());
        MessageText.Text = "";
    }

    private void Secret_Changed(object sender, RoutedEventArgs e)
    {
        bool pin = Kind.HasFlag(LockKind.Pin);
        var (level, text) = Strength.Of(FirstBox.Password);
        StrengthText.Text = FirstBox.Password.Length == 0 ? "" : pin ? "Strength: a PIN is always weak." : $"Strength: {text}";
        StrengthText.Foreground = pin || level == 0 ? Brushes.IndianRed : level == 1 ? Brushes.Orange : Brushes.MediumSeaGreen;
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => FillSticks();

    private void FillSticks()
    {
        StickBox.ItemsSource = UsbKeys.Sticks();
        StickBox.SelectedItem = StickBox.Items.Cast<UsbKeys.Stick>().FirstOrDefault(s => !s.Fixed); // Een vaste schijf kies je bewust zelf.
    }

    private async void Next_Click(object sender, RoutedEventArgs e)
    {
        MessageText.Text = "";
        if (_slot is null) { Prepare(); return; }
        // Laatste stap: nu pas verandert de kluis.
        NextButton.IsEnabled = CancelButton.IsEnabled = false;
        var input = new VaultInput(FirstBox.Password, _usbKey, _device.Key);
        try
        {
            var old = _vault?.Slot.DeviceData;
            Result = await Task.Run(() =>
            {
                if (_vault is null) return Vault.Create(_file, _slot, input, _code);
                _vault.Rekey(_slot, input, _code);
                return _vault;
            });
            DeviceKey.Forget(old);
            _finished = true;
            DialogResult = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException) { MessageText.Text = $"That did not work: {ex.Message}. Your old key still works."; NextButton.IsEnabled = CancelButton.IsEnabled = true; }
    }

    private void Prepare()
    {
        var kind = Kind;
        if (Strength.Problem(kind, FirstBox.Password) is { } problem) { MessageText.Text = problem; return; }
        if ((kind & (LockKind.Password | LockKind.Pin)) != 0 && FirstBox.Password != SecondBox.Password) { MessageText.Text = "The two boxes are not the same."; return; }
        if (kind.HasFlag(LockKind.Usb))
        {
            if (StickBox.SelectedItem is not UsbKeys.Stick stick) { MessageText.Text = "Insert a USB stick and click Refresh."; return; }
            try { UsbKeys.Put(stick, _usbId, _usbKey); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { MessageText.Text = $"Cannot write to the stick: {ex.Message}"; return; }
        }
        _slot = new VaultSlot { Lock = kind, Device = _device.Kind, DeviceData = _device.Data, UsbId = kind.HasFlag(LockKind.Usb) ? _usbId : "" };
        CodeText.Text = _code;
        ChoosePanel.Visibility = Visibility.Collapsed;
        CodePanel.Visibility = Visibility.Visible;
        StickButton.Visibility = kind.HasFlag(LockKind.Usb) ? Visibility.Visible : Visibility.Collapsed;
        NextButton.Content = "Turn on lock";
        NextButton.IsEnabled = false;
    }

    private void Kept_Changed(object sender, RoutedEventArgs e) => NextButton.IsEnabled = KeptBox.IsChecked == true;

    private void Print_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new PrintDialog();
        if (dialog.ShowDialog() != true) return;
        var page = new FlowDocument(new Paragraph(new Run($"FreeW3 recovery code, {DateTime.Now:dd/MM/yyyy}\n\n{_code}\n\nKeep this sheet in a safe place. The code works once.")) { FontFamily = new FontFamily("Consolas"), FontSize = 18 })
            { PagePadding = new Thickness(70), PageWidth = dialog.PrintableAreaWidth, PageHeight = dialog.PrintableAreaHeight, ColumnWidth = double.PositiveInfinity };
        try { dialog.PrintDocument(((IDocumentPaginatorSource)page).DocumentPaginator, "FreeW3"); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { MessageText.Text = $"Could not print: {ex.Message}"; }
    }

    private void Spare_Click(object sender, RoutedEventArgs e)
    {
        var free = UsbKeys.Sticks().Where(s => !File.Exists(Path.Combine(s.Root, $"FreeW3-sleutel-{_usbId}.key"))).ToList();
        if (free.Count == 0) { MessageText.Text = "Insert a second USB stick and click again."; return; }
        try { UsbKeys.Put(free[0], _usbId, _usbKey); MessageText.Text = $"The key is now also on {free[0]}."; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { MessageText.Text = $"Cannot write to the stick: {ex.Message}"; }
    }
}
