using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;

namespace Pgst;

public partial class MainWindow
{
    [DllImport("user32.dll")]
    static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint key);
    [DllImport("user32.dll")]
    static extern bool UnregisterHotKey(IntPtr hwnd, int id);

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var handle = new WindowInteropHelper(this).Handle;
        if (!RegisterHotKey(handle, 1, 0x4002, 0x77))
        {
            MiniButton.Content = "对局小窗  ·  热键被占用";
        }
        HwndSource.FromHwnd(handle).AddHook((IntPtr hwnd, int message, IntPtr w, IntPtr l, ref bool handled) =>
        {
            if (message == 0x312 && w == 1)
            {
                ToggleMini(this, new RoutedEventArgs());
                handled = true;
            }
            if (message == 0x312 && w >= 101 && w <= 110 && GameInFront())
            {
                LiveKey((int)w - 100);
                handled = true;
            }
            return IntPtr.Zero;
        });
        Closed += (_, _) => UnregisterHotKey(handle, 1);
    }

    void ToggleMini(object sender, RoutedEventArgs e)
    {
        if (mini != null) { mini.Close(); return; }
        PageBody.Children.Remove(duel);
        var container = new ScrollViewer { Content = duel, Background = Background, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Padding = new Thickness(14, 10, 14, 12) };
        var area = SystemParameters.WorkArea;
        mini = new Window
        {
            Title = "酒诡  ·  对局辅助", Content = container, Background = Background, FontFamily = FontFamily,
            Foreground = Foreground, FontSize = 13, Topmost = true, Width = 422, MinWidth = 408,
            Height = Math.Min(655, area.Height), MinHeight = 320, Left = area.Right - 438, Top = area.Top + 12
        };
        mini.Closed += (_, _) =>
        {
            container.Content = null;
            mini = null;
            if (page == 2) Navigate(2);
        };
        if (page == 2) Navigate(2);
        mini.Show();
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        base.OnClosing(e);
        if (!DiscardEdits()) { e.Cancel = true; return; }
        timer.Stop();
        DisconnectLive("已断开");
        mini?.Close();
    }
}
