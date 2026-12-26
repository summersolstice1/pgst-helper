using System.IO;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using System.Text;

namespace Pgst;

/// <summary>读取 Win64 游戏随程序发布的 UE 类注册信息。只保留需要的类和字段，不持有文件。</summary>
internal sealed class GameMetadata
{
    readonly Dictionary<string, int> classes = [];
    readonly Dictionary<string, Dictionary<string, (int Kind, int Offset)>> fields = [];
    public int DataStart { get; }
    public int DataSize { get; }
    public int ImageSize { get; }
    public int TimeDateStamp { get; }

    public int Class(string name) => classes.GetValueOrDefault(name);

    public int Field(string className, string name, int kind) =>
        fields.TryGetValue(className, out var members) && members.TryGetValue(name, out var field)
        && field.Kind == kind ? field.Offset : 0;

    public GameMetadata(Stream stream, params string[] classNames)
    {
        PEHeaders headers;
        try
        {
            stream.Position = 0;
            using var pe = new PEReader(stream, PEStreamOptions.LeaveOpen);
            headers = pe.PEHeaders;
        }
        catch (BadImageFormatException ex) { throw new IOException("无法识别游戏程序格式。", ex); }
        if (headers.CoffHeader.Machine != Machine.Amd64 || headers.PEHeader is not { Magic: PEMagic.PE32Plus } image)
            throw new IOException("仅支持 Windows x64 游戏程序。");
        ImageSize = image.SizeOfImage;
        TimeDateStamp = headers.CoffHeader.TimeDateStamp;

        SectionHeader Section(string name)
        {
            var matches = headers.SectionHeaders.Where(s => s.Name == name).ToArray();
            if (matches.Length != 1 || matches[0].VirtualAddress <= 0 || matches[0].VirtualSize <= 0 ||
                matches[0].VirtualAddress > ImageSize - matches[0].VirtualSize)
                throw new IOException($"无法确认游戏程序的 {name} 段。");
            return matches[0];
        }

        var text = Section(".text");
        var data = Section(".data");
        var ro = Section(".rdata");
        DataStart = data.VirtualAddress;
        DataSize = data.VirtualSize;
        int size = Math.Min(ro.SizeOfRawData, ro.VirtualSize);
        if (size < 24 || ro.PointerToRawData <= 0 || ro.PointerToRawData > stream.Length - size)
            throw new IOException("游戏程序的只读数据不完整。");
        stream.Position = ro.PointerToRawData;
        var bytes = new byte[size];
        stream.ReadExactly(bytes);
        ulong textBase = image.ImageBase + (uint)text.VirtualAddress;
        ulong dataBase = image.ImageBase + (uint)DataStart;
        ulong roBase = image.ImageBase + (uint)ro.VirtualAddress;
        var wanted = classNames.ToHashSet(StringComparer.Ordinal);
        var registrations = new Dictionary<string, (ulong Factory, int Slot)>();

        // 注册项依次引用构造函数、带前缀的 UTF-16 类名和可写段中的类注册槽。
        for (int p = 0; p <= size - 24; p += 8)
        {
            ulong factory = BitConverter.ToUInt64(bytes, p);
            if (factory - textBase >= (uint)text.VirtualSize) continue;
            ulong nameAt = BitConverter.ToUInt64(bytes, p + 8) - roBase;
            ulong slot = BitConverter.ToUInt64(bytes, p + 16) - dataBase;
            if (nameAt >= (uint)size || nameAt % 2 != 0 || slot >= (uint)DataSize ||
                slot % 8 != 0 || slot + 8 > (uint)DataSize) continue;
            var textName = MemoryMarshal.Cast<byte, char>(bytes.AsSpan((int)nameAt));
            int length = textName.IndexOf('\0');
            if (length is <= 0 or > 1024) continue;
            string name = new(textName[..length]);
            if (wanted.Contains(name) && !registrations.TryAdd(name, (factory, DataStart + (int)slot)))
                registrations[name] = default;
        }

        var byFactory = new Dictionary<ulong, string>();
        foreach (var (name, registration) in registrations)
        {
            if (registration.Slot == 0 || registrations.Values.Count(other =>
                other.Slot == registration.Slot || other.Factory == registration.Factory) != 1) continue;
            classes.Add(name, registration.Slot);
            byFactory.Add(registration.Factory, name);
        }
        // 工厂函数也会出现在其他描述中。仅接受唯一且每项都能完整解析的 FClassParams 属性表。
        for (int p = 0; p <= size - 64; p += 8)
        {
            if (!byFactory.TryGetValue(BitConverter.ToUInt64(bytes, p), out var name)) continue;
            ulong table = BitConverter.ToUInt64(bytes, p + 40) - roBase;
            int count = (BitConverter.ToInt32(bytes, p + 56) >> 15) & 0x7ff;
            if (count == 0 || table >= (uint)size || table % 8 != 0 || table + 8UL * (uint)count > (uint)size) continue;
            var members = ReadFields(bytes, roBase, (int)table, count);
            if (members != null && !fields.TryAdd(name, members)) fields[name] = [];
        }
    }

    static Dictionary<string, (int Kind, int Offset)>? ReadFields(byte[] bytes, ulong roBase, int table, int count)
    {
        var result = new Dictionary<string, (int, int)>();
        var owners = new Dictionary<int, string>();
        for (int i = 0; i < count; i++)
        {
            ulong address = BitConverter.ToUInt64(bytes, table + 8 * i) - roBase;
            if (address > (uint)(bytes.Length - 52) || address % 8 != 0) return null;
            int p = (int)address;
            ulong nameAt = BitConverter.ToUInt64(bytes, p) - roBase;
            if (nameAt >= (uint)bytes.Length) return null;
            int length = bytes.AsSpan((int)nameAt).IndexOf((byte)0);
            if (length is <= 0 or > 1024) return null;
            int offset = BitConverter.ToUInt16(bytes, p + 50);
            int kind = BitConverter.ToInt32(bytes, p + 24);
            // 容器内部描述可能与外层同名，布尔属性在这里存的是位域信息。
            if (offset < 0x28 || kind is 0xc or 0x4c) continue;
            string name = Encoding.ASCII.GetString(bytes, (int)nameAt, length);
            // 同一位置若属于两个属性，不能确定写入会影响谁。
            if (!owners.TryAdd(offset, name))
            {
                result[owners[offset]] = result[name] = default;
                continue;
            }
            int alignment = kind switch { 3 => 4, 0xe or 0x52 or 0x16 => 8, _ => 1 };
            if (offset % alignment != 0 || BitConverter.ToUInt16(bytes, p + 48) != 1 ||
                !result.TryAdd(name, (kind, offset)))
                result[name] = default;
        }
        return result;
    }
}
