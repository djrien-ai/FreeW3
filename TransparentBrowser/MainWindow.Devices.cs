using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Windows;
using System.Windows.Controls;

namespace TransparentBrowser;

// Rechtsklik op een toestel in "Toestellen in je netwerk".
public partial class MainWindow
{
    private ContextMenu? DeviceMenu(ToolRow row)
    {
        // Alleen een echt IP-adres gaat verder, nooit de naam die een toestel zichzelf geeft.
        if (!IPAddress.TryParse(row[0], out var ip)) return null;
        var menu = new ContextMenu();
        MenuItem Add(string text, Action action, bool enabled = true)
        {
            var item = new MenuItem { Header = text, IsEnabled = enabled };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
            return item;
        }
        var ssh = Add("Open SSH terminal", () => _ = ShowSshAsync($"{ip}"));
        var desktop = Add("Remote desktop (Windows)", () => OpenRemoteDesktop(ip));
        var web = Add("Open web page", () => _ = OpenTabAsync($"http://{ip}/"));
        menu.Items.Add(new Separator());
        Add("Test ports", () => OpenTool(NetTools.All.First(t => t.Id == "ports"), new() { ["host"] = $"{ip}" }));
        Add("Wake with Wake-on-LAN", () => OpenTool(NetTools.All.First(t => t.Id == "wol"), new() { ["mac"] = row[2] }), row[2].Length > 0);
        Add("Copy IP address", () => { try { Clipboard.SetText($"{ip}"); } catch (System.Runtime.InteropServices.COMException) { } });
        _ = MarkAsync(ssh, ip, 22);
        _ = MarkAsync(desktop, ip, 3389);
        _ = MarkAsync(web, ip, 80);
        return menu;
    }

    /// <summary>Kijkt even of het toestel dit aanbiedt. Kiezen kan altijd: soms staat het op een andere poort of slaapt het toestel nog.</summary>
    private static async Task MarkAsync(MenuItem item, IPAddress ip, int port)
    {
        using var stop = new CancellationTokenSource(1200);
        using var socket = new Socket(ip.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
        try { await socket.ConnectAsync(ip, port, stop.Token); item.InputGestureText = "available"; }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException) { item.InputGestureText = "no answer"; }
    }

    private void OpenRemoteDesktop(IPAddress ip)
    {
        try
        {
            Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "mstsc.exe"), $"/v:{ip}") { UseShellExecute = false })?.Dispose();
            StatusText.Text = $"Remote desktop to {ip}. This is Windows' own program and bypasses FreeW3's VPN.";
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { StatusText.Text = $"Could not start remote desktop: {ex.Message}"; }
    }
}
