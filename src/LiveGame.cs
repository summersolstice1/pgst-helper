using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;

namespace Pgst;

internal enum Stat { Coins, Self, Lives, Fam, Searches, Limit, Hand }

internal readonly record struct Reading(long Owner, int Value, int Min, int Max, int Threshold = 0);
internal readonly record struct Cups(int Left, int Center, int Right);

/// <summary>只支持本机核对过的 Win64 Shipping 构建。所有引用随场景重新获取。</summary>
internal sealed class LiveGame(Process process, SafeProcessHandle handle, long image) : IDisposable
{
    const string SupportedHash = "AAE6CB98BA6A8CC109CA9708174995A997B34C9E2D7AD2C29D2068F2975AE1B7";
    public int Pid => process.Id;
    public bool Exited => process.HasExited;
    public int Level { get; private set; }
    public int XP { get; private set; }
    public int Turn { get; private set; }
    public Cups? Board { get; private set; }

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern SafeProcessHandle OpenProcess(int access, bool inherit, int id);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool ReadProcessMemory(SafeProcessHandle process, long address, [Out] byte[] bytes, nint size, out nint read);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool WriteProcessMemory(SafeProcessHandle process, long address, ref int value, nint size, out nint written);

    public static LiveGame Connect()
    {
        string exe = SaveStore.GameExecutable() ?? throw new IOException("未找到 Steam 安装目录。");
        var candidates = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe));
        if (candidates.Length != 1)
        {
            foreach (var item in candidates) item.Dispose();
            throw new IOException("请只运行一个游戏实例并进入游戏。");
        }
        var game = candidates[0];
        try
        {
            var module = game.MainModule;
            if (module == null || !string.Equals(module.FileName, exe, StringComparison.OrdinalIgnoreCase))
                throw new IOException("运行路径与 Steam 安装不一致。");
            using var stream = File.OpenRead(exe);
            if (Convert.ToHexString(SHA256.HashData(stream)) != SupportedHash)
                throw new IOException("游戏文件版本不匹配，实时功能仅适配 1.0.1.3088 原版。");
            long address = module.BaseAddress.ToInt64();
            var memory = OpenProcess(0x10 | 0x20 | 0x08, false, game.Id);
            if (memory.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error());
            return new LiveGame(game, memory, address);
        }
        catch { game.Dispose(); throw; }
    }

    public void Dispose()
    {
        handle.Dispose();
        process.Dispose();
    }

    byte[] Read(long address, int size)
    {
        var data = new byte[size];
        if (!ReadProcessMemory(handle, address, data, size, out var n) || n != size)
            throw new IOException("游戏对象已失效，请等场景加载完成后重新连接。");
        return data;
    }

    long Ptr(long address) => BitConverter.ToInt64(Read(address, 8));
    int Number(long address) => BitConverter.ToInt32(Read(address, 4));

    // UE 5.8 的子系统表存储 UClass、实例及哈希索引，每项 24 字节。
    byte[] Subsystems(long map)
    {
        var header = Read(map, 16);
        int count = BitConverter.ToInt32(header, 8);
        if (count == 0) return [];
        if (count < 0 || count > 1024 || count > BitConverter.ToInt32(header, 12))
            throw new IOException("无法确认子系统表，已停止实时操作。");
        return Read(BitConverter.ToInt64(header), count * 24);
    }

    bool Matches(long obj, long expectedClass, int table)
    {
        if (obj == 0 || expectedClass == 0) return false;
        var header = Read(obj, 24);
        // 排除模板、默认对象和正在销毁的对象。
        return BitConverter.ToInt64(header) == image + table &&
               (BitConverter.ToInt32(header, 8) & 0x18030) == 0 &&
               BitConverter.ToInt64(header, 16) == expectedClass;
    }

    long Find(byte[] map, int type, int table)
    {
        long cls = Ptr(image + type);
        if (cls == 0) return 0;
        for (int i = 0; i < map.Length; i += 24)
        {
            if (BitConverter.ToInt64(map, i) != cls) continue;
            long obj = BitConverter.ToInt64(map, i + 8);
            if (Matches(obj, cls, table)) return obj;
        }
        return 0;
    }

    long Drinker(long actor, int actorTable)
    {
        if (actor == 0 || Ptr(actor) != image + actorTable) return 0;
        long status = Ptr(actor + 0x340);
        return Matches(status, Ptr(image + 0x8afe7b8), 0x78c1638) ? status : 0;
    }

    // 桌面和杯子可能是原生类的蓝图子类，检查继承链后才读取它们的只读属性。
    bool IsInstance(long obj, long type)
    {
        if (obj == 0 || type == 0) return false;
        var header = Read(obj, 24);
        long actual = BitConverter.ToInt64(header, 16);
        if (actual == 0 || (BitConverter.ToInt32(header, 8) & 0x18030) != 0) return false;
        if (actual == type) return true;
        int depth = Number(type + 0x38);
        return depth >= 0 && depth <= Number(actual + 0x38) &&
               Ptr(Ptr(actual + 0x30) + 8L * depth) == type + 0x30;
    }

    Cups? ReadBoard(long battle)
    {
        long board = Ptr(battle + 0x2a8);
        if (!IsInstance(board, Ptr(image + 0x8afc518))) return null;
        var glasses = Read(board + 0x310, 16);
        if (BitConverter.ToInt32(glasses, 8) != 3 || BitConverter.ToInt32(glasses, 12) < 3) return null;
        long root = Ptr(board + 0x1b8);
        if (root == 0) return null;
        double center = BitConverter.ToDouble(Read(root + 0x210, 8));
        long glassType = Ptr(image + 0x8b004c0), drinkType = Ptr(image + 0x8afedd0);
        var items = Read(BitConverter.ToInt64(glasses), 24);
        Span<int> values = stackalloc int[3];
        int seen = 0;
        for (int i = 0; i < 3; i++)
        {
            long glass = BitConverter.ToInt64(items, 8 * i);
            if (!IsInstance(glass, glassType)) return null;
            long location = Ptr(glass + 0x1b8), drink = Ptr(glass + 0x2e0);
            if (location == 0 || !IsInstance(drink, drinkType)) return null;
            // GetGlassLeft/Center/Right 按相对桌面中心的 X 坐标判断，不能采用数组下标。
            double x = BitConverter.ToDouble(Read(location + 0x210, 8)) - center;
            if (!double.IsFinite(x)) return null;
            int slot = x < -0.0001f ? 0 : x > 0.0001f ? 2 : 1;
            if ((seen & (1 << slot)) != 0) return null;
            seen |= 1 << slot;
            int degree = Number(drink + 0x4c);
            if (degree is < -9999 or > 9999) return null;
            values[slot] = degree;
        }
        return new(values[0], values[1], values[2]);
    }

    static int Offset(Stat stat) => stat switch
    {
        Stat.Coins => 0x238,
        Stat.Lives => 0x244,
        Stat.Hand => 0x278,
        Stat.Searches => 0x78,
        Stat.Limit => 0x12c,
        Stat.Self or Stat.Fam => 0x124,
        _ => throw new ArgumentOutOfRangeException(nameof(stat))
    };

    public Dictionary<Stat, Reading> Poll()
    {
        Dictionary<Stat, Reading> current = [];
        Level = XP = Turn = 0;
        Board = null;
        long engine = Ptr(image + 0x89a3348);
        if (engine == 0) return current;
        long viewport = Ptr(engine + 0xd78);
        if (viewport == 0) return current;
        long world = Ptr(viewport + 0x78);
        long instance = Ptr(viewport + 0x80);
        if (world == 0 || instance == 0 || Ptr(world + 0x228) != instance) return current;

        void Add(Stat stat, long owner, int min, int max)
        {
            int value = Number(owner + Offset(stat));
            if (value >= min && value <= max) current[stat] = new(owner, value, min, max);
        }

        var progress = Find(Subsystems(instance + 0x108), 0x8b003d0, 0x790c350);
        if (progress != 0)
        {
            Level = Number(progress + 0x24c);
            XP = Number(progress + 0x250);
            int lives = Number(progress + 0x248);
            int hand = Number(progress + 0x234);
            if (Level > 0 && XP >= 0 && hand is > 0 and <= 99)
            {
                Add(Stat.Coins, progress, 0, 999999);
                if (lives is > 0 and <= 99) Add(Stat.Lives, progress, 0, lives);
                Add(Stat.Hand, progress, 0, Math.Min(hand, 2));
            }
        }
        var scene = Subsystems(world + 0x9f0);
        long search = Find(scene, 0x8b00460, 0x790d370);
        if (search != 0 && Ptr(search + 0x60) != 0)
        {
            int max = Number(search + 0x74);
            if (max is > 0 and <= 999) Add(Stat.Searches, search, 0, max);
        }
        long battle = Find(scene, 0x8afffc8, 0x790c608);
        if (battle == 0) return current;
        long player = Drinker(Ptr(battle + 0xb0), 0x78c29c0);
        long fam = Drinker(Ptr(battle + 0xb8), 0x78c1cc8);
        if (player == 0 || fam == 0 || player == fam) return current;
        int limit = Number(player + 0x12c);
        int famLimit = Number(fam + 0x12c);
        if (limit is > 0 and <= 999 && famLimit is > 0 and <= 999)
        {
            // 出局线是结算条件，独立于助手的写入范围。双方越线后的读数仍需保留。
            int self = Number(player + 0x124), opponent = Number(fam + 0x124);
            if (self is < 0 or > 9999 || opponent is < 0 or > 9999) return current;
            current[Stat.Self] = new(player, self, 0, limit - 1, limit);
            current[Stat.Fam] = new(fam, opponent, 0, 9999, famLimit);
            if (self < limit) Add(Stat.Limit, player, self + 1, 999);
            Turn = Number(battle + 0x37c);
            try { Board = ReadBoard(battle); }
            catch (IOException) { Board = null; } // 换杯过程中桌面可短暂失效，不中断角色读数。
        }
        return current;
    }

    public bool Change(Stat stat, long owner, int target)
    {
        if (!Poll().TryGetValue(stat, out var now) || owner != now.Owner)
            throw new IOException("场景或角色已切换，未写入。");
        if (target < now.Min || target > now.Max)
            throw new ArgumentException($"当前可用范围为 {now.Min} 至 {now.Max}。");
        if (target == now.Value) return false;
        long address = owner + Offset(stat);
        if (!WriteProcessMemory(handle, address, ref target, 4, out var n) || n != 4 || Number(address) != target)
            throw new IOException("实时写入未通过回读校验，可能已被游戏重算。");
        return true;
    }
}
