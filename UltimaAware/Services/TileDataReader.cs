using System.Text;

namespace UltimaAware.Services;

/// <summary>A tile ID and its name from tiledata.mul.</summary>
internal sealed record TileEntry(int TileId, string Name, bool IsStaticItem);

/// <summary>Known tiledata.mul flag bits (classic UO client).</summary>
[Flags]
internal enum TileFlag : ulong
{
    None = 0,
    Background = 0x00000001,
    Weapon = 0x00000002,
    Transparent = 0x00000004,
    Translucent = 0x00000008,
    Wall = 0x00000010,
    Damaging = 0x00000020,
    Impassable = 0x00000040,
    Wet = 0x00000080,
    Unknown1 = 0x00000100,
    Surface = 0x00000200,
    Bridge = 0x00000400,
    Generic = 0x00000800,
    Window = 0x00001000,
    NoShoot = 0x00002000,
    ArticleA = 0x00004000,
    ArticleAn = 0x00008000,
    Internal = 0x00010000,
    Foliage = 0x00020000,
    PartialHue = 0x00040000,
    NoHouse = 0x00080000,
    Map = 0x00100000,
    Container = 0x00200000,
    Wearable = 0x00400000,
    LightSource = 0x00800000,
    Animation = 0x01000000,
    NoDiagonal = 0x02000000,
    Armor = 0x08000000,
    Roof = 0x10000000,
    Door = 0x20000000,
    StairBack = 0x40000000,
    StairRight = 0x80000000,
}

/// <summary>Decoded record for a land tile (0x0000-0x3FFF).</summary>
internal sealed record LandTileDetail(int TileId, string Name, int TextureId, TileFlag Flags, IReadOnlyList<string> FlagNames);

/// <summary>
/// Decoded record for an item/static tile (0x4000+). The attribute bytes vary between
/// client versions, so they stay a raw hex string instead of guessed fields.
/// </summary>
internal sealed record ItemTileDetail(int TileId, string Name, TileFlag Flags, IReadOnlyList<string> FlagNames, string RawAttributesHex);

/// <summary>
/// Reads tiledata.mul in both the old and the new ("High Seas") layout,
/// detected from the file size.
/// </summary>
internal static class TileDataReader
{
    private const int LandGroupCount = 512;
    private const int EntriesPerGroup = 32;
    private const int LandTileCount = LandGroupCount * EntriesPerGroup;
    private const int NameLength = 20;
    private const int GroupHeaderSize = 4;

    // Old format uses 4-byte flags, new format 8-byte flags.
    private const int OldLandEntrySize = 4 + 2 + NameLength;
    private const int NewLandEntrySize = 8 + 2 + NameLength;
    private const int OldStaticEntrySize = 4 + 1 + 1 + 2 + 1 + 2 + 1 + 1 + 2 + 2 + NameLength;
    private const int NewStaticEntrySize = 8 + 1 + 1 + 2 + 1 + 2 + 1 + 1 + 2 + 2 + NameLength;

    /// <summary>Reads all land and static tile names.</summary>
    public static List<TileEntry> ReadAll(string tileDataFilePath)
    {
        bool useNewFormat = DetectNewFormat(new FileInfo(tileDataFilePath).Length);
        int flagsSize = useNewFormat ? 8 : 4;
        int staticEntrySize = useNewFormat ? NewStaticEntrySize : OldStaticEntrySize;

        using var stream = File.OpenRead(tileDataFilePath);
        using var reader = new BinaryReader(stream);
        var results = new List<TileEntry>();

        for (int tileId = 0; tileId < LandTileCount; tileId++)
        {
            if (tileId % EntriesPerGroup == 0)
                stream.Seek(GroupHeaderSize, SeekOrigin.Current);

            // Skip flags and the 2-byte texture ID.
            stream.Seek(flagsSize + 2, SeekOrigin.Current);
            results.Add(new TileEntry(tileId, ReadFixedName(reader), IsStaticItem: false));
        }

        int staticGroupSize = GroupHeaderSize + EntriesPerGroup * staticEntrySize;
        long staticCount = (stream.Length - stream.Position) / staticGroupSize * EntriesPerGroup;
        for (int i = 0; i < staticCount; i++)
        {
            if (i % EntriesPerGroup == 0)
                stream.Seek(GroupHeaderSize, SeekOrigin.Current);

            // The name is the last field of a static entry.
            stream.Seek(staticEntrySize - NameLength, SeekOrigin.Current);
            results.Add(new TileEntry(LandTileCount + i, ReadFixedName(reader), IsStaticItem: true));
        }

        return results;
    }

    /// <summary>Finds tiles whose name contains the text, ignoring case.</summary>
    public static List<TileEntry> FindByName(string tileDataFilePath, string searchText)
    {
        return ReadAll(tileDataFilePath)
            .FindAll(e => e.Name.Contains(searchText, StringComparison.OrdinalIgnoreCase));
    }

    public static LandTileDetail GetLandDetail(string tileDataFilePath, int tileId)
    {
        if (tileId < 0 || tileId >= LandTileCount)
            throw new ArgumentOutOfRangeException(nameof(tileId), $"Land tile ID must be between 0 and {LandTileCount - 1}.");

        bool useNewFormat = DetectNewFormat(new FileInfo(tileDataFilePath).Length);
        int landEntrySize = useNewFormat ? NewLandEntrySize : OldLandEntrySize;
        long entryOffset = (long)(tileId / EntriesPerGroup) * (GroupHeaderSize + EntriesPerGroup * landEntrySize)
            + GroupHeaderSize
            + (long)(tileId % EntriesPerGroup) * landEntrySize;

        using var stream = File.OpenRead(tileDataFilePath);
        using var reader = new BinaryReader(stream);
        stream.Seek(entryOffset, SeekOrigin.Begin);

        var flags = (TileFlag)(useNewFormat ? reader.ReadUInt64() : reader.ReadUInt32());
        int textureId = reader.ReadInt16();
        var name = ReadFixedName(reader);

        return new LandTileDetail(tileId, name, textureId, flags, DescribeFlags(flags));
    }

    public static ItemTileDetail GetItemDetail(string tileDataFilePath, int tileId)
    {
        if (tileId < LandTileCount)
            throw new ArgumentOutOfRangeException(nameof(tileId), "Item/static tile IDs start at 0x4000 (16384).");

        long fileLength = new FileInfo(tileDataFilePath).Length;
        bool useNewFormat = DetectNewFormat(fileLength);
        int flagsSize = useNewFormat ? 8 : 4;
        int staticEntrySize = useNewFormat ? NewStaticEntrySize : OldStaticEntrySize;

        long landSectionSize = LandSectionSize(useNewFormat ? NewLandEntrySize : OldLandEntrySize);
        int staticIndex = tileId - LandTileCount;
        long entryOffset = landSectionSize
            + (long)(staticIndex / EntriesPerGroup) * (GroupHeaderSize + EntriesPerGroup * staticEntrySize)
            + GroupHeaderSize
            + (long)(staticIndex % EntriesPerGroup) * staticEntrySize;

        if (entryOffset + staticEntrySize > fileLength)
            throw new ArgumentOutOfRangeException(nameof(tileId), $"Item tile ID 0x{tileId:X4} is beyond the end of tiledata.mul.");

        using var stream = File.OpenRead(tileDataFilePath);
        using var reader = new BinaryReader(stream);
        stream.Seek(entryOffset, SeekOrigin.Begin);

        var flags = (TileFlag)(useNewFormat ? reader.ReadUInt64() : reader.ReadUInt32());
        var attributes = reader.ReadBytes(staticEntrySize - flagsSize - NameLength);
        var name = ReadFixedName(reader);

        return new ItemTileDetail(tileId, name, flags, DescribeFlags(flags), Convert.ToHexString(attributes));
    }

    private static string[] DescribeFlags(TileFlag flags)
    {
        return Enum.GetValues<TileFlag>()
            .Where(f => f != TileFlag.None && flags.HasFlag(f))
            .Select(f => f.ToString())
            .ToArray();
    }

    private static long LandSectionSize(int landEntrySize) =>
        LandGroupCount * (long)(GroupHeaderSize + EntriesPerGroup * landEntrySize);

    // Prefers the new format unless only the old layout divides the file evenly.
    private static bool DetectNewFormat(long fileLength)
    {
        long oldRemaining = fileLength - LandSectionSize(OldLandEntrySize);
        long newRemaining = fileLength - LandSectionSize(NewLandEntrySize);

        bool oldFits = oldRemaining > 0 && oldRemaining % (GroupHeaderSize + EntriesPerGroup * OldStaticEntrySize) == 0;
        bool newFits = newRemaining > 0 && newRemaining % (GroupHeaderSize + EntriesPerGroup * NewStaticEntrySize) == 0;

        return newFits || !oldFits;
    }

    private static string ReadFixedName(BinaryReader reader)
    {
        var bytes = reader.ReadBytes(NameLength);
        int nullIndex = Array.IndexOf(bytes, (byte)0);
        return Encoding.ASCII.GetString(bytes, 0, nullIndex >= 0 ? nullIndex : bytes.Length);
    }
}
