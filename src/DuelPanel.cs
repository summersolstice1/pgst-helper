using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Pgst;

public class DuelPanel : UserControl
{
    static readonly Brush Gold = new SolidColorBrush(Color.FromRgb(242, 193, 129));
    static readonly Brush Pink = new SolidColorBrush(Color.FromRgb(255, 118, 155));
    static readonly Brush Muted = new SolidColorBrush(Color.FromRgb(185, 173, 197));
    static readonly string[] Names = ["左杯", "中杯", "右杯"];
    readonly TextBlock suggestion = Label("", Gold, 18);
    readonly TextBlock tips = Label("", Muted);
    readonly TextBlock limit = Label("", Muted);
    readonly UniformGrid odds = new() { Columns = 5, Margin = new Thickness(0, 6, 0, 4) };
    readonly TextBox[] levels, drinks, revealed;

    public DuelPanel()
    {
        var form = new StackPanel();
        Content = form;
        form.Children.Add(Label("手动录入醉意和洗牌前三杯度数，初始值为示例。", Muted));
        levels = Fields(form, ["我的醉意", "我的上限", "梵的醉意", "梵的上限"], ["6", "10", "15", "20"]);
        form.Children.Add(limit);
        var presets = new UniformGrid { Rows = 1, Margin = new Thickness(0, 10, 0, 0) };
        form.Children.Add(presets);
        for (int n = 0; n <= 3; n++)
        {
            var preset = Enumerable.Range(0, 3).Select(i => i < n ? "5" : "1").ToArray();
            var button = new Button { Content = string.Join(" · ", preset), Margin = new Thickness(2, 0, 2, 0),
                Padding = new Thickness(2, 0, 2, 0), ToolTip = "填入三杯，清空查验记录" };
            button.Click += (_, _) => ApplyPreset(preset);
            presets.Children.Add(button);
        }
        drinks = Fields(form, ["度数 A", "度数 B", "度数 C"], ["5", "5", "1"]);
        var clear = new Button { Content = "清除查验", HorizontalAlignment = HorizontalAlignment.Right,
            Padding = new Thickness(10, 0, 10, 0) };
        var row = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
        DockPanel.SetDock(clear, Dock.Right);
        row.Children.Add(clear);
        row.Children.Add(Label("查验后填入位置，未知留空", Muted));
        form.Children.Add(row);
        revealed = Fields(form, Names, ["", "", ""]);
        clear.Click += (_, _) => { foreach (var input in revealed) input.Clear(); };

        var output = new StackPanel();
        output.Children.Add(suggestion);
        output.Children.Add(odds);
        output.Children.Add(tips);
        form.Children.Add(new Border {
            Child = output, Background = new SolidColorBrush(Color.FromRgb(37, 31, 49)),
            Padding = new Thickness(12), CornerRadius = new CornerRadius(10), Margin = new Thickness(0, 8, 0, 8)
        });
        form.Children.Add(Label("按随机洗牌、梵随机选剩下的一杯估算。仅算双方各喝一杯，未计特殊规则。超醉计入胜，胜平负以外为继续。", Muted, 12));
        foreach (var box in levels.Concat(drinks).Concat(revealed))
            box.TextChanged += (_, _) => UpdateOdds();
        UpdateOdds();
    }

    static TextBlock Label(string text, Brush color, double size = 13) => new()
    {
        Text = text, Foreground = color, FontSize = size, TextWrapping = TextWrapping.Wrap,
        VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 2, 0, 2)
    };

    static TextBox[] Fields(StackPanel form, string[] labels, string[] values)
    {
        var block = new UniformGrid { Rows = 1, Margin = new Thickness(-3, 4, -3, 4) };
        form.Children.Add(block);
        var fields = new TextBox[labels.Length];
        for (int i = 0; i < labels.Length; i++)
        {
            var column = new StackPanel { Margin = new Thickness(3, 0, 3, 0) };
            column.Children.Add(Label(labels[i], Muted));
            var input = new TextBox { Text = values[i], TextAlignment = TextAlignment.Center, MaxLength = 6 };
            input.GotKeyboardFocus += (_, _) => input.SelectAll();
            System.Windows.Automation.AutomationProperties.SetName(input, labels[i]);
            column.Children.Add(input);
            block.Children.Add(column);
            fields[i] = input;
        }
        return fields;
    }

    void ApplyPreset(string[] preset)
    {
        for (int i = 0; i < 3; i++)
        {
            drinks[i].Text = preset[i];
            revealed[i].Clear();
        }
    }

    void UpdateOdds()
    {
        odds.Children.Clear();
        limit.Text = tips.Text = "";
        suggestion.Foreground = Pink;
        suggestion.Text = "醉意须为非负整数，且低于各自上限";
        var data = new int[4];
        for (int i = 0; i < data.Length; i++)
            if (!int.TryParse(levels[i].Text, out data[i]) || data[i] < 0) return;
        int myRoom = data[1] - data[0], famRoom = data[3] - data[2];
        if (myRoom <= 0 || famRoom <= 0) return;
        limit.Text = $"我再喝 {myRoom} 出局 · 梵再喝 {famRoom} 出局，{famRoom + 10} 超醉";
        suggestion.Text = "请用整数填写三杯度数和已查验的杯子";
        var values = new int[3];
        var known = new int?[3];
        for (int i = 0; i < 3; i++)
        {
            if (!int.TryParse(drinks[i].Text, out values[i])) return;
            if (string.IsNullOrWhiteSpace(revealed[i].Text)) continue;
            if (!int.TryParse(revealed[i].Text, out int value)) return;
            known[i] = value;
        }
        var results = Duel.Evaluate(values, known, myRoom, famRoom);
        if (results[0].Total == 0)
        {
            suggestion.Text = "查验结果与三杯组合不符，请核对度数";
            return;
        }

        var best = results.MinBy(x => x.Priority)!;
        var picks = Names.Where((_, i) => results[i].Priority == best.Priority).ToArray();
        bool unsafeAll = values.Min() >= myRoom;
        suggestion.Text = unsafeAll ? "三杯都会出局，先考虑换酒或用牌"
            : picks.Length == 3 ? "三杯机会相同" : "建议选" + string.Join("或", picks);
        foreach (var title in new[] { "位置", "胜", "平", "负", "超醉" })
            odds.Children.Add(Label(title, Muted));
        for (int i = 0; i < 3; i++)
        {
            var item = results[i];
            var color = item.Priority == best.Priority && !unsafeAll ? Gold : Muted;
            odds.Children.Add(Label(Names[i], color));
            foreach (int count in new[] { item.Wins, item.Draws, item.Losses, item.BonusWins })
                odds.Children.Add(Label($"{100.0 * count / item.Total:0.#}%", color));
        }
        suggestion.Foreground = unsafeAll ? Pink : Gold;
        tips.Text = unsafeAll ? "若有「碎杯破局」，可跳过本回合饮酒。"
            : best.Losses + best.Draws > 0 || (picks.Length == 3 && values.Distinct().Count() > 1)
                ? "若有「查验」，先看一杯，再填入对应位置。"
            : best.BonusWins == best.Total ? "可触发超醉硬币奖励，无需再提升度数。"
            : best.Wins == best.Total ? "这杯可以稳胜。若想冲超醉，考虑用「恶魔的祝福」提升留给梵的度数。"
            : "优先避开败局，再争取获胜。同等机会下选度数低的杯子。";
    }
}
