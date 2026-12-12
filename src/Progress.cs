using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace Pgst;

public partial class MainWindow
{
    static string Place(string id) => id switch
    {
        "PaintingLeft" => "左侧画像",
        "PaintingRight" => "右侧画像",
        "PaintingCenter" or "PaintingMiddle" => "中央画像",
        "Gramophone" => "留声机",
        "RabbitFamRoomChair" => "梵的房间 · 椅子",
        "" or "None" => "位置未记录",
        _ => id
    };

    static string Soul(string id)
    {
        string code = id.Split('_').Last();
        string name = code.TrimEnd("0123456789".ToCharArray()) switch
        {
            "CHARITY" => "慈善", "REJECTION" => "拒绝", "PRIDE" => "傲慢", "WRATH" => "愤怒",
            "GREED" => "贪婪", "SLOTH" => "怠惰", "LUST" => "色欲", "ENVY" => "嫉妒",
            "GLUTTONY" => "暴食", "HOPE" => "希望", "BLESSED" => "祝福", "DRUNKARD" => "酒鬼",
            "ICE" => "寒冰", "MISER" => "守财奴", "SILVER" => "银", "GOLD" => "金",
            "DAREKA" => "某人", _ => ""
        };
        return name == "" ? id : $"{name}   ·   {code}";
    }

    void Explore(GameSave s)
    {
        Tip(s.Exploring ? $"剩余探索次数   {Value(s,"RemainingSearchCount")} / {Value(s,"MaxSearchCount")}     ·     仅显示上次存档时的位置"
                        : "当前没有进行中的探索，下方如有记录，仅供回看。", Gold);
        if (s.Locations.Count == 0) Add(Card(Label("此存档尚未记录探索点位。", Dim)));
        foreach (var spot in s.Locations.OrderByDescending(x => x.Found.HasValue))
        {
            bool rabbit = spot.Found.HasValue;
            string label = rabbit ? "黑兔" : "灵魂";
            string right = rabbit ? $"{spot.Item}   ·   {(spot.Found == true ? "已找到" : "未找到")}" : Soul(spot.Item);
            Add(Card(Pair(Stack(Label(label + "   /   " + Place(spot.Place), rabbit ? Pink : White, 16, true),
                Label(spot.Place, Dim, 12)), Label(right, Gold))));
        }
        Tip("中文名称按存档标识翻译。游戏内移动或拾取后，请等游戏保存再重新读取。");
    }

    void Collection(GameSave s)
    {
        Tip("以下为存档中已记录的收集项。钥匙按历史获取记录统计。");
        string keys = string.Join("    /    ", s.Keys.Select(k => k switch
        {
            "KEY_SILVER" => "银钥匙", "KEY_GOLD" => "金钥匙", _ => k
        }));
        Add(Card(Stack(Label($"钥匙    {s.Keys.Count}     ·     已解锁酒类    {s.Drinks.Count}", Gold, 16, true),
            Label(keys.Length > 0 ? keys : "尚无钥匙记录"), Label("酒类编号    " + string.Join("   ", s.Drinks), Dim, 13))));
        var notes = Stack(Label($"笔记    {s.Notes.Count}     ·     已读    {s.Notes.Count(s.ReadNotes.Contains)}", Pink, 16, true));
        foreach (bool read in new[] {false, true})
        {
            var group = s.Notes.Where(x => s.ReadNotes.Contains(x) == read).Order().ToArray();
            if (group.Length > 0) notes.Children.Add(Label((read ? "已读   " : "未读   ") + string.Join("    ", group), read ? Dim : White, 13));
        }
        Add(Card(notes));
        var souls = Stack(Label($"灵魂    {s.Souls.Count} 种", White, 16, true));
        foreach (var (id, n) in s.Souls.OrderBy(x => x.Key))
        {
            var line = Pair(Label(Soul(id)), Label($"×  {n}", Gold));
            line.Margin = new Thickness(0, 9, 0, 0);
            line.ToolTip = id;
            souls.Children.Add(line);
        }
        Add(Card(souls));
    }

    void Backups(GameSave? s)
    {
        Tip(SyncTip, Gold);
        var input = new TextBox { Text = "剧情分支", MaxLength = 32, Margin = new Thickness(0,0,12,0) };
        if (s != null)
        {
            Add(Card(Stack(Label("快照名称", Dim, 13), Pair(input, ActionButton("创建快照", () => Guard(() =>
            {
                store.Snapshot(s, input.Text);
                Reload("快照已创建    ·    ");
            }), true)))));
        }
        var open = ActionButton("打开备份目录", () => Guard(() =>
        {
            Directory.CreateDirectory(store.Backups);
            Process.Start(new ProcessStartInfo(store.Backups) { UseShellExecute = true });
        }));
        Add(Card(Pair(Stack(Label("当前存档", White, 14, true), Label(store.FilePath, Dim, 12)), open)));
        var files = Directory.Exists(store.Backups)
            ? Directory.GetFiles(store.Backups, "*.sav").OrderDescending().ToArray() : [];
        Tip($"共 {files.Length} 份快照    ·    恢复前也会自动备份当前进度，请保留原文件名。");
        foreach (var file in files)
        {
            string name = Path.GetFileNameWithoutExtension(file);
            int separator = name.LastIndexOf("  ", StringComparison.Ordinal);
            string caption = separator > 0 ? name[..separator] : name;
            if (caption.Length >= 21 && DateTime.TryParseExact(caption[..19], "yyyyMMdd-HHmmss-fff",
                null, System.Globalization.DateTimeStyles.None, out var time))
                caption = $"{time:yyyy-MM-dd  HH:mm:ss}     {caption[21..]}";
            var restore = ActionButton("恢复", () => Guard(() =>
            {
                if (s == null || !Confirm($"恢复快照   {caption}\n\n{SyncTip}\n将先备份当前进度，再替换 GameData.sav。")) return;
                store.Restore(s, file);
                Reload("已恢复快照    ·    ");
            }));
            restore.IsEnabled = s != null;
            Add(Card(Pair(Label(caption), restore), 12));
        }
    }
}
