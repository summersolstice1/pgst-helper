using System.IO;
using System.Text;
using System.Buffers.Binary;

namespace Pgst;

public record Spot(string Place, string Item, bool? Found);
public record Limit(string Label, int Min, int Max);

public sealed class GameSave
{
    public byte[] Bytes { get; }
    readonly Dictionary<string, int> offsets = [];
    public int? this[string key] => offsets.TryGetValue(key, out int pos)
        ? BinaryPrimitives.ReadInt32LittleEndian(Bytes.AsSpan(pos)) : null;
    public Dictionary<string, int> Souls { get; } = [];
    public List<string> Keys { get; } = [];
    public List<string> Notes { get; } = [];
    public List<string> ReadNotes { get; } = [];
    public List<int> Drinks { get; } = [];
    public List<Spot> Locations { get; } = [];
    public bool Exploring { get; private set; }
    internal ushort EngineMinor { get; }
    public IReadOnlyList<string> UnavailableEdits { get; }
    public IReadOnlyDictionary<string, Limit> Edits => edits;
    readonly Dictionary<string, Limit> edits = new()
    {
        ["Coins"] = new("硬币", 0, 999999),
        ["AlcoholMax"] = new("醉酒度上限", 1, 999),
        ["PersistentAlcoholMaxBonus"] = new("永久上限加成", -99, 999),
        ["LP"] = new("残机 LP", 0, 3),
        ["InitialActiveTrickCount"] = new("起始手牌", 0, 2)
    };

    public GameSave(byte[] bytes)
    {
        Bytes = bytes;
        using var reader = new BinaryReader(new MemoryStream(bytes, false));
        Check(reader.ReadUInt32() == 0x53415647 && reader.ReadInt32() == 3);
        reader.BaseStream.Position = 16;
        Check(reader.ReadUInt16() == 5);
        EngineMinor = reader.ReadUInt16();
        reader.BaseStream.Position += 6;
        Name(reader);
        Check(reader.ReadInt32() == 3);
        int versions = Count(reader);
        reader.BaseStream.Position += versions * 20L;
        Check(Name(reader) == "/Script/Bacchus.BCS_SaveGame" && reader.ReadByte() == 0);
        ReadGroup(reader, "Game");
        Check(reader.ReadInt32() == 0 && reader.BaseStream.Position == bytes.Length);
        Check(this["SaveDataVersion"] is > 0);

        // 版本号仅标识存档。逐项核对已有字段，避免用旧版限制改写含义已变化的值。
        var unavailable = new List<string>();
        if (Exploring)
        {
            if (this["MaxSearchCount"] is int max && max > 0)
                edits["RemainingSearchCount"] = new("剩余探索次数", 0, max);
            else unavailable.Add("剩余探索次数（无法确认本次上限）");
        }
        foreach (var (key, rule) in edits.ToArray())
        {
            int? value = this[key];
            if (value >= rule.Min && value <= rule.Max) continue;
            edits.Remove(key);
            unavailable.Add(rule.Label + (value == null ? "（缺失或类型不符）" : "（当前值超出范围）"));
        }
        UnavailableEdits = unavailable;
    }

    public byte[] Change(IReadOnlyDictionary<string, int> changes)
    {
        var copy = (byte[])Bytes.Clone();
        foreach (var (key, value) in changes)
        {
            if (!Edits.TryGetValue(key, out var rule) || !offsets.TryGetValue(key, out int pos))
                throw new InvalidDataException("此存档没有可修改的对应字段。");
            if (value < rule.Min || value > rule.Max)
                throw new ArgumentException($"{rule.Label} 请输入 {rule.Min} 至 {rule.Max} 之间的整数。");
            BinaryPrimitives.WriteInt32LittleEndian(copy.AsSpan(pos), value);
        }
        return copy;
    }

    static void Check(bool valid)
    {
        if (!valid) throw new InvalidDataException("存档结构不匹配或文件损坏，已阻止写入。");
    }

    static int Count(BinaryReader reader)
    {
        int n = reader.ReadInt32();
        Check(n >= 0 && n <= reader.BaseStream.Length - reader.BaseStream.Position);
        return n;
    }

    static string Name(BinaryReader reader)
    {
        int length = reader.ReadInt32();
        if (length == 0) return "";
        long size = length < 0 ? -2L * length : length;
        Check(size <= reader.BaseStream.Length - reader.BaseStream.Position);
        var data = reader.ReadBytes((int)size);
        var text = (length < 0 ? Encoding.Unicode : Encoding.UTF8).GetString(data);
        Check(text.EndsWith('\0'));
        return text[..^1];
    }

    // 此格式的类型标签按前序排列，每项携带直接子类型数量。
    static string TypeName(BinaryReader reader)
    {
        int pending = 1;
        var names = new List<string>();
        while (pending > 0)
        {
            names.Add(Name(reader));
            pending += Count(reader) - 1;
        }
        return string.Join("/", names);
    }

    void ReadGroup(BinaryReader reader, string group)
    {
        string place = "", item = "", fallback = "";
        bool? found = null;
        var seen = new HashSet<string>();
        while (true)
        {
            var key = Name(reader);
            if (key == "None") break;
            Check(seen.Add(key));
            string type = TypeName(reader);
            int size = Count(reader);
            byte flags = reader.ReadByte();
            Check(flags is 0 or 8 or 16);
            int start = (int)reader.BaseStream.Position;
            int end = checked(start + size);
            Check(end <= Bytes.Length);
            // 只接受约定路径，避免把新增的同名根字段当作 SearchState 内的探索次数。
            bool knownInt = group switch
            {
                "Game" => edits.ContainsKey(key) || key is "SaveDataVersion" or "GameLevel"
                    or "LevelWinCount" or "PlayerLevel" or "TotalXP",
                "Search" => key is "RemainingSearchCount" or "MaxSearchCount",
                _ => false
            };
            if (knownInt && type == "IntProperty")
            {
                Check(size == 4 && flags == 0 && offsets.TryAdd(key, start));
                reader.BaseStream.Position = end;
            }
            else switch (group, key, type)
            {
                case ("Game", "SearchState", "StructProperty/BCS_SearchSaveState//Script/Bacchus"):
                    ReadGroup(reader, "Search");
                    break;
                case ("Game", "AcquiredSoulCounts", "MapProperty/NameProperty/IntProperty"):
                    Check(reader.ReadInt32() == 0);
                    for (int i = Count(reader); i > 0; i--)
                        Check(Souls.TryAdd(Name(reader), reader.ReadInt32()));
                    break;
                case ("Game", "UnlockedDrinkIDs", "ArrayProperty/IntProperty"):
                    for (int i = Count(reader); i > 0; i--) Drinks.Add(reader.ReadInt32());
                    break;
                case ("Game", "EverAcquiredKeyItemIDs" or "AcquiredTipIDs" or "ReadTipIDs", "ArrayProperty/NameProperty"):
                    var list = key == "EverAcquiredKeyItemIDs" ? Keys : key == "ReadTipIDs" ? ReadNotes : Notes;
                    for (int i = Count(reader); i > 0; i--) list.Add(Name(reader));
                    break;
                case ("Search", "bInProgress", "BoolProperty"): Exploring = flags == 16; break;
                case ("Search", "RabbitSpotName", "NameProperty"): fallback = Name(reader); break;
                case ("Search", "SoulAssignments", "ArrayProperty/StructProperty/BCS_SearchSavedSoulAssignment//Script/Bacchus"):
                case ("Search", "RabbitAssignments", "ArrayProperty/StructProperty/BCS_SearchSavedRabbitAssignment//Script/Bacchus"):
                    for (int i = Count(reader); i > 0; i--) ReadGroup(reader, key);
                    break;
                case ("SoulAssignments" or "RabbitAssignments", "SpotName", "NameProperty"): place = Name(reader); break;
                case ("SoulAssignments", "SoulID", "NameProperty"):
                case ("RabbitAssignments", "MemoID", "NameProperty"): item = Name(reader); break;
                case ("RabbitAssignments", "bFound", "BoolProperty"): found = flags == 16; break;
                default:
                    reader.BaseStream.Position = end;
                    break;
            }
            Check(reader.BaseStream.Position == end);
        }
        if (group is "SoulAssignments" or "RabbitAssignments")
            Locations.Add(new(place, item, group == "RabbitAssignments" ? found ?? false : null));
        if (group == "Search" && fallback is not ("" or "None") && !Locations.Any(s => s.Found.HasValue))
            Locations.Add(new(fallback, "", false));
    }
}
