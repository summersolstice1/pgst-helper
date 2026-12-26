using System.IO;
using Pgst;

static partial class Program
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
        if (args is ["--test-scene", var mode]) { LiveTests.Host(mode == "moved"); return; }
        if (args is ["--inspect", var exe])
        {
            using var stream = File.OpenRead(exe);
            var layout = new GameLayout(stream);
            Console.WriteLine($"Installed: {System.Diagnostics.FileVersionInfo.GetVersionInfo(exe).FileVersion}");
            foreach (var stat in Enum.GetValues<Stat>())
                Expect(layout.Offset(stat) > 0, $"registered {stat} field");
            Expect(layout.SupportsCups, "board, glass placement, glass and drink fields");
            return;
        }
        LiveTests.CheckMetadata();
        DuelTests.Run();
        Console.WriteLine("PASS  7 duel checks");
        var temp = Directory.CreateTempSubdirectory("PgstTests-");
        try
        {
            var fixture = CheckCompatibility(temp.FullName);
            var store = CheckSave(temp.FullName, fixture);
            var source = args.Length > 0 ? File.ReadAllBytes(args[0]) : null;
            if (source != null)
                store = CheckSave(Directory.CreateDirectory(Path.Combine(temp.FullName, "Sample")).FullName, source);
            WindowTests.Run(store, Environment.GetEnvironmentVariable("PGST_TEST_RENDER"));
            if (source != null) Expect(File.ReadAllBytes(args[0]).SequenceEqual(source), "source untouched");
        }
        finally { temp.Delete(true); }
    }

    static SaveStore CheckSave(string directory, byte[] original)
    {
        var path = Path.Combine(directory, "GameData.sav");
        File.WriteAllBytes(path, original);
        bool running = false;
        var store = new SaveStore(path, Path.Combine(directory, "Backups"), () => running);
        var save = store.Load();
        Expect(save["SaveDataVersion"] is > 0, $"GVAS header, save version {save["SaveDataVersion"]}");
        Reject<InvalidDataException>(() => store.Apply(save, new() { ["PlayerLevel"] = 8 }), "read only fields");
        if (save.Edits.Count == 0) return store;
        var change = save.Edits.ToDictionary(e => e.Key, e => save[e.Key] == e.Value.Max ? e.Value.Min : e.Value.Max);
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
        var (key, rule) = save.Edits.First();
        Reject<ArgumentException>(() => store.Apply(save, new() { [key] = rule.Min - 1 }), "invalid amount");
        return store;
    }
}
