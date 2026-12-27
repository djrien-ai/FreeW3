using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace TransparentBrowser;

/// <summary>Laat een venster het hele scherm vullen, ook over de taakbalk, en zet het daarna precies terug.</summary>
/// <param name="show">Wordt geroepen met true voor het groot wordt, en met false voor het terugkeert: balken weg of terug.</param>
public sealed class FullScreen(Window window, Action<bool> show)
{
    private (WindowState State, WindowStyle Style, ResizeMode Resize, Rect Bounds) _before;
    private Popup? _hint;
    private DispatcherTimer? _timer;

    public bool On { get; private set; }

    public void Enter(string hint)
    {
        if (On) return;
        On = true;
        var handle = new WindowInteropHelper(window).Handle;
        // Het scherm waar het venster nu op staat.
        var screen = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        bool known = GetMonitorInfo(MonitorFromWindow(handle, 2), ref screen);
        _before = (window.WindowState, window.WindowStyle, window.ResizeMode, window.WindowState == WindowState.Normal ? new Rect(window.Left, window.Top, window.Width, window.Height) : window.RestoreBounds);
        show(true);
        window.WindowState = WindowState.Normal; // Een gemaximaliseerd venster blijft anders boven de taakbalk hangen.
        window.WindowStyle = WindowStyle.None;
        window.ResizeMode = ResizeMode.NoResize;
        if (known) SetWindowPos(handle, 0, screen.Left, screen.Top, screen.Right - screen.Left, screen.Bottom - screen.Top, 0x0020 | 0x0040);
        else window.WindowState = WindowState.Maximized;
        window.Activate();
        Hint(hint);
    }

    public void Leave()
    {
        if (!On) return;
        On = false;
        CloseHint();
        window.WindowState = WindowState.Normal;
        window.WindowStyle = _before.Style;
        window.ResizeMode = _before.Resize;
        if (!_before.Bounds.IsEmpty) (window.Left, window.Top, window.Width, window.Height) = (_before.Bounds.Left, _before.Bounds.Top, _before.Bounds.Width, _before.Bounds.Height);
        if (_before.State != WindowState.Minimized) window.WindowState = _before.State;
        show(false);
    }

    /// <summary>Altijd even tonen: een site kan zich anders voordoen als je bureaublad of als een ander programma.</summary>
    private void Hint(string text)
    {
        CloseHint();
        var box = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(18, 10, 18, 10), Background = new SolidColorBrush(Color.FromArgb(235, 20, 24, 28)), Child = new TextBlock { Text = text, FontSize = 16, Foreground = Brushes.White } };
        _hint = new Popup { AllowsTransparency = true, Placement = PlacementMode.Relative, PlacementTarget = window, Child = box, VerticalOffset = 36, IsHitTestVisible = false };
        box.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        window.Dispatcher.InvokeAsync(() => { if (_hint is { } hint) { hint.HorizontalOffset = (window.ActualWidth - box.DesiredSize.Width) / 2; hint.IsOpen = true; } }, DispatcherPriority.Background);
        _timer = new DispatcherTimer(TimeSpan.FromSeconds(4), DispatcherPriority.Normal, (_, _) => CloseHint(), window.Dispatcher);
    }

    private void CloseHint()
    {
        _timer?.Stop();
        if (_hint is not null) _hint.IsOpen = false;
        _hint = null;
    }

    [StructLayout(LayoutKind.Sequential)] private struct MonitorInfo { public int Size, Left, Top, Right, Bottom, WorkLeft, WorkTop, WorkRight, WorkBottom, Flags; }
    [DllImport("user32.dll")] private static extern nint MonitorFromWindow(nint window, uint otherwise);
    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")] private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
}
