using System.Buffers.Binary;
using System.Text;

namespace EVIX;

internal static class AssemblyMetadata
{
    private const int FileLimit =
        64 * 1024 * 1024;

    private static readonly UTF8Encoding Utf8 =
        new(false, true);

    internal sealed record Identity(
        string Name,
        Version Version,
        string Culture,
        uint Flags,
        string Key);

    internal sealed record Result(
        Identity Assembly,
        Identity[] References);

    private sealed class Reader
    {
        private readonly byte[] data;

        private int strings;
        private int stringsSize;

        private int blobs;
        private int blobsSize;

        private int stringIndex;
        private int guidIndex;
        private int blobIndex;

        private readonly uint[] rows = new uint[64];

        private readonly int[] offsets = new int[64];

        private readonly int[] widths = new int[64];

        private static void Require(
            bool condition,
            string message)
        {
            if (!condition)
                throw new InvalidDataException(
                    "EV.MDR: " + message);
        }

        public Reader(byte[] data)
        {
            this.data = data;
        }

        private void Bounds(int p, int n)
        {
            Require(
                p >= 0 &&
                n >= 0 &&
                (long)p + n <= data.Length,
                "Invalid file bounds.");
        }

        private void Region(
            int p, int n,
            int start, int size)
        {
            Bounds(p, n);

            Require(
                p >= start &&
                (long)p + n <= (long)start + size,
                "Invalid metadata region.");
        }

        private ushort U16(int p)
        {
            Bounds(p, 2);

            return BinaryPrimitives
                .ReadUInt16LittleEndian(
                    data.AsSpan(p, 2));
        }

        private uint U32(int p)
        {
            Bounds(p, 4);

            return BinaryPrimitives
                .ReadUInt32LittleEndian(
                    data.AsSpan(p, 4));
        }

        private ulong U64(int p)
        {
            Bounds(p, 8);

            return BinaryPrimitives
                .ReadUInt64LittleEndian(
                    data.AsSpan(p, 8));
        }

        private int I32(uint value)
        {
            Require(
                value <= int.MaxValue,
                "Integer overflow.");

            return (int)value;
        }

        private int Align4(int value)
        {
            return checked((value + 3) & ~3);
        }

        private int Rva(
            uint rva,
            uint length,
            int sections,
            int count)
        {
            for (int i = 0; i < count; i++)
            {
                int p = checked(sections + i * 40);

                uint address = U32(p + 12);
                uint rawSize = U32(p + 16);
                uint rawStart = U32(p + 20);

                if (rva < address)
                    continue;

                ulong delta = (ulong)rva - address;

                if (delta + length > rawSize)
                    continue;

                ulong offset = rawStart + delta;

                Require(
                    offset + length <=
                        (ulong)data.Length,
                    "Invalid PE section bounds.");

                return checked((int)offset);
            }

            throw new InvalidDataException(
                "EV.MDR: Unmapped RVA.");
        }

        private (int Offset, int Size) Metadata()
        {
            Require(
                U16(0) == 0x5a4d,
                "Missing MZ signature.");

            int pe = I32(U32(0x3c));

            Require(
                U32(pe) == 0x00004550,
                "Missing PE signature.");

            int count = U16(pe + 6);
            int optionalSize = U16(pe + 20);

            Require(
                count > 0 && count <= 96,
                "Invalid section count.");

            int optional = checked(pe + 24);

            Bounds(optional, optionalSize);

            ushort magic = U16(optional);

            Require(
                magic is 0x10b or 0x20b,
                "Unsupported PE format.");

            int directoryOffset =
                magic == 0x10b ? 96 : 112;

            Require(
                optionalSize >= directoryOffset + 120,
                "Missing CLI directory.");

            Require(
                U32(optional + directoryOffset - 4)
                    >= 15,
                "CLI directory not declared.");

            int cliDirectory =
                checked(optional +
                    directoryOffset + 14 * 8);

            uint cliRva = U32(cliDirectory);
            uint cliSize = U32(cliDirectory + 4);

            Require(
                cliRva != 0 && cliSize >= 72,
                "Not a managed PE assembly.");

            int sections =
                checked(optional + optionalSize);

            Bounds(sections, count * 40);

            int cli = Rva(
                cliRva, cliSize,
                sections, count);

            Require(
                U32(cli) >= 72,
                "Invalid CLI header.");

            uint metadataRva = U32(cli + 8);
            uint metadataSize = U32(cli + 12);

            Require(
                metadataSize >= 20,
                "Invalid metadata size.");

            int metadata = Rva(
                metadataRva,
                metadataSize,
                sections, count);

            return (
                metadata,
                I32(metadataSize));
        }

        private string StringAt(uint index)
        {
            if (index == 0)
                return "";

            Require(
                index < stringsSize,
                "Invalid string index.");

            int p = checked(strings + I32(index));

            int end = p;
            int limit = strings + stringsSize;

            while (end < limit &&
                   data[end] != 0)
            {
                end++;

                Require(
                    end - p <= 65536,
                    "Metadata string limit.");
            }

            Require(
                end < limit,
                "Unterminated metadata string.");

            return Utf8.GetString(
                data, p, end - p);
        }

        private string BlobAt(uint index)
        {
            if (index == 0)
                return "";

            Require(
                index < blobsSize,
                "Invalid blob index.");

            int p = checked(blobs + I32(index));

            Region(p, 1, blobs, blobsSize);

            byte first = data[p++];

            int size;

            if ((first & 0x80) == 0)
            {
                size = first;
            }
            else if ((first & 0xc0) == 0x80)
            {
                Region(p, 1, blobs, blobsSize);

                size =
                    ((first & 0x3f) << 8) |
                    data[p++];
            }
            else if ((first & 0xe0) == 0xc0)
            {
                Region(p, 3, blobs, blobsSize);

                size =
                    ((first & 0x1f) << 24) |
                    (data[p] << 16) |
                    (data[p + 1] << 8) |
                    data[p + 2];

                p += 3;
            }
            else
            {
                throw new InvalidDataException(
                    "EV.MDR: Invalid blob length.");
            }

            Require(
                size <= 65536,
                "Metadata blob limit.");

            Region(p, size, blobs, blobsSize);

            return Convert.ToHexString(
                data.AsSpan(p, size))
                .ToLowerInvariant();
        }

        private uint Index(ref int p, int size)
        {
            uint result =
                size == 2 ? U16(p) : U32(p);

            p += size;

            return result;
        }

        private int Table(int id)
        {
            return rows[id] < 65536 ? 2 : 4;
        }

        private int Coded(int bits, params int[] ids)
        {
            uint largest = 0;

            foreach (int id in ids)
                largest = Math.Max(
                    largest, rows[id]);

            return largest < (1u << (16 - bits))
                ? 2 : 4;
        }

        private int RowWidth(int id)
        {
            int s = stringIndex;
            int g = guidIndex;
            int b = blobIndex;

            int typeDefOrRef =
                Coded(2, 2, 1, 27);

            int methodDefOrRef =
                Coded(1, 6, 10);

            return id switch
            {
                0 => 2 + s + 3 * g,

                1 => Coded(2, 0, 26, 35, 1)
                    + 2 * s,

                2 => 4 + 2 * s + typeDefOrRef
                    + Table(4) + Table(6),

                3 => Table(4),

                4 => 2 + s + b,

                5 => Table(6),

                6 => 8 + s + b + Table(8),

                7 => Table(8),

                8 => 4 + s,

                9 => Table(2) + typeDefOrRef,

                10 => Coded(3, 2, 1, 26, 6, 27)
                    + s + b,

                11 => 2 + Coded(2, 4, 8, 23)
                    + b,

                12 => Coded(
                        5,
                        6, 4, 1, 2, 8, 9,
                        10, 0, 14, 23, 20, 17,
                        26, 27, 32, 35, 38, 39,
                        40, 42, 44, 43)
                    + Coded(3, 6, 10) + b,

                13 => Coded(1, 4, 8) + b,

                14 => 2 + Coded(2, 2, 6, 32)
                    + b,

                15 => 6 + Table(2),

                16 => 4 + Table(4),

                17 => b,

                18 => Table(2) + Table(20),

                19 => Table(20),

                20 => 2 + s + typeDefOrRef,

                21 => Table(2) + Table(23),

                22 => Table(23),

                23 => 2 + s + b,

                24 => 2 + Table(6)
                    + Coded(1, 20, 23),

                25 => Table(2)
                    + 2 * methodDefOrRef,

                26 => s,

                27 => b,

                28 => 2 + Coded(1, 4, 6)
                    + s + Table(26),

                29 => 4 + Table(4),

                30 => 8,

                31 => 4,

                32 => 16 + b + 2 * s,

                33 => 4,

                34 => 12,

                35 => 12 + 2 * b + 2 * s,

                _ => throw new InvalidDataException(
                    "EV.MDR: Unsupported table.")
            };
        }

        private (int Start, int Size)
            ReadStreams(int root, int size)
        {
            Require(
                U32(root) == 0x424a5342,
                "Missing BSJB signature.");

            int versionSize = I32(U32(root + 12));

            int p = checked(
                root + 16 + Align4(versionSize));

            Region(p, 4, root, size);

            int count = U16(p + 2);

            p += 4;

            Require(
                count > 0 && count <= 32,
                "Invalid stream count.");

            int tableStart = 0;
            int tableSize = 0;

            var names =
                new HashSet<string>(
                    StringComparer.Ordinal);

            for (int i = 0; i < count; i++)
            {
                Region(p, 9, root, size);

                int offset = I32(U32(p));
                int length = I32(U32(p + 4));

                int nameStart = p + 8;
                int end = nameStart;

                while (true)
                {
                    Region(end, 1, root, size);

                    if (data[end] == 0)
                        break;

                    end++;

                    Require(
                        end - nameStart < 32,
                        "Stream name limit.");
                }

                string name = Utf8.GetString(
                    data, nameStart,
                    end - nameStart);

                Require(
                    names.Add(name),
                    "Duplicate metadata stream.");

                p = checked(nameStart +
                    Align4(end - nameStart + 1));

                Region(p, 0, root, size);

                int start = checked(root + offset);

                Region(start, length, root, size);

                switch (name)
                {
                    case "#Strings":
                        strings = start;
                        stringsSize = length;
                        break;

                    case "#Blob":
                        blobs = start;
                        blobsSize = length;
                        break;

                    case "#~":
                    case "#-":
                        Require(
                            tableStart == 0,
                            "Multiple table streams.");

                        tableStart = start;
                        tableSize = length;
                        break;
                }
            }

            Require(
                stringsSize > 0 &&
                blobsSize > 0 &&
                tableSize >= 24,
                "Required metadata streams missing.");

            return (tableStart, tableSize);
        }

        private void ReadTables(
            int start, int size)
        {
            Region(start, 24, start, size);

            byte heaps = data[start + 6];

            stringIndex =
                (heaps & 1) != 0 ? 4 : 2;

            guidIndex =
                (heaps & 2) != 0 ? 4 : 2;

            blobIndex =
                (heaps & 4) != 0 ? 4 : 2;

            ulong valid = U64(start + 8);

            int p = start + 24;

            for (int id = 0; id < 64; id++)
            {
                if ((valid & (1UL << id)) == 0)
                    continue;

                Region(p, 4, start, size);

                rows[id] = U32(p);

                p += 4;
            }

            // ExtraData flag in the tables header.
            if ((heaps & 0x40) != 0)
            {
                Region(p, 4, start, size);

                p += 4;
            }

            Require(
                rows[32] == 1,
                "Expected one Assembly row.");

            Require(
                rows[35] <= 4096,
                "AssemblyRef row limit.");

            // Only tables through AssemblyRef
            // are needed by this reader.
            for (int id = 0; id <= 35; id++)
            {
                offsets[id] = p;

                if (rows[id] == 0)
                    continue;

                int width = RowWidth(id);

                widths[id] = width;

                int length = checked(
                    width * I32(rows[id]));

                Region(
                    p, length, start, size);

                p += length;
            }
        }

        private Identity ReadIdentity(
            int p,
            bool reference)
        {
            if (!reference)
                p += 4;

            Version version = new(
                U16(p),
                U16(p + 2),
                U16(p + 4),
                U16(p + 6));

            p += 8;

            uint flags = U32(p);

            p += 4;

            string key = BlobAt(
                Index(ref p, blobIndex));

            string name = StringAt(
                Index(ref p, stringIndex));

            string culture = StringAt(
                Index(ref p, stringIndex));

            Require(
                name.Length != 0,
                "Empty assembly name.");

            return new Identity(
                name,
                version,
                culture,
                flags,
                key);
        }

        public Result Read()
        {
            var metadata = Metadata();

            var tables = ReadStreams(
                metadata.Offset,
                metadata.Size);

            ReadTables(
                tables.Start,
                tables.Size);

            Identity assembly =
                ReadIdentity(offsets[32], false);

            Identity[] references =
                new Identity[I32(rows[35])];

            for (int i = 0;
                 i < references.Length; i++)
            {
                int p = checked(
                    offsets[35] +
                    i * widths[35]);

                references[i] =
                    ReadIdentity(p, true);
            }

            return new Result(
                assembly, references);
        }
    }

    internal static Result Read(string file)
    {
        using FileStream stream = new(
            file,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read);

        if (stream.Length < 64 ||
            stream.Length > FileLimit)
        {
            throw new InvalidDataException(
                "EV.MDR: Invalid assembly size.");
        }

        byte[] data =
            new byte[checked((int)stream.Length)];

        stream.ReadExactly(data);

        return new Reader(data).Read();
    }

    internal static int Describe(
        string file,
        TextWriter output)
    {
        Result result = Read(file);

        void Print(string kind, Identity identity)
        {
            output.WriteLine(
                $"{kind}={identity.Name} " +
                $"VERSION={identity.Version} " +
                $"CULTURE={identity.Culture} " +
                $"FLAGS=0x{identity.Flags:x8} " +
                $"KEY={identity.Key}");
        }

        Print("ASSEMBLY", result.Assembly);

        foreach (Identity reference
                 in result.References)
        {
            Print("REFERENCE", reference);
        }

        output.WriteLine(
            $"ASSEMBLY_REFERENCES=" +
            result.References.Length);

        output.WriteLine(
            "EV_MDR_INSPECTION=PASS");

        return 0;
    }
}
