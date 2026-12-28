using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;

namespace TransparentBrowser;

/// <summary>Eén lopende download: naam, balk, snelheid, en knoppen om te pauzeren of te stoppen.</summary>
public partial class DownloadRow : UserControl
{
    public DownloadRow()
    {
        InitializeComponent();
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is ActiveDownload old) old.PropertyChanged -= Changed;
            if (e.NewValue is ActiveDownload now) { now.PropertyChanged += Changed; ShowPause(now); }
        };
    }

    private void Changed(object? sender, PropertyChangedEventArgs e) => ShowPause((ActiveDownload)sender!);
    private void ShowPause(ActiveDownload download) => PauseDownloadButton.Visibility = download.CanPause ? Visibility.Visible : Visibility.Collapsed;
    private void Stop_Click(object sender, RoutedEventArgs e) => (DataContext as ActiveDownload)?.Cancel();
    private void Pause_Click(object sender, RoutedEventArgs e) => (DataContext as ActiveDownload)?.PauseOrResume();
}
