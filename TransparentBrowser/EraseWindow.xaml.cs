using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace TransparentBrowser;

public partial class EraseWindow : Window
{
    public bool WithDownloads => DownloadsBox.IsChecked == true;

    public EraseWindow(int downloads)
    {
        InitializeComponent();
        PhraseRun.Text = Eraser.Phrase;
        var folders = Eraser.Folders().Where(Directory.Exists).ToList();
        ListText.Text = string.Join("\n", new[]
        {
            "•  the program itself, its shortcuts and registry keys",
            "•  history, favorites, settings, cookies, cache, sign-ins, extensions and VPN settings",
            "•  log files and the FreeW3 log in Windows",
            "•  the startup task for the MAC address; a changed address is restored first"
        }.Concat(folders.Select(f => $"•  the folder {f}")));
        DownloadsBox.Content = downloads == 0 ? "Downloaded files too (none found)" : $"Also the {downloads} files you downloaded with FreeW3";
        DownloadsBox.IsEnabled = downloads > 0;
    }

    private void Phrase_Changed(object sender, TextChangedEventArgs e) => EraseButton.IsEnabled = Eraser.Confirmed(PhraseBox.Text);

    private void Erase_Click(object sender, RoutedEventArgs e)
    {
        if (Eraser.Confirmed(PhraseBox.Text)) DialogResult = true;
    }
}
