using System.IO;
using System.Text;
using Pgst;

static partial class Program
{
    // 独立生成带属性标签的最小 GVAS 存档，测试不依赖玩家进度或固定字节偏移。
    static byte[] CheckCompatibility(string directory)
    {
        static byte[] Name(string name) => [.. BitConverter.GetBytes(name.Length + 1), .. Encoding.ASCII.GetBytes(name), 0];

        static byte[] Field(string key, byte[] value, params string[] type)
        {
            using var buffer = new MemoryStream();
            using var writer = new BinaryWriter(buffer);
            writer.Write(Name(key));
            for (int i = 0; i < type.Length; i++)
            {
                writer.Write(Name(type[i]));
                writer.Write(i + 1 < type.Length ? 1 : 0);
            }
            writer.Write(value.Length);
            writer.Write((byte)(type[0] == "BoolProperty" ? 16 : 0));
            writer.Write(value);
            return buffer.ToArray();
        }

        static byte[] Int(string key, int value) => Field(key, BitConverter.GetBytes(value), "IntProperty");
        static byte[] Group(params byte[][] fields) => [.. fields.SelectMany(f => f), .. Name("None")];
        static byte[] Search(params byte[][] fields) => Field("SearchState", Group(fields),
            "StructProperty", "BCS_SearchSaveState", "/Script/Bacchus");
        static byte[] Save(ushort minor, params byte[][] fields) =>
        [
            .. "GVAS"u8, .. BitConverter.GetBytes(3), .. new byte[8],
            5, 0, .. BitConverter.GetBytes(minor), .. new byte[6], .. Name("Test"),
            .. BitConverter.GetBytes(3), .. new byte[4], .. Name("/Script/Bacchus.BCS_SaveGame"), 0,
            .. Group(fields), .. new byte[4]
        ];

        var version = Int("SaveDataVersion", 27);
        var active = Field("bInProgress", [], "BoolProperty");
        var sample = Save(9, Int("LP", 2), Int("RemainingSearchCount", 88),
            Search(active, Int("RemainingSearchCount", 2), Int("Coins", 123), Int("MaxSearchCount", 6)),
            Int("AlcoholMax", 26), Int("Coins", 75), Field("NewFeature", Name("Future"), "StrProperty"),
            Int("PersistentAlcoholMaxBonus", -2), Int("InitialActiveTrickCount", 1),
            Int("TotalXP", 36), Int("PlayerLevel", 3), version);
        var save = new GameSave(sample);
        Expect(save["SaveDataVersion"] == 27 && save.Edits.Count == 6 && save.UnavailableEdits.Count == 0
            && save["Coins"] == 75 && save["RemainingSearchCount"] == 2 && save.Edits["RemainingSearchCount"].Max == 6,
            "upgraded GVAS, shuffled fields and nested paths");
        Reject<ArgumentException>(() => save.Change(new Dictionary<string, int> { ["RemainingSearchCount"] = 7 }),
            "search count exceeds nested limit");

        var changed = new GameSave(Save(8, version, Search(active, Int("Coins", 33), Int("MaxSearchCount", 7)),
            Int("RemainingSearchCount", 6), Int("AlcoholMax", 20), Int("InitialActiveTrickCount", 8),
            Field("LP", BitConverter.GetBytes(2L), "Int64Property")));
        Expect(changed.Edits.Keys.SequenceEqual(["AlcoholMax"]) && changed.UnavailableEdits.Count == 5
            && changed["Coins"] == null && changed["RemainingSearchCount"] == null && changed["LP"] == null,
            "missing, retyped, misplaced and out-of-range fields disabled individually");
        Reject<InvalidDataException>(() => changed.Change(new Dictionary<string, int> { ["LP"] = 2 }), "retyped field");
        Reject<InvalidDataException>(() => new GameSave(Save(8, Int("Coins", 1))), "missing save version");
        Reject<InvalidDataException>(() => new GameSave(Save(8, version, Int("Coins", 1), Int("Coins", 2))),
            "duplicate field");
        Reject<InvalidDataException>(() => new GameSave(Save(8, version, Field("Coins", [1, 0], "IntProperty"))),
            "invalid integer length");
        Reject<InvalidDataException>(() => new GameSave(sample[..^7]), "truncated group");
        Reject<InvalidDataException>(() => new GameSave([.. sample, 1]), "unexpected trailing bytes");

        var path = Path.Combine(directory, "Upgrade.sav");
        var store = new SaveStore(path, Path.Combine(directory, "UpgradeBackups"), () => false);
        File.WriteAllBytes(path, Save(8, Int("SaveDataVersion", 19), Int("Coins", 43)));
        var old = store.Snapshot(store.Load(), "旧版");
        File.WriteAllBytes(path, changed.Bytes);
        Reject<InvalidDataException>(() => store.Restore(changed, old), "cross-version restore");
        var earlierEngine = store.Snapshot(changed, "旧引擎");
        File.WriteAllBytes(path, sample);
        Reject<InvalidDataException>(() => store.Restore(save, earlierEngine), "cross-engine restore");
        Expect(File.ReadAllBytes(path).SequenceEqual(sample) && Directory.GetFiles(store.Backups).Length == 2,
            "incompatible restores leave save and backups untouched");
        return sample;
    }
}
