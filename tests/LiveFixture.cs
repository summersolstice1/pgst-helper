using System.Runtime.InteropServices;
using static Pgst.GameLayout;

namespace Pgst;

static partial class LiveTests
{
    public static MetadataFixture Metadata(bool moved, bool partial = false) => Metadata(moved, partial, new());

    static MetadataFixture Metadata(bool moved, bool partial, Dictionary<string, int> slots)
    {
        var sample = new MetadataFixture();
        const int integer = 3, reference = 0x52;
        void Add(string type, params (string name, int kind, int offset)[] fields)
        {
            int slot = (moved ? 0x22000 : 0x20100) + 8 * slots.Count;
            slots.Add(type, slot);
            if (partial && type == Battle) fields = fields.Where(f => f.name != "CurrentTurn").ToArray();
            if (moved) fields = fields.Select(f => (f.name, f.kind, f.offset + 0x40)).ToArray();
            sample.Add(type, slot, fields);
        }

        Add("UEngine", ("GameViewport", reference, 0xd78));
        Add(Engine);
        Add(Viewport, ("World", reference, 0x78), ("GameInstance", reference, 0x80));
        Add(World, ("OwningGameInstance", reference, 0x228));
        Add(Instance);
        Add(Progress, ("BaseHandLimit", integer, 0x234), ("CurrentCoins", partial ? 10 : integer, 0x238),
            ("CurrentLP", integer, 0x244), ("CurrentMaxLP", integer, 0x248), ("CurrentPlayerLevel", integer, 0x24c),
            ("CurrentTotalXP", integer, 0x250), ("InitialActiveTrickCount", integer, 0x278));
        Add(Search, ("SearchModePlayer", 0xe, 0x60), ("MaxSearchCount", integer, 0x74),
            ("CurrentCanSearchCount", integer, 0x78));
        Add(Battle, ("Player", reference, 0xb0), ("Bartender", reference, 0xb8),
            ("Board", reference, 0x2a8), ("GlassPlacementHandler", reference, 0x1e8), ("CurrentTurn", integer, 0x37c));
        Add("ABCS_Drinker", ("DrinkerStatus", reference, 0x340));
        Add(Player);
        Add(Bartender);
        Add(Status, ("AlcoholCurrent", integer, 0x124), ("AlcoholMax", integer, 0x12c));
        Add(Board);
        Add(Holder, ("GlassesOnBoard", 0x16, 0x310));
        Add(Glass, ("DrinkData", reference, 0x2e0));
        Add(Drink, ("Alcohol", integer, 0x4c));
        Add("AActor", ("RootComponent", reference, 0x1b8));
        Add(Scene, ("AttachParent", reference, 0xd0), ("AttachSocketName", 0x14, 0xd8), ("RelativeLocation", 0x19, 0x148));
        return sample;
    }

    // 独立的测试子进程，按样本约定直接布置内存，不调用待测的布局解析器。
    public static void Host(bool moved)
    {
        var slots = new Dictionary<string, int>();
        byte[] bytes = Metadata(moved, false, slots).Stream.ToArray();
        nint image = Marshal.AllocHGlobal(bytes.Length);
        Marshal.Copy(bytes, 0, image, bytes.Length);
        nint arena = Marshal.AllocHGlobal(0x20000);
        Marshal.Copy(new byte[0x20000], 0, arena, 0x20000);
        var classes = new Dictionary<string, int>();
        foreach (var (name, slot) in slots)
        {
            int cls = 0x18000 + classes.Count * 0x100;
            classes.Add(name, cls);
            Marshal.WriteIntPtr(image, slot, arena + cls);
            Marshal.WriteIntPtr(arena, cls, image + 0x1000);
        }

        void Pointer(int at, int dest) => Marshal.WriteIntPtr(arena, at, arena + dest);
        void Number(int at, int value) => Marshal.WriteInt32(arena, at, value);
        void Obj(int at, string type, int outer)
        {
            Marshal.WriteIntPtr(arena, at, image + 0x1000);
            Pointer(at + 16, classes[type]);
            Pointer(at + 0x20, outer);
        }
        void Map(int at, int table, params int[] objects)
        {
            Pointer(at, table);
            Number(at + 8, objects.Length);
            Number(at + 12, objects.Length);
            for (int i = 0; i < objects.Length; i++)
            {
                Marshal.WriteIntPtr(arena, table + 24 * i, Marshal.ReadIntPtr(arena, objects[i] + 16));
                Pointer(table + 24 * i + 8, objects[i]);
            }
        }

        const int engine = 0, viewport = 0x1000, world = 0x2000, instance = 0x3000,
            progress = 0x5000, search = 0x7000, battle = 0x8000, player = 0x9000, bartender = 0xa000,
            self = 0xb000, fam = 0xc000, board = 0xe000, holder = 0x12000, duplicate = 0x13000;
        int shift = moved ? 0x40 : 0;
        int progressMap = instance + (moved ? 0x168 : 0x108);
        int sceneMap = world + (moved ? 0xa80 : 0x9f0);
        int engineSlot = moved ? 0x23f80 : 0x20200;
        Marshal.WriteIntPtr(image, engineSlot, arena + engine);
        Marshal.WriteIntPtr(image, engineSlot + 8, arena + engine);
        Obj(engine, Engine, engine);
        Obj(viewport, Viewport, engine);
        Obj(world, World, engine);
        Obj(instance, Instance, engine);
        Pointer(engine + shift + 0xd78, viewport);
        Pointer(viewport + shift + 0x78, world);
        Pointer(viewport + shift + 0x80, instance);
        Pointer(world + shift + 0x228, instance);

        void ProgressObject(int obj)
        {
            Obj(obj, Progress, instance);
            Number(obj + shift + 0x234, 5);
            Number(obj + shift + 0x238, 123);
            Number(obj + shift + 0x244, 1);
            Number(obj + shift + 0x248, 3);
            Number(obj + shift + 0x24c, 10);
            Number(obj + shift + 0x250, 500);
            Number(obj + shift + 0x278, 1);
        }
        ProgressObject(progress);
        Map(progressMap, 0x4000, progress);
        Obj(search, Search, world);
        Obj(battle, Battle, world);
        Map(sceneMap, 0x6000, search, battle);
        Pointer(search + shift + 0x60, player);
        Number(search + shift + 0x74, 4);
        Number(search + shift + 0x78, 2);
        Pointer(battle + shift + 0xb0, player);
        Pointer(battle + shift + 0xb8, bartender);
        Obj(player, Player, world);
        Obj(bartender, Bartender, world);
        Pointer(player + shift + 0x340, self);
        Pointer(bartender + shift + 0x340, fam);
        Obj(self, Status, player);
        Obj(fam, Status, bartender);
        Number(self + shift + 0x124, 8);
        Number(self + shift + 0x12c, 20);
        Number(fam + shift + 0x124, 12);
        Number(fam + shift + 0x12c, 40);
        Number(battle + shift + 0x37c, 1);

        // 桌面为派生类。玻璃杯数组由独立的摆放对象持有，顺序为右、左、中。
        Obj(board, Board, world);
        Pointer(board + 16, 0xd300);
        Number(classes[Board] + 0x38, 1);
        Number(0xd338, 2);
        Pointer(0xd330, 0xd400);
        Pointer(0xd408, classes[Board] + 0x30);
        Obj(0xe400, Scene, board);
        Pointer(board + shift + 0x1b8, 0xe400);
        Marshal.Copy(new double[] {100}, 0, arena + shift + 0xe548, 1);
        Obj(holder, Holder, world);
        Pointer(battle + shift + 0x1e8, holder);
        int glasses = holder + shift + 0x310;
        Pointer(glasses, 0xe800);
        Number(glasses + 8, 3);
        Number(glasses + 12, 4);
        double[] positions = [120, 80, 100];
        int[] degrees = [9, -3, 5];
        for (int i = 0; i < 3; i++)
        {
            int glass = 0xf000 + 0x1000 * i;
            Pointer(0xe800 + 8 * i, glass);
            Obj(glass, Glass, world);
            Obj(glass + 0x400, Scene, glass);
            Obj(glass + 0x800, Drink, glass);
            Pointer(glass + shift + 0x1b8, glass + 0x400);
            Marshal.Copy(positions, i, arena + glass + shift + 0x548, 1);
            Pointer(glass + shift + 0x2e0, glass + 0x800);
            Number(glass + shift + 0x84c, degrees[i]);
        }

        Console.WriteLine(image);
        while (Console.ReadLine() is string command)
        {
            switch (command)
            {
                case "spend":
                    Number(progress + shift + 0x238, 50); Number(self + shift + 0x124, 7);
                    Number(progress + shift + 0x244, 1); Number(search + shift + 0x78, 1);
                    break;
                case "scene": Marshal.WriteIntPtr(arena, battle + shift + 0xb8, 0); break;
                case "battle": Pointer(battle + shift + 0xb8, bartender); break;
                case "swap": Pointer(player + shift + 0x340, fam); Pointer(bartender + shift + 0x340, self); break;
                case "owners": Pointer(player + shift + 0x340, self); Pointer(bartender + shift + 0x340, fam); break;
                case "rebind": Marshal.WriteIntPtr(image, engineSlot, 0); break;
                case "reset": Number(fam + shift + 0x124, 10); Number(self + shift + 0x12c, 20); break;
                case "turn": Number(battle + shift + 0x37c, 2); break;
                case "glasses": Pointer(battle + shift + 0x2a8, board); break;
                case "missing": Number(glasses + 8, 2); break;
                case "different-parent": Pointer(0xf4d0 + shift, 0x3000); break;
                case "overlap":
                    Number(glasses + 8, 3);
                    Marshal.WriteIntPtr(arena, 0xf4d0 + shift, 0);
                    Marshal.Copy(new double[] {100}, 0, arena + shift + 0xf548, 1);
                    break;
                case "wrong-type":
                    Map(progressMap, 0x4000, progress);
                    Number(progress + 8, 0x10);
                    break;
                case "ambiguity":
                    Number(progress + 8, 0);
                    ProgressObject(duplicate);
                    Map(progressMap, 0x4000, progress, duplicate);
                    break;
                case "exit": return;
            }
            Console.WriteLine("ok");
        }
    }
}
