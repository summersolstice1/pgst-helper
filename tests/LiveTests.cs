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
        Number(0x837c, 1);
        // 桌面依次存储右、左、中杯。模拟派生类与基类指针，位置相对于桌面中心。
        void SceneObject(int obj, int cls, int kind)
        {
            int type = 0xd000 + kind * 0x100;
            Marshal.WriteIntPtr(image, cls, arena + type);
            Pointer(obj + 16, type);
        }
        SceneObject(0xe000, 0x8afc518, 0);
        Pointer(0xe010, 0xd300);
        Number(0xd038, 1);
        Number(0xd338, 2);
        Pointer(0xd330, 0xd400);
        Pointer(0xd408, 0xd030);
        Pointer(0xe1b8, 0xe400);
        Marshal.Copy(new double[] {100}, 0, arena + 0xe610, 1);
        Pointer(0xe310, 0xe800);
        Number(0xe318, 3);
        Number(0xe31c, 4);
        double[] positions = [120, 80, 100];
        int[] degrees = [9, -3, 5];
        for (int i = 0; i < 3; i++)
        {
            int glass = 0xf000 + 0x1000 * i;
            Pointer(0xe800 + 8 * i, glass);
            SceneObject(glass, 0x8b004c0, 1);
            SceneObject(glass + 0x800, 0x8afedd0, 2);
            Pointer(glass + 0x1b8, glass + 0x400);
            Marshal.Copy(positions, i, arena + glass + 0x610, 1);
            Pointer(glass + 0x2e0, glass + 0x800);
            Number(glass + 0x84c, degrees[i]);
        }
        Console.WriteLine(image);
        while (Console.ReadLine() is string command)
        {
            switch (command)
            {
                case "spend": Number(0x5238, 50); Number(0xb124, 7); Number(0x5244, 1); Number(0x7078, 1); break;
                case "scene": Marshal.WriteIntPtr(arena, 0x80b8, 0); break;
                case "battle": Pointer(0x80b8, 0xa000); break;
                case "reset": Number(0xc124, 10); Number(0xb12c, 20); break;
                case "turn": Number(0x837c, 2); break;
                case "glasses": Pointer(0x82a8, 0xe000); break;
                case "missing": Number(0xe318, 2); break;
                case "overlap": Number(0xe318, 3); Marshal.Copy(new double[] {100}, 0, arena + 0xf610, 1); break;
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

    public static void Run(MainWindow window, Action render, Action<Window> renderMini)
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
        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Click((Button)window.FindName("MiniButton"));
        var mini = Application.Current.Windows.Cast<Window>().Single(w => w != window);
        mini.UpdateLayout();
        var boxes = Children<TextBox>(mini).ToArray();
        string[] Levels() => boxes.Take(4).Select(b => b.Text).ToArray();
        bool Shows(string part) => Children<TextBlock>(mini).Any(t => t.Text.Contains(part));
        Verify(Levels().SequenceEqual(["8","20","12","40"]) && boxes.Take(4).All(b => b.IsReadOnly),
            "floating duel synchronizes without opening duel page");
        Verify(boxes.Skip(4).All(b => b.Text == ""), "no default cup data");
        boxes[4].Text = "5"; boxes[5].Text = "5"; boxes[6].Text = "1"; boxes[7].Text = "1";
        boxes[4].Text = "9";
        Verify(boxes[7].Text == "", "manual drink change invalidates reveal");
        boxes[7].Text = "1";
        Step("spend"); window.TickLive();
        Verify(boxes[0].Text == "7" && boxes[7].Text == "1", "same turn preserves manual reveal");
        Step("turn"); window.TickLive();
        Verify(boxes.Skip(4).All(b => b.Text == ""), "turn invalidates prior cups");
        Step("glasses"); window.TickLive();
        Verify(boxes.Skip(7).Select(b => b.Text).SequenceEqual(["-3","5","9"]), "board slots sorted by relative position");
        renderMini(mini);
        Click(Children<Button>(mini).Single(b => b.Content as string == "手动校正"));
        Verify(!boxes[4].IsReadOnly && boxes[4].Text == "-3", "manual override starts with current degrees");
        boxes[4].Text = "1";
        Verify(boxes.Skip(7).All(b => b.Text == ""), "correction clears old positions");
        Click(Children<Button>(mini).Single(b => b.Content as string == "恢复自动"));
        Verify(boxes.Skip(7).Select(b => b.Text).SequenceEqual(["-3","5","9"]) && boxes[7].IsReadOnly,
            "restore live positions after manual correction");
        Step("missing"); window.TickLive();
        Verify(boxes.Skip(4).All(b => b.Text == ""), "partial board clears previous cups");
        Step("overlap"); window.TickLive();
        Verify(boxes.Skip(4).All(b => b.Text == ""), "ambiguous positions rejected");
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
        var inputs = Children<TextBox>(panel).ToArray();
        var apply = Children<Button>(panel).Where(b => b.Content as string == "修改").ToArray();
        void SetFam(int target)
        {
            inputs[3].Text = target.ToString();
            Click(apply[3]);
        }
        SetFam(39);
        Verify(boxes[2].Text == "39" && boxes[3].Text == "40", "below threshold");
        window.LiveKey(4);
        Verify(boxes[2].Text == "44" && boxes[3].Text == "40", "F4 crosses threshold");
        Step("reset");
        window.LiveKey(4);
        Verify(boxes[2].Text == "15", "F4 uses changes between timer ticks");
        window.LiveKey(6);
        Step("reset");
        window.LiveKey(6);
        Verify(boxes[1].Text == "30", "F6 reads current limit");
        SetFam(40);
        Verify(boxes[2].Text == "40" && Shows("出局线") && !Shows("建议选"), "at threshold stops odds");
        SetFam(50);
        Verify(boxes[2].Text == "50" && Shows("超醉门槛"), "overkill threshold");
        SetFam(10000);
        Verify(session.Poll()[Stat.Fam].Value == 50, "reject invalid target");
        SetFam(9999); window.LiveKey(4);
        Verify(session.Poll()[Stat.Fam].Value == 9999 && Children<TextBlock>(panel).Any(t => t.Text.Contains("未变化")),
            "capped F4 reports no change");
        SetFam(50);
        inputs[1].Text = "30"; Click(apply[1]);
        Verify(session.Poll()[Stat.Self].Value == 7, "self limit still protected");
        var toggles = Children<Button>(panel).Where(b => b.Content as string == "锁定").ToArray();
        Click(toggles[3]); Click(toggles[5]);
        window.LiveKey(4); window.LiveKey(6);
        Step("reset"); window.TickLive();
        Verify(session.Poll()[Stat.Fam].Value == 55 && session.Poll()[Stat.Limit].Value == 40 &&
            Levels().SequenceEqual(["7","40","55","40"]), "F4 and F6 retain updated locks and synchronize limits");
        window.LiveKey(10);
        window.LiveKey(2);
        Step("scene");
        window.TickLive();
        Verify(!session.Poll().ContainsKey(Stat.Self), "scene change invalidates player");
        Verify(inputs[3].Text == "" && boxes.All(b => b.Text == "") && Shows("等待对局"), "scene clears stale inputs");
        Step("battle"); window.TickLive();
        Verify(boxes[2].Text == "55", "scene resumes");
        Step("wrong-type");
        Verify(!session.Poll().ContainsKey(Stat.Coins), "class default excluded");
        input.WriteLine("exit");
        Verify(host.WaitForExit(3000), "independent process exited");
        window.TickLive();
        Verify(boxes.All(b => b.Text == "") && Shows("未连接") && !Shows("建议选"), "disconnect clears recommendations");
        mini.Close();
        Verify(Children<Button>(panel).Any(b => b.Content as string == "连接游戏"), "automatic disconnect");
    }
}
