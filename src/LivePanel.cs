using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Pgst;

public partial class MainWindow
{
    readonly DispatcherTimer liveTimer = new() { Interval = TimeSpan.FromMilliseconds(150) };
    LiveGame? live;
    readonly Dictionary<Stat, (long Owner, int Value)> locks = [];
    readonly Dictionary<Stat, (TextBlock Current, TextBox Input, Button Apply, Button? Lock)> controls = [];
    readonly Dictionary<Stat, string> labels = new()
    {
        [Stat.Coins] = "硬币", [Stat.Self] = "我的醉酒度", [Stat.Lives] = "残机",
        [Stat.Fam] = "梵的醉酒度", [Stat.Searches] = "探索次数", [Stat.Limit] = "我的酒量上限",
        [Stat.Hand] = "起始手牌"
    };
    Dictionary<Stat, Reading> readings = [];
    readonly TextBlock liveInfo = Label("", Gold, 13);
    readonly TextBlock liveResult = Label("", Mint, 13);
    readonly Dictionary<int, bool> keys = [];

    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out int pid);

    bool GameInFront()
    {
        GetWindowThreadProcessId(GetForegroundWindow(), out var id);
        return live != null && id == live.Pid;
    }

    void LiveKeys(bool enable)
    {
        // 只占用当前可写项的快捷键。冲突的按键等下次激活时再尝试。
        bool writable = enable && live != null && readings.Keys.Any(live.CanWrite);
        if (!writable && keys.Count == 0) return;
        var handle = new WindowInteropHelper(this).Handle;
        ReadOnlySpan<int> shortcuts = [1, 2, 3, 4, 5, 6, 10];
        foreach (int key in shortcuts)
        {
            var stat = (Stat)(key - 1);
            if (!writable || (key != 10 && (!readings.ContainsKey(stat) || !live!.CanWrite(stat))))
            {
                if (keys.Remove(key, out bool registered) && registered) UnregisterHotKey(handle, 100 + key);
                continue;
            }
            if (keys.ContainsKey(key)) continue;
            keys[key] = RegisterHotKey(handle, 100 + key, 0x4000, (uint)(0x6f + key));
            if (!keys[key]) liveResult.Text = $"F{key} 已被占用，请使用窗口按钮。";
        }
    }

    void ShowLive()
    {
        Tip("实验功能，尚未在真实对局验证。游戏可能自动保存更改。请先备份进度。", Gold);
        var connect = ActionButton(live == null ? "连接游戏" : "断开连接", () =>
        {
            if (live != null) { DisconnectLive("已断开，所有锁定已停止。"); return; }
            if (!Confirm("实时修改可能被游戏自动保存。断开连接不会撤销已写入的值。\n\n确认已备份进度并连接游戏？")) return;
            RunLive(() => Attach(LiveGame.Connect()));
        }, live == null);
        if (liveInfo.Parent is Panel parent) parent.Children.Remove(liveInfo);
        if (liveResult.Parent is Panel previous) previous.Children.Remove(liveResult);
        Add(Card(Pair(liveInfo, connect), 11));
        controls.Clear();
        foreach (var (stat, label) in labels)
        {
            var input = new TextBox { Width = 82, MaxLength = 6, Margin = new Thickness(8,0,8,0) };
            System.Windows.Automation.AutomationProperties.SetName(input, label);
            var value = Label("—", Gold, 13);
            var apply = ActionButton("修改", () => RunLive(() => ApplyLive(stat, false)));
            Button? toggle = stat == Stat.Hand ? null : ActionButton("锁定", () => RunLive(() => ApplyLive(stat, true)));
            var row = Row(input, apply);
            if (toggle != null)
            {
                toggle.Margin = new Thickness(8,0,0,0);
                toggle.Width = 84;
                row.Children.Add(toggle);
            }
            else row.Children.Add(new Border { Width = 92, Child = Label("  开局生效", Dim, 12) });
            controls.Add(stat, (value, input, apply, toggle));
            var title = Label(stat == Stat.Hand ? label : $"F{(int)stat+1}    {label}", White, 14, true);
            title.Width = 152;
            var card = Card(Pair(Row(title, value), row), 9);
            card.Margin = new Thickness(0,0,0,6);
            Add(card);
        }
        Add(Pair(liveResult, ActionButton("F10  解除全部锁定", UnlockAll)));
        Tip("F1 硬币锁至 999999   ·   F2 清零锁定   ·   F3 残机补满锁定   ·   F5 探索补满锁定\nF4 梵 +5（可超出局线，最多 9999）   ·   F6 上限 +10。F4、F6 保持已有锁定。");
        DrawLive();
    }

    internal void Attach(LiveGame session)
    {
        live = session;
        liveResult.Text = "已连接。仅可修改已确认可写的项目。";
        liveTimer.Start();
        if (page == 6) Navigate(6);
        TickLive();
    }

    void DisconnectLive(string notice)
    {
        liveTimer.Stop();
        LiveKeys(false);
        locks.Clear();
        readings.Clear();
        live?.Dispose();
        live = null;
        duel.Sync(false, default, default, 0, null);
        liveResult.Text = notice;
        UpdateRunning();
        if (page == 6) Navigate(6);
    }

    void RunLive(Action action)
    {
        try { action(); }
        catch (ArgumentException ex) { liveResult.Text = ex.Message; }
        catch (Exception ex) when (ex is IOException or Win32Exception or UnauthorizedAccessException or InvalidOperationException)
        {
            DisconnectLive(ex.Message);
        }
    }

    internal void TickLive() => RunLive(() =>
    {
        if (live == null) return;
        if (live.Exited) { DisconnectLive("游戏已退出，所有锁定已停止。"); return; }
        var previous = readings;
        readings = live.Poll();
        bool changed = false;
        foreach (var (stat, target) in locks.ToArray())
        {
            if (!readings.TryGetValue(stat, out var current) || !live.CanWrite(stat) || current.Owner != target.Owner ||
                target.Value < current.Min || target.Value > current.Max)
            {
                locks.Remove(stat);
                liveResult.Text = $"{labels[stat]} 的对象、可写状态或范围已变化，已解锁。";
                continue;
            }
            if (target.Value != current.Value)
            {
                changed |= live.Change(stat, current.Owner, target.Value);
            }
        }
        if (changed) readings = live.Poll();
        LiveKeys(GameInFront());
        foreach (var (stat, field) in controls)
        {
            if (previous.TryGetValue(stat, out var old) &&
                (!readings.TryGetValue(stat, out var now) || old.Owner != now.Owner || !live.CanWrite(stat)))
                field.Input.Clear();
        }
        duel.Sync(true, readings.GetValueOrDefault(Stat.Self), readings.GetValueOrDefault(Stat.Fam),
            live.Turn, live.Board, live.SupportsDuel);
        UpdateRunning();
        if (page == 6) DrawLive();
    });

    void DrawLive()
    {
        if (live == null) liveInfo.Text = "未连接  ·  启动游戏后点击连接";
        else
        {
            string progress = live.Level > 0 && live.XP >= 0 ? $"等级 {live.Level}  ·  经验 {live.XP}  ·  " : "";
            string status = readings.Count == 0 ? "暂无可用读数" : $"{progress}锁定 {locks.Count} 项";
            liveInfo.Text = $"{live.Compatibility}  ·  进程 {live.Pid}  ·  {status}";
        }
        foreach (var (stat, c) in controls)
        {
            bool ready = readings.TryGetValue(stat, out var value);
            bool writable = ready && live?.CanWrite(stat) == true;
            bool locked = locks.ContainsKey(stat);
            c.Current.Text = !ready ? "当前不可用" : stat switch
            {
                Stat.Fam when value.Value >= value.Threshold + 10 => $"{value.Value} / {value.Threshold}  超醉门槛",
                Stat.Self or Stat.Fam when value.Value >= value.Threshold => $"{value.Value} / {value.Threshold}  已达出局线",
                Stat.Self or Stat.Fam => $"{value.Value}   /   {value.Threshold} 出局",
                Stat.Lives or Stat.Searches => $"{value.Value}   /   {value.Max}",
                _ => value.Value.ToString()
            };
            c.Apply.Content = ready && !writable ? "只读" : "修改";
            c.Input.IsEnabled = c.Apply.IsEnabled = writable && !locked;
            if (writable && c.Input.Text == "" && !c.Input.IsKeyboardFocused)
                c.Input.Text = value.Value.ToString();
            c.Current.ToolTip = c.Input.ToolTip = writable ? $"允许输入 {value.Min} ～ {value.Max}"
                : ready ? "当前版本仅支持读取此项" : "当前场景或版本未提供可确认的读数";
            if (c.Lock == null) continue;
            c.Lock.IsEnabled = writable;
            c.Lock.Content = locked ? "解锁" : "锁定";
            c.Lock.Foreground = locked ? ActiveLock : IdleLock;
        }
    }

    void ApplyLive(Stat stat, bool toggle, int? preset = null)
    {
        if (live == null || !readings.TryGetValue(stat, out var value) || !live.CanWrite(stat)) return;
        if (toggle && locks.Remove(stat))
        {
            liveResult.Text = $"{labels[stat]} 已解锁。";
        }
        else
        {
            int target = preset.GetValueOrDefault();
            if (!preset.HasValue && !int.TryParse(controls[stat].Input.Text, out target))
                throw new ArgumentException("请输入整数。");
            bool changed = live.Change(stat, value.Owner, target);
            bool keepLocked = toggle || locks.ContainsKey(stat);
            if (keepLocked) locks[stat] = (value.Owner, target);
            if (controls.TryGetValue(stat, out var c)) c.Input.Text = target.ToString();
            string result = changed ? "回读确认" : "数值未变化";
            liveResult.Text = $"{labels[stat]} {result}  {target}" + (keepLocked ? "  ·  已锁定" : "");
        }
        TickLive();
    }

    internal void LiveKey(int key)
    {
        if (key == 10) { UnlockAll(); return; }
        var stat = (Stat)(key - 1);
        // 增量快捷键应以按键当下的读数为起点。
        if (key is 4 or 6) TickLive();
        if (live == null || !readings.TryGetValue(stat, out var now) || !live.CanWrite(stat)) return;
        int target = stat switch
        {
            Stat.Self => 0, Stat.Fam => Math.Min(now.Max, now.Value + 5),
            Stat.Limit => Math.Min(now.Max, now.Value + 10), _ => now.Max
        };
        RunLive(() => ApplyLive(stat, key is 1 or 2 or 3 or 5, target));
    }

    void UnlockAll()
    {
        locks.Clear();
        UpdateRunning();
        liveResult.Text = "全部锁定已解除，当前数值保留。";
        if (page == 6) DrawLive();
    }

    static readonly SolidColorBrush ActiveLock = ColorOf(Mint);
    static readonly SolidColorBrush IdleLock = ColorOf(White);
    static readonly SolidColorBrush GameOpen = ColorOf(Gold);
}
