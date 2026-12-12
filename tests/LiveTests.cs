using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32.SafeHandles;

namespace Pgst;

static class LiveTests
{
    // 独立的合成场景。没有游戏文件、Steam API 或用户进度。
    public static void Host()
    {
        nint image = Marshal.AllocHGlobal(0x8c00000);
        nint arena = Marshal.AllocHGlobal(0x20000);
        Marshal.Copy(new byte[0x20000], 0, arena, 0x20000);
        void Pointer(int offset, int dest) => Marshal.WriteIntPtr(arena, offset, arena + dest);
        void Number(int offset, int value) => Marshal.WriteInt32(arena, offset, value);
        void Obj(int offset, int cls, int vtable)
        {
            Marshal.WriteIntPtr(image, cls, arena + offset + 0x800);
            Marshal.WriteIntPtr(arena, offset, image + vtable);
            Pointer(offset + 16, offset + 0x800);
        }

        Marshal.WriteIntPtr(image, 0x89a3348, arena);
        Pointer(0xd78, 0x1000);
        Pointer(0x1078, 0x2000);
        Pointer(0x1080, 0x3000);
        Pointer(0x2228, 0x3000);
        Pointer(0x3108, 0x4000);
        Number(0x3110, 1);
        Number(0x3114, 1);
        Pointer(0x4000, 0x5800);
        Pointer(0x4008, 0x5000);
        Obj(0x5000, 0x8b003d0, 0x790c350);
        Number(0x5234, 5);
        Number(0x5238, 123);
        Number(0x5244, 1);
        Number(0x5248, 3);
        Number(0x524c, 10);
        Number(0x5250, 500);
        Number(0x5278, 1);
        Pointer(0x29f0, 0x6000);
        Number(0x29f8, 2);
        Number(0x29fc, 2);
        Pointer(0x6000, 0x7800);
        Pointer(0x6008, 0x7000);
        Pointer(0x6018, 0x8800);
        Pointer(0x6020, 0x8000);
        Obj(0x7000, 0x8b00460, 0x790d370);
        Pointer(0x7060, 0x9000);
        Number(0x7074, 4);
        Number(0x7078, 2);
        Obj(0x8000, 0x8afffc8, 0x790c608);
        Pointer(0x80b0, 0x9000);
        Pointer(0x80b8, 0xa000);
        Marshal.WriteIntPtr(arena, 0x9000, image + 0x78c29c0);
        Marshal.WriteIntPtr(arena, 0xa000, image + 0x78c1cc8);
        Pointer(0x9340, 0xb000);
        Pointer(0xa340, 0xc000);
        Obj(0xb000, 0x8afe7b8, 0x78c1638);
        Obj(0xc000, 0x8afe7b8, 0x78c1638);
        Pointer(0xb010, 0xc800);
        Number(0xb124, 8);
        Number(0xb12c, 20);
        Number(0xc124, 12);
        Number(0xc12c, 40);
        Console.WriteLine(image);
        while (Console.ReadLine() is string command)
        {
            switch (command)
            {
                case "spend": Number(0x5238, 50); Number(0xb124, 7); Number(0x5244, 1); Number(0x7078, 1); break;
                case "scene": Marshal.WriteIntPtr(arena, 0x80b8, 0); break;
                case "wrong-type": Number(0x5008, 0x10); break;
                case "exit": return;
            }
            Console.WriteLine("ok");
        }
    }

    static IEnumerable<T> Children<T>(DependencyObject parent)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T t) yield return t;
            foreach (var other in Children<T>(child)) yield return other;
        }
    }

    public static void Run(MainWindow window, Action render)
    {
        using var host = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--test-scene")
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true
        })!;
        using var input = host.StandardInput;
        void Step(string command)
        {
            input.WriteLine(command);
            if (host.StandardOutput.ReadLine() != "ok") throw new IOException("scene unavailable");
        }
        static void Verify(bool passed, string message)
        {
            if (!passed) throw new Exception(message);
            Console.WriteLine("PASS  " + message);
        }
        long image = long.Parse(host.StandardOutput.ReadLine()!);
        using var session = new LiveGame(Process.GetProcessById(host.Id),
            new SafeProcessHandle(host.Handle, ownsHandle: false), image);
        var original = session.Poll();
        Verify(original.Count == 7 && original[Stat.Coins].Value == 123 && session.Level == 10 && session.XP == 500,
            "separate test process, 7 readings");
        window.Attach(session);
        window.UpdateLayout();
        var panel = (StackPanel)window.FindName("PageBody");
        var hand = Children<TextBox>(panel).Last();
        hand.Text = "2";
        Children<Button>(panel).Last(b => b.Content as string == "修改").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Verify(session.Poll()[Stat.Hand].Value == 2, "one-shot UI write");
        hand.Text = "3";
        Children<Button>(panel).Last(b => b.Content as string == "修改").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Verify(session.Poll()[Stat.Hand].Value == 2, "range guard");
        hand.Text = "2";
        for (int key = 1; key <= 6; key++) window.LiveKey(key);
        var values = session.Poll();
        Verify(values[Stat.Coins].Value == 999999 && values[Stat.Lives].Value == 3 && values[Stat.Self].Value == 0 &&
            values[Stat.Fam].Value == 17 && values[Stat.Limit].Value == 30 && values[Stat.Searches].Value == 4,
            "F1-F6 actions");
        Step("spend");
        window.TickLive();
        values = session.Poll();
        Verify(values[Stat.Coins].Value == 999999 && values[Stat.Self].Value == 0 &&
            values[Stat.Lives].Value == 3 && values[Stat.Searches].Value == 4, "locks after changes");
        render();
        window.LiveKey(10);
        Step("spend");
        window.TickLive();
        Verify(session.Poll()[Stat.Coins].Value == 50, "F10 unlock");
        window.LiveKey(2);
        Step("scene");
        window.TickLive();
        Verify(!session.Poll().ContainsKey(Stat.Self), "scene change invalidates player");
        Step("wrong-type");
        Verify(!session.Poll().ContainsKey(Stat.Coins), "class default excluded");
        input.WriteLine("exit");
        Verify(host.WaitForExit(3000), "independent process exited");
        window.TickLive();
        Verify(Children<Button>(panel).Any(b => b.Content as string == "连接游戏"), "automatic disconnect");
    }
}
