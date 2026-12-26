using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace Pgst;

// 纯数据 PE32+ 样本。文件偏移与 RVA 相同，.text 留空，仅用其中的地址区分类工厂。
internal sealed class MetadataFixture
{
    const long ImageBase = 0x140000000;
    const int Text = 0x1000, Rdata = 0x2000, Data = 0x20000;
    readonly byte[] image = new byte[Data + 0x4000];
    int cursor = Rdata, factory = Text;

    public MemoryStream Stream => new(image, writable: false);

    public MetadataFixture()
    {
        const int pe = 0x80, optional = pe + 24, sections = optional + 0xf0;
        Write(0, (ushort)0x5a4d); // MZ
        Write(0x3c, pe);
        Write(pe, 0x4550); // PE
        Write(pe + 4, (ushort)0x8664); // AMD64
        Write(pe + 6, (ushort)3);
        Write(pe + 20, (ushort)0xf0);
        Write(optional, (ushort)0x20b);
        Write(optional + 20, Text);
        Write(optional + 24, ImageBase);
        Write(optional + 32, 0x1000); // 节对齐
        Write(optional + 36, 0x1000); // 文件对齐
        Write(optional + 56, image.Length);
        Write(optional + 60, 0x1000);
        Write(optional + 68, (ushort)3);
        Write(optional + 108, 16);

        void Section(int header, string name, int start, int size, uint flags)
        {
            Encoding.ASCII.GetBytes(name).CopyTo(image, header);
            Write(header + 8, size);
            Write(header + 12, start);
            Write(header + 16, size);
            Write(header + 20, start);
            Write(header + 36, flags);
        }
        Section(sections, ".text", Text, Rdata - Text, 0x40000020);
        Section(sections + 40, ".rdata", Rdata, Data - Rdata, 0x40000040);
        Section(sections + 80, ".data", Data, 0x4000, 0xc0000040);
    }

    void Write<T>(int at, T value) where T : unmanaged => MemoryMarshal.Write(image.AsSpan(at), in value);

    int Reserve(int size)
    {
        int at = cursor;
        cursor += (size + 7) & ~7;
        if (cursor > Data) throw new InvalidOperationException("测试样本的 .rdata 空间不足");
        return at;
    }

    long Name(string name, Encoding encoding)
    {
        byte[] bytes = encoding.GetBytes(name + "\0");
        int at = Reserve(bytes.Length);
        bytes.CopyTo(image, at);
        return ImageBase + at;
    }

    public void Add(string name, int slot, params (string name, int kind, int offset)[] fields)
    {
        long id = ImageBase + factory;
        factory += 8;
        int registration = Reserve(24);
        Write(registration, id);
        Write(registration + 8, Name(name, Encoding.Unicode));
        Write(registration + 16, ImageBase + slot);

        int parameters = Reserve(64);
        int table = Reserve(fields.Length * 8);
        Write(parameters, id);
        if (fields.Length > 0) Write(parameters + 40, ImageBase + table);
        Write(parameters + 56, ((long)fields.Length << 15) | 2);
        for (int i = 0; i < fields.Length; i++)
        {
            var field = fields[i];
            int descriptor = Reserve(56);
            Write(table + 8 * i, ImageBase + descriptor);
            Write(descriptor, Name(field.name, Encoding.ASCII));
            Write(descriptor + 24, field.kind);
            Write(descriptor + 48, (ushort)1);
            Write(descriptor + 50, (ushort)field.offset);
        }
    }
}
