using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;

namespace Pgst;

public partial class MainWindow : Window
{
    readonly SaveStore store;
    GameSave? save;
    readonly DuelPanel duel = new();
    readonly Dictionary<string, TextBox> fields = [];
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(2) };
    Window? mini;
    int page;
    readonly string[] titles = ["数据总览", "存档修改", "对局辅助", "探索透视", "收集进度", "存档管理", "实时修改"];
    const string Gold = "#F2C181", Pink = "#FF88A9", Dim = "#B9ADC5", White = "#F5EFF6", Mint = "#7CDFC1";
    const string SyncTip = "请先退出游戏并等待 Steam 云同步完成。若发生冲突，请核对本地与云端的存档时间。";

    public MainWindow() : this(SaveStore.Local()) { }
    public MainWindow(SaveStore store)
    {
        InitializeComponent();
        this.store = store;
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        string[] icons = ["\uE80F", "\uE9E9", "\uE7FC", "\uE721", "\uE8F1", "\uE74E", "\uE945"];
        for (int i = 0; i < titles.Length; i++)
        {
            int target = i;
            var button = ActionButton("", () => Navigate(target));
            button.Height = 39;
            button.Margin = new Thickness(0, 0, 0, 5);
            button.HorizontalContentAlignment = HorizontalAlignment.Left;
            var icon = Label(icons[i], Dim, 16);
            icon.FontFamily = new FontFamily("Segoe MDL2 Assets");
            icon.Width = 32;
            button.Content = Row(icon, Label(titles[i], Dim, 15));
            Menu.Children.Add(button);
        }
        liveTimer.Tick += (_, _) => TickLive();
        timer.Tick += (_, _) => UpdateRunning();
        Loaded += (_, _) =>
        {
            Guard(() => Version.Text = "游戏  " + (SaveStore.GameVersion() ?? "未检测到"));
            UpdateRunning();
            timer.Start();
            Reload();
        };
    }

    static SolidColorBrush ColorOf(string value) => new((Color)ColorConverter.ConvertFromString(value));
    static TextBlock Label(string text, string color = White, double size = 14, bool bold = false) => new()
    {
        Text = text, Foreground = ColorOf(color), FontSize = size, TextWrapping = TextWrapping.Wrap,
        FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center
    };

    static Button ActionButton(string text, Action callback, bool primary = false)
    {
        var button = new Button { Content = text };
        if (primary)
        {
            button.Background = ColorOf("#F57C9F");
            button.Foreground = ColorOf("#25121F");
            button.FontWeight = FontWeights.SemiBold;
        }
        button.Click += (_, _) => callback();
        return button;
    }

    static StackPanel Row(params UIElement[] elements)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var element in elements) row.Children.Add(element);
        return row;
    }

    static DockPanel Pair(UIElement left, UIElement right)
    {
        var line = new DockPanel();
        DockPanel.SetDock(right, Dock.Right);
        line.Children.Add(right);
        line.Children.Add(left);
        return line;
    }

    static Border Card(UIElement body, int padding = 18) => new()
    {
        Child = body, Background = ColorOf("#251F31"), CornerRadius = new CornerRadius(12),
        Padding = new Thickness(padding), Margin = new Thickness(0, 0, 0, 12)
    };

    static StackPanel Stack(params UIElement[] items)
    {
        var panel = new StackPanel();
        foreach (var item in items)
        {
            if (panel.Children.Count > 0 && item is FrameworkElement e) e.Margin = new Thickness(0, 9, 0, 0);
            panel.Children.Add(item);
        }
        return panel;
    }

    void Add(UIElement item) => PageBody.Children.Add(item);
    void Tip(string text, string color = Dim)
    {
        var hint = Label(text, color, 13);
        hint.Margin = new Thickness(0, 0, 0, 15);
        Add(hint);
    }

    void UpdateRunning()
    {
        bool active = live != null || SaveStore.IsRunning();
        Running.Text = live != null ? $"●   已连接  ·  {locks.Count} 项锁定"
            : active ? "●   游戏中  ·  未连接" : "●   游戏未运行";
        Running.Foreground = active ? GameOpen : ActiveLock;
    }

    void Guard(Action action)
    {
        try { action(); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException
                                  or ArgumentException or System.ComponentModel.Win32Exception)
        {
            MessageBox.Show(this, ex.Message, "操作未完成", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    bool Confirm(string message) => MessageBox.Show(this, message, "酒鬼女神助手",
        MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) == MessageBoxResult.OK;

    bool DiscardEdits() => save == null || fields.All(p => p.Value.Text == save[p.Key].ToString())
                           || Confirm("要放弃尚未保存的数值修改吗？");

    void Refresh(object sender, RoutedEventArgs e)
    {
        if (DiscardEdits()) Reload();
    }

    void Reload(string notice = "")
    {
        save = null;
        try
        {
            save = store.Load();
            Status.Text = notice + $"存档版本 {save["SaveDataVersion"]}     ·     最后写入  {File.GetLastWriteTime(store.FilePath):yyyy-MM-dd  HH:mm:ss}";
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            Status.Text = ex is FileNotFoundException or DirectoryNotFoundException
                ? "未找到 GameData.sav，请在游戏中创建存档后重新读取。" : "读取失败  ·  " + ex.Message;
        }
        Status.ToolTip = store.FilePath;
        fields.Clear();
        Navigate(page);
    }

    void Navigate(int index)
    {
        if (index != page)
        {
            if (!DiscardEdits()) return;
            fields.Clear();
        }
        page = index;
        Heading.Text = titles[page];
        for (int i = 0; i < Menu.Children.Count; i++)
        {
            var button = (Button)Menu.Children[i];
            button.Background = ColorOf(i == page ? "#412435" : "#110F19");
            foreach (TextBlock text in ((StackPanel)button.Content).Children)
                text.Foreground = ColorOf(i == page ? Pink : Dim);
        }
        Scroll.ScrollToHome();
        PageBody.Children.Clear();
        if (page == 6)
        {
            ShowLive();
            return;
        }
        if (page == 2)
        {
            if (mini == null) Add(duel);
            else Add(ActionButton("收回置顶对局小窗", () => mini?.Close()));
            return;
        }
        if (save == null)
        {
            Add(Card(Stack(Label(Status.Text, Gold), Label(store.FilePath, Dim),
                Label("对局辅助仍可独立使用。"))));
            if (page == 5) Guard(() => Backups(null));
            return;
        }
        switch (page)
        {
            case 0: Overview(save); break;
            case 1: Edit(save); break;
            case 3: Explore(save); break;
            case 4: Collection(save); break;
            case 5: Guard(() => Backups(save)); break;
        }
    }

    static string Value(GameSave s, string name) => s[name]?.ToString() ?? "—";

    void Overview(GameSave s)
    {
        var hero = new Grid { Height = 150 };
        var art = (Canvas)FindResource("Cocktail");
        art.HorizontalAlignment = HorizontalAlignment.Right;
        art.Margin = new Thickness(0, 0, 22, 0);
        hero.Children.Add(art);
        var info = Stack(Label("P U K E Y    /    G O D D E S S    S H O T    T R I C K", Gold, 11, true),
            Label($"剧情阶段  {Value(s,"GameLevel")}    ·    {Value(s,"LevelWinCount")} 胜", White, 28, true),
            Label(s.Exploring ? $"探索进行中     剩余 {Value(s,"RemainingSearchCount")} / {Value(s,"MaxSearchCount")} 次" : "当前没有进行中的探索", "#F0C6D8"));
        info.Margin = new Thickness(24, 0, 0, 0);
        info.VerticalAlignment = VerticalAlignment.Center;
        hero.Children.Add(info);
        var banner = Card(hero, 0);
        banner.Background = new LinearGradientBrush(ColorOf("#472039").Color, ColorOf("#291D3F").Color, 12);
        Add(banner);

        var stats = new UniformGrid { Columns = 3, Margin = new Thickness(-5, 0, -5, 0) };
        foreach (var (key, title, color) in new[] {
            ("PlayerLevel", "玩家等级", White), ("Coins", "硬币", Gold), ("AlcoholMax", "醉酒度上限", Pink),
            ("TotalXP", "累计经验", White), ("LP", "残机  /  LP", White), ("InitialActiveTrickCount", "起始手牌", White) })
        {
            var cell = Card(Stack(Label(title, Dim, 13), Label(Value(s,key), color, 24, true)), 15);
            cell.Margin = new Thickness(5, 0, 5, 10);
            stats.Children.Add(cell);
        }
        Add(stats);
        Add(Card(Pair(Stack(Label(s.Exploring ? "本次探索" : "探索记录", White, 16, true),
            Label($"灵魂点位  {s.Locations.Count(x => x.Found == null)}     ·     黑兔线索  {s.Locations.Count(x => x.Found != null)}", Dim, 13)),
            ActionButton("查看位置", () => Navigate(3), true)), 14));
        Add(Card(Pair(Stack(Label("存档快照", White, 16, true),
            Label("在剧情分支前留一份副本，方便回到这个进度。", Dim, 13)), ActionButton("管理存档", () => Navigate(5))), 14));
    }

    void Edit(GameSave s)
    {
        Tip("这里修改磁盘存档。游戏进行中请使用左侧的「实时修改」。");
        foreach (var (key, rule) in s.Edits)
        {
            if (s[key] is not int value) continue;
            if (!fields.TryGetValue(key, out var box))
                fields[key] = box = new TextBox { Text = value.ToString(), Width = 106, MaxLength = 10 };
            else if (box.Parent is Panel parent) parent.Children.Remove(box);
            System.Windows.Automation.AutomationProperties.SetName(box, rule.Label);
            var button = ActionButton(key switch
            {
                "Coins" => "+ 10,000", "PersistentAlcoholMaxBonus" => "归零",
                "RemainingSearchCount" => "补满", "AlcoholMax" => "+ 10", _ => "设为 " + rule.Max
            }, () =>
            {
                if (!int.TryParse(box.Text, out int number)) number = value;
                box.Text = (key switch
                {
                    "Coins" => Math.Clamp((long)number + 10000, 0, rule.Max),
                    "AlcoholMax" => Math.Clamp((long)number + 10, 1, rule.Max),
                    "PersistentAlcoholMaxBonus" => 0, _ => rule.Max
                }).ToString();
            });
            button.Width = 102;
            button.Margin = new Thickness(12, 0, 0, 0);
            Add(Card(Pair(Row(Label(rule.Label + "    ", White, 15, true), Label($"{rule.Min} ～ {rule.Max}", Dim, 12)),
                Row(box, button)), 12));
        }
        if (!s.Exploring) Tip("探索尚未开始，暂不提供次数修改。");
        if (s.UnavailableEdits.Count > 0)
            Tip("暂不可修改：" + string.Join("、", s.UnavailableEdits), Gold);
        if (s.Edits.Count == 0) return;
        Tip("上限与永久加成独立写入，游戏可能重算。输入范围为助手限制。", Gold);
        Add(Pair(Label("写入前将自动创建备份", Dim, 13),
            ActionButton("预览并保存", () => Guard(() => Write(s)), true)));
    }

    void Write(GameSave s)
    {
        var changes = new Dictionary<string,int>();
        foreach (var (key, box) in fields)
        {
            if (!int.TryParse(box.Text, out int value)) throw new ArgumentException(s.Edits[key].Label + " 必须是整数。");
            if (s[key] != value) changes.Add(key, value);
        }
        if (changes.Count == 0) throw new ArgumentException("还没有修改任何数值。");
        var lines = changes.Select(p => $"{s.Edits[p.Key].Label}     {s[p.Key]}  →  {p.Value}");
        if (!Confirm(string.Join("\n", lines) + "\n\n" + SyncTip + "\n\n确认写入并自动备份？")) return;
        store.Apply(s, changes);
        Reload("已保存并备份    ·    ");
    }
}
