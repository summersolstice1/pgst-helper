using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Pgst;

internal enum Stat { Coins, Self, Lives, Fam, Searches, Limit, Hand }

internal readonly record struct Reading(long Owner, int Value, int Min, int Max, int Threshold = 0);
internal readonly record struct Cups(int Left, int Center, int Right);

internal sealed class LiveGame(Process process, SafeProcessHandle handle, long image, GameLayout layout,
                               bool readOnly = false) : IDisposable
{
    public int Pid => process.Id;
    public bool Exited => process.HasExited;
    public int Level { get; private set; }
    public int XP { get; private set; }
    public int Turn { get; private set; }
    public Cups? Board { get; private set; }
    public bool SupportsDuel => layout.SupportsDuel;
    public string Compatibility => readOnly ? "只读" : $"识别 {layout.SupportedCount}/7 项";
    public bool CanWrite(Stat stat) => !readOnly && layout.Offset(stat) != 0;
    long engineSlot;

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern SafeProcessHandle OpenProcess(int access, bool inherit, int id);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool ReadProcessMemory(SafeProcessHandle process, long address, [Out] byte[] bytes, nint size, out nint read);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool WriteProcessMemory(SafeProcessHandle process, long address, ref int value, nint size, out nint written);

    public static LiveGame Connect(bool readOnly = false)
    {
        string exe = SaveStore.GameExecutable() ?? throw new IOException("未找到 Steam 安装目录。");
        var candidates = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe));
        if (candidates.Length != 1)
        {
            foreach (var item in candidates) item.Dispose();
            throw new IOException("请只运行一个游戏实例并进入游戏。");
        }
        var game = candidates[0];
        SafeProcessHandle? memory = null;
        try
        {
            var module = game.MainModule;
            if (module == null || !string.Equals(module.FileName, exe, StringComparison.OrdinalIgnoreCase))
                throw new IOException("运行路径与 Steam 安装不一致。");
            using var stream = File.OpenRead(exe);
            var layout = new GameLayout(stream);
            memory = OpenProcess(0x10, false, game.Id);
            if (memory.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error());
            long image = module.BaseAddress.ToInt64();
            var session = new LiveGame(game, memory, image, layout, readOnly);
            if (module.ModuleMemorySize != layout.Metadata.ImageSize ||
                session.Number(image + session.Number(image + 0x3c) + 8) != layout.Metadata.TimeDateStamp)
                throw new IOException("游戏程序与运行中的版本不同，请重启游戏后连接。");
            session.Poll();
            return session;
        }
        catch { memory?.Dispose(); game.Dispose(); throw; }
    }

    public void Dispose()
    {
        handle.Dispose();
        process.Dispose();
    }

    bool TryRead(long address, byte[] data) =>
        ReadProcessMemory(handle, address, data, data.Length, out var n) && n == data.Length;

    byte[] Read(long address, int size)
    {
        var data = new byte[size];
        if (!TryRead(address, data))
            throw new IOException("游戏对象已失效，请等场景加载完成后重新连接。");
        return data;
    }

    long Ptr(long address) => BitConverter.ToInt64(Read(address, 8));
    int Number(long address) => BitConverter.ToInt32(Read(address, 4));
    long Class(string name)
    {
        int slot = layout.Metadata.Class(name);
        return slot == 0 ? 0 : Ptr(image + slot);
    }

    // UObject 的虚表必须属于游戏，排除模板、默认对象和正在销毁的实例。
    bool Active(byte[] header) =>
        (ulong)(BitConverter.ToInt64(header) - image) < (uint)layout.Metadata.ImageSize &&
        (BitConverter.ToInt32(header, 8) & 0x18030) == 0;

    // 只有游戏模块的静态数据参与查找。多个全局变量可以引用同一个引擎实例。
    long FindEngine()
    {
        long type = Class(GameLayout.Engine);
        if (type == 0) throw new IOException("游戏引擎尚未初始化。");
        var m = layout.Metadata;
        var data = Read(image + m.DataStart, m.DataSize);
        var seen = new HashSet<long>();
        var header = new byte[24];
        long found = 0, slot = 0;
        for (int i = 0; i <= data.Length - 8; i += 8)
        {
            long obj = BitConverter.ToInt64(data, i);
            if (obj is < 0x10000 or >= 0x800000000000 || (obj & 7) != 0 ||
                (ulong)(obj - image) < (uint)m.ImageSize || !seen.Add(obj)) continue;
            if (!TryRead(obj, header) || BitConverter.ToInt64(header, 16) != type || !Active(header)) continue;
            if (found != 0) throw new IOException("发现多个引擎实例，已停止实时连接。");
            found = obj;
            slot = image + m.DataStart + i;
        }
        if (found == 0) throw new IOException("未找到可确认的游戏引擎实例，请在游戏加载后重试。");
        return slot;
    }

    bool IsInstance(long obj, string name)
    {
        if (obj == 0) return false;
        long type = Class(name);
        if (type == 0) return false;
        var header = Read(obj, 24);
        long actual = BitConverter.ToInt64(header, 16);
        if (actual == 0 || !Active(header)) return false;
        if (actual == type) return true;
        // 蓝图派生类须能回溯到注册的基类。
        int depth = Number(type + 0x38);
        if (depth is < 0 or >= 128 || depth > Number(actual + 0x38)) return false;
        long chain = Ptr(actual + 0x30);
        return chain != 0 && Ptr(chain + 8L * depth) == type + 0x30;
    }

    // 子系统集合本身没有反射属性。在当前实例或世界中核对表结构、类、对象和 Outer。
    // 同一类型有多个有效对象时不采用任何一个，切场景后重新识别。
    Dictionary<long, long> Subsystems(long owner, int length, params long[] types)
    {
        var result = new Dictionary<long, long>();
        var source = Read(owner, length);
        var header = new byte[40];
        for (int at = 0x28; at <= length - 16; at += 8)
        {
            int count = BitConverter.ToInt32(source, at + 8);
            int capacity = BitConverter.ToInt32(source, at + 12);
            if (count is <= 0 or > 1024 || count > capacity || capacity > 4096) continue;
            long entries = BitConverter.ToInt64(source, at);
            if (entries < 0x10000 || (entries & 7) != 0) continue;
            var map = new byte[count * 24];
            if (!TryRead(entries, map)) continue;
            for (int i = 0; i < map.Length; i += 24)
            {
                long cls = BitConverter.ToInt64(map, i);
                if (cls == 0 || !types.Contains(cls)) continue;
                long obj = BitConverter.ToInt64(map, i + 8);
                if (obj == 0 || !TryRead(obj, header) || !Active(header) ||
                    BitConverter.ToInt64(header, 16) != cls || BitConverter.ToInt64(header, 32) != owner) continue;
                if (!result.TryAdd(cls, obj) && result[cls] != obj) result[cls] = 0;
            }
        }
        return result;
    }

    long Drinker(long actor, string actorType)
    {
        if (!IsInstance(actor, actorType)) return 0;
        long status = Ptr(actor + layout.DrinkerStatus);
        return IsInstance(status, GameLayout.Status) && Ptr(status + 0x20) == actor ? status : 0;
    }

    Cups? ReadBoard(long battle)
    {
        long board = Ptr(battle + layout.Table), holder = Ptr(battle + layout.GlassHolder);
        if (!IsInstance(board, GameLayout.Board) || !IsInstance(holder, GameLayout.Holder)) return null;
        var glasses = Read(holder + layout.Glasses, 16);
        if (BitConverter.ToInt32(glasses, 8) != 3 || BitConverter.ToInt32(glasses, 12) < 3) return null;
        long root = Ptr(board + layout.Root);
        if (!IsInstance(root, GameLayout.Scene)) return null;
        // 只比较同一坐标系下的相对 X，杯子直接挂在桌面根组件上时以原点为中心。
        long parent = Ptr(root + layout.Parent), socket = Ptr(root + layout.Socket);
        double center = BitConverter.ToDouble(Read(root + layout.Location, 8));
        var items = Read(BitConverter.ToInt64(glasses), 24);
        Span<int> values = stackalloc int[3];
        int seen = 0;
        for (int i = 0; i < 3; i++)
        {
            long glass = BitConverter.ToInt64(items, 8 * i);
            if (!IsInstance(glass, GameLayout.Glass)) return null;
            long location = Ptr(glass + layout.Root), drink = Ptr(glass + layout.DrinkData);
            if (!IsInstance(location, GameLayout.Scene) || !IsInstance(drink, GameLayout.Drink)) return null;
            long glassParent = Ptr(location + layout.Parent), glassSocket = Ptr(location + layout.Socket);
            double x = BitConverter.ToDouble(Read(location + layout.Location, 8));
            if (glassParent == parent && glassSocket == socket) x -= center;
            else if (glassParent != root || glassSocket != 0) return null;
            if (!double.IsFinite(x)) return null;
            int slot = x < -0.0001f ? 0 : x > 0.0001f ? 2 : 1;
            if ((seen & (1 << slot)) != 0) return null;
            seen |= 1 << slot;
            int degree = Number(drink + layout.Alcohol);
            if (degree is < -9999 or > 9999) return null;
            values[slot] = degree;
        }
        return new(values[0], values[1], values[2]);
    }

    public Dictionary<Stat, Reading> Poll()
    {
        Dictionary<Stat, Reading> current = [];
        Level = XP = Turn = 0;
        Board = null;
        if (engineSlot == 0) engineSlot = FindEngine();
        long engine = Ptr(engineSlot);
        if (!IsInstance(engine, GameLayout.Engine))
        {
            engineSlot = 0;
            return current;
        }
        long viewport = Ptr(engine + layout.ViewportOffset);
        if (!IsInstance(viewport, GameLayout.Viewport)) return current;
        long world = Ptr(viewport + layout.WorldOffset);
        long instance = Ptr(viewport + layout.InstanceOffset);
        if (!IsInstance(world, GameLayout.World) || !IsInstance(instance, GameLayout.Instance) ||
            Ptr(world + layout.OwningInstance) != instance) return current;

        void Add(Stat stat, long owner, int min, int max)
        {
            int offset = layout.Offset(stat);
            if (offset == 0) return;
            int value = Number(owner + offset);
            if (value >= min && value <= max) current[stat] = new(owner, value, min, max);
        }

        long progressClass = Class(GameLayout.Progress);
        if (progressClass != 0 && layout.Level != 0 && layout.XP != 0)
        {
            long progress = Subsystems(instance, 0x200, progressClass).GetValueOrDefault(progressClass);
            if (progress != 0)
            {
                Level = Number(progress + layout.Level);
                XP = Number(progress + layout.XP);
                if (Level > 0 && XP >= 0)
                {
                    Add(Stat.Coins, progress, 0, 999999);
                    int lives = layout.MaxLives == 0 ? 0 : Number(progress + layout.MaxLives);
                    int hand = layout.MaxHand == 0 ? 0 : Number(progress + layout.MaxHand);
                    if (lives is > 0 and <= 99) Add(Stat.Lives, progress, 0, lives);
                    if (hand is > 0 and <= 99) Add(Stat.Hand, progress, 0, Math.Min(hand, 2));
                }
            }
        }
        long searchClass = Class(GameLayout.Search), battleClass = Class(GameLayout.Battle);
        var scene = Subsystems(world, 0xc00, searchClass, battleClass);
        long search = scene.GetValueOrDefault(searchClass);
        if (layout.Offset(Stat.Searches) != 0 && search != 0 && Ptr(search + layout.SearchPlayer) != 0)
        {
            int max = Number(search + layout.MaxSearches);
            if (max is > 0 and <= 999) Add(Stat.Searches, search, 0, max);
        }
        long battle = scene.GetValueOrDefault(battleClass);
        if (!SupportsDuel || battle == 0) return current;
        long player = Drinker(Ptr(battle + layout.SelfActor), GameLayout.Player);
        long fam = Drinker(Ptr(battle + layout.FamActor), GameLayout.Bartender);
        if (player == 0 || fam == 0 || player == fam) return current;
        int limit = Number(player + layout.Offset(Stat.Limit));
        int famLimit = Number(fam + layout.Offset(Stat.Limit));
        if (limit is > 0 and <= 999 && famLimit is > 0 and <= 999)
        {
            // 出局线与写入范围独立，双方越线后的读数仍需保留。
            int self = Number(player + layout.Offset(Stat.Self));
            int opponent = Number(fam + layout.Offset(Stat.Fam));
            if (self is < 0 or > 9999 || opponent is < 0 or > 9999) return current;
            current[Stat.Self] = new(player, self, 0, limit - 1, limit);
            current[Stat.Fam] = new(fam, opponent, 0, 9999, famLimit);
            if (self < limit) Add(Stat.Limit, player, self + 1, 999);
            Turn = Number(battle + layout.Turn);
            if (layout.SupportsCups)
            {
                try { Board = ReadBoard(battle); }
                catch (IOException) { Board = null; } // 换杯过程中桌面可短暂失效。
            }
        }
        return current;
    }

    public bool Change(Stat stat, long owner, int target)
    {
        if (!CanWrite(stat)) throw new ArgumentException("当前项目未确认可写。");
        if (!Poll().TryGetValue(stat, out var now) || owner != now.Owner || Exited)
            throw new IOException("场景或角色已切换，未写入。");
        if (target < now.Min || target > now.Max)
            throw new ArgumentException($"当前可用范围为 {now.Min} 至 {now.Max}。");
        if (target == now.Value) return false;
        // 连接、识别和轮询均为只读。只有用户发起修改或维持锁定时申请写权限。
        using var writer = OpenProcess(0x20 | 0x08, false, Pid);
        if (writer.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error());
        long address = owner + layout.Offset(stat);
        if (!WriteProcessMemory(writer, address, ref target, 4, out var n) || n != 4 || Number(address) != target)
            throw new IOException("实时写入未通过回读校验，可能已被游戏重算。");
        return true;
    }
}
