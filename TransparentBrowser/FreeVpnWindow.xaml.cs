using System.Windows;

namespace TransparentBrowser;

/// <summary>Wijst de weg naar een gratis VPN. Blijft naast de browser staan terwijl je de stappen doet.</summary>
public partial class FreeVpnWindow : Window
{
    private readonly Action<string> _open;
    private readonly Action _choose;

    public FreeVpnWindow(Action<string> open, Action choose)
    {
        InitializeComponent();
        (_open, _choose) = (open, choose);
    }

    private void Account_Click(object sender, RoutedEventArgs e) => _open("https://protonvpn.com/free-vpn");
    private void Downloads_Click(object sender, RoutedEventArgs e) => _open("https://account.protonvpn.com/downloads#wireguard-configuration");
    private void Choose_Click(object sender, RoutedEventArgs e) => _choose();
    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
