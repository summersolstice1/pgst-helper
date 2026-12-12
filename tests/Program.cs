using System.IO;
using System.Text;
using Pgst;

static class Program
{
    static void Expect(bool result, string message)
    {
        if (!result) throw new Exception(message);
        Console.WriteLine("PASS  " + message);
    }

    static void Reject<T>(Action action, string label) where T : Exception
    {
        try { action(); }
        catch (T) { Console.WriteLine("PASS  " + label); return; }
        throw new Exception(label);
    }

    [STAThread]
    static void Main(string[] args)
    {
        if (args is ["--test-scene"]) { LiveTests.Host(); return; }
        DuelTests.Run();
        Console.WriteLine("PASS  7 duel checks");
        var temp = Directory.CreateTempSubdirectory("PgstTests-");
        try
        {
            var path = Path.Combine(temp.FullName, "GameData.sav");
            var live = SaveStore.Local().FilePath;
            var source = args.Length == 0 ? live : args[0];
            File.Copy(source, path);
            var original = File.ReadAllBytes(path);
            bool running = false;
            var store = new SaveStore(path, Path.Combine(temp.FullName, "Backups"), () => running);
            var save = store.Load();
            Console.WriteLine("Installed: " + SaveStore.GameVersion());
            Expect(save["SaveDataVersion"] == 19 && save["Coins"] != null, "GVAS header and fields");
            var change = save.Edits.Where(e => save[e.Key].HasValue)
                .ToDictionary(e => e.Key, e => save[e.Key] == e.Value.Max ? e.Value.Min : e.Value.Max);
            var backup = store.Snapshot(save, "分支一");
            store.Apply(save, change);
            var edited = store.Load();
            Expect(edited["PlayerLevel"] == save["PlayerLevel"] && edited["TotalXP"] == save["TotalXP"],
                "level and experience preserved");
            Expect(edited.Souls.SequenceEqual(save.Souls) && edited.Notes.SequenceEqual(save.Notes)
                && edited.ReadNotes.SequenceEqual(save.ReadNotes) && edited.Keys.SequenceEqual(save.Keys)
                && edited.Drinks.SequenceEqual(save.Drinks), "collection map and arrays preserved");
            Expect(edited.Exploring == save.Exploring && edited.Locations.SequenceEqual(save.Locations),
                "nested assignments preserved");
            Expect(change.All(e => edited[e.Key] == e.Value), $"{change.Count} values roundtrip");
            var reverted = edited.Change(change.ToDictionary(e => e.Key, e => save[e.Key]!.Value));
            Expect(reverted.SequenceEqual(original), "all unrelated bytes preserved");
            Reject<IOException>(() => store.Apply(save, change), "stale save");
            running = true;
            Reject<IOException>(() => store.Restore(edited, backup), "running game");
            running = false;
            store.Restore(edited, backup);
            Expect(File.ReadAllBytes(path).SequenceEqual(original) && Directory.GetFiles(store.Backups).Length == 3,
                "manual snapshot, automatic backups and exact restore");
            File.WriteAllBytes(backup, edited.Bytes);
            Reject<InvalidDataException>(() => store.Restore(save, backup), "tampered backup");
            Reject<ArgumentException>(() => store.Apply(save, new() { ["Coins"] = -1 }), "invalid amount");
            Reject<InvalidDataException>(() => store.Apply(save, new() { ["PlayerLevel"] = 8 }), "read only fields");
            Reject<Exception>(() => new GameSave(original[..^7]), "truncated group");
            var wrong = original.ToArray();
            int pos = Encoding.ASCII.GetString(wrong).IndexOf("SaveDataVersion\0", StringComparison.Ordinal) + 41;
            wrong[pos]++;
            Reject<InvalidDataException>(() => new GameSave(wrong), "unrecognized version");
            WindowTests.Run(store, Environment.GetEnvironmentVariable("PGST_TEST_RENDER"));
            Expect(File.ReadAllBytes(source).SequenceEqual(original), "source untouched");
        }
        finally { temp.Delete(true); }
    }
}
