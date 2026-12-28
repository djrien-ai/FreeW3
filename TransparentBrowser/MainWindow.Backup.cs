using System.Windows;

namespace TransparentBrowser;

public partial class MainWindow
{
    private void MakeBackup()
    {
        SaveHistory(); // Ook wat net bezocht is.
        _settings.Save();
        var window = new BackupWindow(DataFolder, Files, null, _settings.BackupPlace) { Owner = this };
        if (window.ShowDialog() != true) return;
        (_settings.LastBackup, _settings.BackupPlace) = (DateTime.Now, window.Place);
        _settings.Save();
        StatusText.Text = $"Backup made and verified: {window.Target}";
    }

    private void RestoreBackup()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = "Choose backup", Filter = $"FreeW3 backup|*{Backup.Extension}|All files|*.*" };
        var place = Path.Combine(_settings.BackupPlace, BackupPlaces.Sub);
        if (_settings.BackupPlace.Length > 0) dialog.InitialDirectory = Directory.Exists(place) ? place : Directory.Exists(_settings.BackupPlace) ? _settings.BackupPlace : "";
        if (dialog.ShowDialog(this) != true || new BackupWindow(DataFolder, Files, dialog.FileName) { Owner = this }.ShowDialog() != true) return;
        MessageBox.Show(this, "The backup is ready. FreeW3 now closes and restarts right away." + (Secrets.Vault is null ? "\n\nThis FreeW3 has no lock. If you want one, set it afterwards in Settings." : ""), "Restore backup", MessageBoxButton.OK, MessageBoxImage.Information);
        App.StartAgain = true;
        Close();
        // Hield een venster met niet-bewaarde wijzigingen het sluiten tegen, dan gebeurt het bij de volgende start.
        Dispatcher.InvokeAsync(async () => { await Task.Delay(60_000); if (IsVisible) App.StartAgain = false; });
    }
}
