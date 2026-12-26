using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using Microsoft.Win32;

namespace Pgst;

public sealed class SaveStore(string file, string backups, Func<bool> running)
{
    const string Title = "PUKEY_GODDESS_SHOT_TRICK";
    public string FilePath => file;
    public string Backups => backups;
    public static SaveStore Local() => new(
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "LocalLow",
                     "AllianceArts", Title, "GameData.sav"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PgstHelper", "Backups"),
        IsRunning);

    public static string? GameVersion() =>
        GameExecutable() is string exe ? FileVersionInfo.GetVersionInfo(exe).FileVersion : null;

    internal static string? GameExecutable()
    {
        string steam = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string
                       ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam");
        var roots = new List<string> {steam};
        string libraries = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
        if (File.Exists(libraries))
        {
            foreach (var line in File.ReadLines(libraries))
            {
                var parts = line.Split('"');
                if (parts.Length >= 5 && parts[1] == "path") roots.Add(parts[3].Replace(@"\\", @"\"));
            }
        }
        foreach (string root in roots)
        {
            string exe = Path.Combine(root, "steamapps", "common", Title, Title, "Binaries", "Win64",
                                      Title + "-Win64-Shipping.exe");
            if (File.Exists(exe)) return Path.GetFullPath(exe);
        }
        return null;
    }

    public static bool IsRunning()
    {
        foreach (var name in new[] { Title, Title + "-Win64-Shipping" })
        {
            var processes = Process.GetProcessesByName(name);
            foreach (var process in processes) process.Dispose();
            if (processes.Length != 0) return true;
        }
        return false;
    }

    public GameSave Load() => new(File.ReadAllBytes(file));

    void CheckCurrent(GameSave current)
    {
        if (running()) throw new IOException("游戏仍在运行。请退出游戏，等待 Steam 同步完成后再操作。");
        if (!File.ReadAllBytes(file).SequenceEqual(current.Bytes))
            throw new IOException("磁盘存档已改变，可能刚完成云同步。请重新读取后核对。");
    }

    public string Snapshot(GameSave current, string label)
    {
        CheckCurrent(current);
        label = label.Trim();
        if (label.Length is 0 or > 32 || label.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new ArgumentException("请填写 1 至 32 字的有效快照名称。");
        Directory.CreateDirectory(backups);
        string hash = Convert.ToHexString(SHA256.HashData(current.Bytes));
        string path = Path.Combine(backups, $"{DateTime.Now:yyyyMMdd-HHmmss-fff}  {label}  {hash}.sav");
        using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
        {
            output.Write(current.Bytes);
            output.Flush(true);
        }
        if (!File.ReadAllBytes(path).SequenceEqual(current.Bytes))
            throw new IOException("备份校验失败，已取消操作。");
        return path;
    }

    public void Restore(GameSave current, string path)
    {
        var bytes = File.ReadAllBytes(path);
        if (!path.EndsWith("  " + Convert.ToHexString(SHA256.HashData(bytes)) + ".sav", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("备份内容或文件名有变动，无法通过校验。");
        Replace(current, bytes, "恢复前");
    }

    public void Apply(GameSave current, Dictionary<string, int> changes)
        => Replace(current, current.Change(changes), "修改前");

    void Replace(GameSave current, byte[] bytes, string reason)
    {
        var next = new GameSave(bytes);
        if (next["SaveDataVersion"] != current["SaveDataVersion"] || next.EngineMinor != current.EngineMinor)
            throw new InvalidDataException("存档版本或引擎版本不同，已阻止跨版本覆盖。");
        if (bytes.SequenceEqual(current.Bytes)) throw new ArgumentException("内容与当前存档相同。");
        Snapshot(current, reason);
        string temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temp, bytes);
            CheckCurrent(current);
            File.Replace(temp, file, null);
            if (!File.ReadAllBytes(file).SequenceEqual(bytes))
                throw new IOException("写入后校验失败，请检查 Steam 同步和自动备份。");
        }
        finally { File.Delete(temp); }
    }
}
