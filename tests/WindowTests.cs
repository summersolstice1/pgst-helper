using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Pgst;

static class WindowTests
{
    static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    public static void Run(SaveStore store, string? capture)
    {
        var app = new App();
        app.InitializeComponent();
        var window = new MainWindow(store) { ShowActivated = false, ShowInTaskbar = false, Left = -4000,
            WindowStartupLocation = WindowStartupLocation.Manual };
        window.Show();
        window.Dispatcher.Invoke(() => {}, DispatcherPriority.ApplicationIdle);
        var nav = (StackPanel)window.FindName("Menu");
        var body = (StackPanel)window.FindName("PageBody");
        var heading = (TextBlock)window.FindName("Heading");
        var mini = (Button)window.FindName("MiniButton");
        foreach (Button button in nav.Children)
        {
            Click(button);
            window.UpdateLayout();
            if (body.Children.Count == 0) throw new Exception("Blank view");
            if (heading.Text == "实时修改")
            {
                LiveTests.Run(window, () =>
                {
                    window.UpdateLayout();
                    Render(window, "实时连接", capture);
                }, miniWindow =>
                {
                    miniWindow.UpdateLayout();
                    Render(miniWindow, "实时小窗", capture);
                });
                window.UpdateLayout();
            }
            Render(window, heading.Text, capture);
            Console.WriteLine("PASS  " + heading.Text);
            if (body.Children[0] is not DuelPanel duel) continue;
            Click(mini);
            var floating = app.Windows.Cast<Window>().Single(w => w != window);
            floating.UpdateLayout();
            Render(floating, "mini", capture);
            if (!floating.Topmost) throw new Exception("not topmost");
            Click(mini);
            if (body.Children[0] != duel) throw new Exception("state lost");
            Console.WriteLine("PASS  mini open, topmost and return");
        }
        window.Close();
    }

    static void Render(Window window, string name, string? capture)
    {
        if (capture == null) return;
        Directory.CreateDirectory(capture);
        var body = (FrameworkElement)window.Content;
        var bitmap = new RenderTargetBitmap((int)body.ActualWidth, (int)body.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(body);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using var output = File.Create(Path.Combine(capture, name + ".png"));
        png.Save(output);
    }
}
