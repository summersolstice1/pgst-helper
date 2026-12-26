using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32.SafeHandles;

namespace Pgst;

static partial class LiveTests
{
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
        RunLayout(window, render, renderMini, false);
        RunLayout(window, render, renderMini, true);
    }

    public static void CheckMetadata()
    {
        var fixture = new MetadataFixture();
        fixture.Add("Duplicate", 0x20100);
        fixture.Add("Duplicate", 0x20110);
        fixture.Add("Mixed", 0x20120, ("One", 3, 0x40), ("One", 3, 0x48),
            ("Two", 3, 0x50), ("Three", 3, 0x50), ("Four", 3, 0x54));
        var metadata = new GameMetadata(fixture.Stream, "Duplicate", "Mixed");
        if (metadata.Class("Duplicate") != 0 || metadata.Field("Mixed", "One", 3) != 0 ||
            metadata.Field("Mixed", "Two", 3) != 0 || metadata.Field("Mixed", "Three", 3) != 0 ||
            metadata.Field("Mixed", "Four", 3) != 0x54)
            throw new Exception("ambiguous registrations or fields");
        try { _ = new GameLayout(fixture.Stream); throw new Exception("missing engine accepted"); }
        catch (IOException) { }
        Console.WriteLine("PASS  missing engine, duplicate classes, fields and overlapping offsets");
    }

    static void RunLayout(MainWindow window, Action render, Action<Window> renderMini, bool moved)
    {
        string mode = moved ? "moved" : "base";
        using var host = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--test-scene " + mode)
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
        LiveGame Open(GameLayout layout, bool readOnly = false) => new(Process.GetProcessById(host.Id),
            new SafeProcessHandle(host.Handle, ownsHandle: false), image, layout, readOnly);
        var layout = new GameLayout(Metadata(moved).Stream);
        using var session = Open(layout);
        var original = session.Poll();
        Verify(original.Count == 7 && original[Stat.Coins].Value == 123 && session.Level == 10 && session.XP == 500,
            $"{mode} layout, separate process, 7 readings");
        Step("rebind");
        Verify(session.Poll().Count == 0 && session.Poll().Count == 7, "engine reference rediscovered");
        Step("swap");
        Verify(session.Poll().Count == 4, "mismatched component owners disable duel only");
        try { session.Change(Stat.Fam, original[Stat.Fam].Owner, 99); throw new Exception("stale write"); }
        catch (IOException) { }
        Step("owners");
        Verify(session.Poll()[Stat.Fam].Value == 12 && session.Poll()[Stat.Self].Value == 8,
            "mismatched components untouched");
        var panel = (StackPanel)window.FindName("PageBody");
        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (moved)
        {
            void Disconnect() => Click(Children<Button>(panel).Single(b => b.Content as string == "断开连接"));
            using var inspect = Open(layout, readOnly: true);
            window.Attach(inspect);
            window.UpdateLayout();
            window.LiveKey(1);
            Verify(Children<Button>(panel).Count(b => b.Content as string == "只读" && !b.IsEnabled) == 7 &&
                session.Poll()[Stat.Coins].Value == 123, "read-only UI and hotkey");
            try { inspect.Change(Stat.Coins, original[Stat.Coins].Owner, 1234); throw new Exception("read-only write"); }
            catch (ArgumentException) { }
            Disconnect();
            using var limited = Open(new GameLayout(Metadata(moved, true).Stream));
            window.Attach(limited);
            window.UpdateLayout();
            window.LiveKey(1);
            window.LiveKey(4);
            Verify(!limited.SupportsDuel && !limited.CanWrite(Stat.Coins) && limited.Poll().Count == 3 &&
                session.Poll()[Stat.Coins].Value == 123 && session.Poll()[Stat.Fam].Value == 12,
                "changed field type and missing duel data block only affected writes");
            Click((Button)window.FindName("MiniButton"));
            var manual = Application.Current.Windows.Cast<Window>().Single(w => w != window);
            manual.UpdateLayout();
            var fields = Children<TextBox>(manual).ToArray();
            fields[0].Text = "6";
            fields[4].Text = "9";
            window.TickLive();
            Verify(fields.All(f => !f.IsReadOnly) && fields[0].Text == "6" && fields[4].Text == "9",
                "unsupported duel keeps manual input");
            manual.Close();
            Disconnect();
        }
        window.Attach(session);
        window.UpdateLayout();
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
        Step("different-parent"); window.TickLive();
        Verify(boxes.Skip(4).All(b => b.Text == ""), "incomparable cup coordinates clear positions");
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
        Step("ambiguity");
        Verify(!session.Poll().ContainsKey(Stat.Coins), "ambiguous progress object disabled");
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
