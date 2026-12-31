using System.Text;

namespace UltimaAware.Services;

/// <summary>One static (placed) item found at a map coordinate.</summary>
internal sealed record MapStaticTileInfo(int TileId, int X, int Y, int Z, int Hue);

/// <summary>Land and statics for one world coordinate on one facet.</summary>
internal sealed record MapCoordinateInfo(int X, int Y, int LandTileId, int LandZ, IReadOnlyList<MapStaticTileInfo> Statics);

/// <summary>One whole 8x8 map block. A static's X and Y are the tile inside the block, 0 to 7.</summary>
internal sealed record MapBlockData(int BlockX, int BlockY, byte[] Land, IReadOnlyList<MapStaticTileInfo> Statics)
{
    /// <summary>Land tile ID of tile 0 to 63, counted row by row.</summary>
    public ushort LandId(int tile) => BitConverter.ToUInt16(Land, 4 + tile * 3);

    public sbyte LandZ(int tile) => (sbyte)Land[4 + tile * 3 + 2];
}

/// <summary>
/// Reads land and statics at world coordinates from mapN.mul or mapNLegacyMUL.uop (detected
/// from the header) with staticsN.mul and staidxN.mul. Blocks are assumed to be stored in
/// sequential order.
/// </summary>
internal static class MapCoordinateReader
{
    private const int BlockSize = 4 + 64 * 3; // header + 64 tiles of (ushort ID, sbyte Z)
    private const int StaticRecordSize = 7;   // ushort ID, byte X, byte Y, sbyte Z, ushort hue
    private const int IndexRecordSize = 12;
    private const uint UopMagic = 0x0050594D; // "MYP\0"

    /// <summary>Blocks are stored column by column: blockX * heightBlocks + blockY.</summary>
    public static int BlockIndex(string mapFilePath, int facetWidthBlocks, int blockX, int blockY)
        => blockX * ResolveHeightBlocks(mapFilePath, facetWidthBlocks) + blockY;

    /// <summary>Counts the map blocks; throws if the data is not a whole number of blocks.</summary>
    public static long CountBlocks(string mapFilePath)
    {
        bool isUop = IsUopContainer(mapFilePath);
        long bytes = isUop
            ? UopFileReader.ReadEntries(mapFilePath).Sum(e => (long)e.DecompressedLength)
            : new FileInfo(mapFilePath).Length;

        if (bytes <= 0 || bytes % BlockSize != 0)
            throw new InvalidOperationException($"{Path.GetFileName(mapFilePath)} holds {bytes} bytes, which is not a whole number of {BlockSize}-byte map blocks.");

        long blocks = bytes / BlockSize;

        // Measured in vseUOAware on map0-5 LegacyMUL.uop: one padding block more than the flat mul.
        return isUop ? blocks - 1 : blocks;
    }

    /// <summary>Height in blocks; a width that does not divide the block count is an error.</summary>
    public static int ResolveHeightBlocks(string mapFilePath, int facetWidthBlocks)
    {
        if (facetWidthBlocks <= 0)
            throw new InvalidOperationException("Facet width in blocks must be greater than 0.");

        long blocks = CountBlocks(mapFilePath);
        if (blocks % facetWidthBlocks != 0)
        {
            throw new InvalidOperationException(
                $"{Path.GetFileName(mapFilePath)} holds {blocks} blocks, which does not divide evenly by width {facetWidthBlocks} blocks ({facetWidthBlocks * 8} tiles). The width is wrong.");
        }

        return (int)(blocks / facetWidthBlocks);
    }

    public static MapCoordinateInfo GetCoordinate(
        string mapFilePath,
        string staticsMulFilePath,
        string staIdxMulFilePath,
        int facetWidthBlocks,
        int x,
        int y,
        bool includeStatics = true)
        => GetRegion(mapFilePath, staticsMulFilePath, staIdxMulFilePath, facetWidthBlocks, x, y, 1, 1, includeStatics)[0];

    /// <summary>Reads every tile of a rectangle, row by row. The caller limits the area.</summary>
    public static List<MapCoordinateInfo> GetRegion(
        string mapFilePath,
        string staticsMulFilePath,
        string staIdxMulFilePath,
        int facetWidthBlocks,
        int x,
        int y,
        int width,
        int height,
        bool includeStatics = true)
        => EnumerateRegion(mapFilePath, staticsMulFilePath, staIdxMulFilePath, facetWidthBlocks, x, y, width, height, includeStatics).ToList();

    /// <summary>Same as GetRegion, one tile at a time. The arguments are checked at the call.</summary>
    public static IEnumerable<MapCoordinateInfo> EnumerateRegion(
        string mapFilePath,
        string staticsMulFilePath,
        string staIdxMulFilePath,
        int facetWidthBlocks,
        int x,
        int y,
        int width,
        int height,
        bool includeStatics = true)
    {
        if (width < 1 || height < 1)
            throw new ArgumentOutOfRangeException(nameof(width), "Region width and height must be at least 1.");

        int heightBlocks = EnsureInBounds(mapFilePath, facetWidthBlocks, x, y, width, height);
        var entries = IsUopContainer(mapFilePath)
            ? UopFileReader.ReadEntries(mapFilePath).OrderBy(e => e.Offset).ToList()
            : null;

        return ReadTiles(mapFilePath, staticsMulFilePath, staIdxMulFilePath, entries, heightBlocks, x, y, width, height, includeStatics);
    }

    /// <summary>
    /// Reads every block of the facet once, in storage order. For whole-facet work: GetRegion
    /// reads a block's statics again for each of its tiles.
    /// </summary>
    public static IEnumerable<MapBlockData> EnumerateBlocks(
        string mapFilePath,
        string staticsMulFilePath,
        string staIdxMulFilePath,
        int facetWidthBlocks)
    {
        int heightBlocks = ResolveHeightBlocks(mapFilePath, facetWidthBlocks);
        return ReadWholeBlocks(mapFilePath, staticsMulFilePath, staIdxMulFilePath, facetWidthBlocks * heightBlocks, heightBlocks);
    }

    private static IEnumerable<MapBlockData> ReadWholeBlocks(
        string mapFilePath,
        string staticsMulFilePath,
        string staIdxMulFilePath,
        int blockCount,
        int heightBlocks)
    {
        using var idxStream = File.OpenRead(staIdxMulFilePath);
        using var staticsStream = File.OpenRead(staticsMulFilePath);

        int blockIndex = 0;
        foreach (var land in ReadLandBlocks(mapFilePath).Take(blockCount))
        {
            var statics = ReadBlockStatics(idxStream, staticsStream, blockIndex);
            yield return new MapBlockData(blockIndex / heightBlocks, blockIndex % heightBlocks, land, statics);
            blockIndex++;
        }
    }

    /// <summary>Every land block in storage order; one UOP entry is held at a time.</summary>
    private static IEnumerable<byte[]> ReadLandBlocks(string mapFilePath)
    {
        if (!IsUopContainer(mapFilePath))
        {
            using var stream = File.OpenRead(mapFilePath);
            for (long i = stream.Length / BlockSize; i > 0; i--)
            {
                var block = new byte[BlockSize];
                stream.ReadExactly(block);
                yield return block;
            }

            yield break;
        }

        foreach (var entry in UopFileReader.ReadEntries(mapFilePath).OrderBy(e => e.Offset))
        {
            var data = UopFileReader.ReadEntryData(mapFilePath, entry);
            int blocks = (int)(entry.DecompressedLength / BlockSize);
            if (data.Length < (long)blocks * BlockSize)
                throw new InvalidDataException($"UOP entry {entry.Index} in {mapFilePath} is shorter than its header says.");

            for (int i = 0; i < blocks; i++)
                yield return data.AsSpan(i * BlockSize, BlockSize).ToArray();
        }
    }

    private static List<MapStaticTileInfo> ReadBlockStatics(FileStream idxStream, FileStream staticsStream, int blockIndex)
    {
        var results = new List<MapStaticTileInfo>();
        long idxOffset = (long)blockIndex * IndexRecordSize;
        if (idxOffset + IndexRecordSize > idxStream.Length)
            return results;

        var index = new byte[8];
        idxStream.Seek(idxOffset, SeekOrigin.Begin);
        idxStream.ReadExactly(index);
        int offset = BitConverter.ToInt32(index, 0);
        int length = BitConverter.ToInt32(index, 4);

        if (offset < 0 || length <= 0)
            return results;

        if ((long)offset + length > staticsStream.Length)
            throw new InvalidDataException($"Statics block {blockIndex} points past the end of {staticsStream.Name}.");

        var data = new byte[length];
        staticsStream.Seek(offset, SeekOrigin.Begin);
        staticsStream.ReadExactly(data);

        for (int i = 0; i + StaticRecordSize <= length; i += StaticRecordSize)
        {
            int recordX = data[i + 2];
            int recordY = data[i + 3];
            if (recordX < 8 && recordY < 8)
            {
                results.Add(new MapStaticTileInfo(
                    BitConverter.ToUInt16(data, i), recordX, recordY, (sbyte)data[i + 4], BitConverter.ToUInt16(data, i + 5)));
            }
        }

        return results;
    }

    private static IEnumerable<MapCoordinateInfo> ReadTiles(
        string mapFilePath,
        string staticsMulFilePath,
        string staIdxMulFilePath,
        List<UopEntry>? entries,
        int heightBlocks,
        int x,
        int y,
        int width,
        int height,
        bool includeStatics)
    {
        var blockCache = new Dictionary<int, byte[]>();
        // Each UOP entry the region touches is read and decompressed once per call.
        var entryCache = new Dictionary<int, byte[]>();

        using var idxStream = includeStatics ? File.OpenRead(staIdxMulFilePath) : null;
        using var staticsStream = includeStatics ? File.OpenRead(staticsMulFilePath) : null;

        for (int dy = 0; dy < height; dy++)
        {
            for (int dx = 0; dx < width; dx++)
            {
                int worldX = x + dx;
                int worldY = y + dy;
                int blockIndex = worldX / 8 * heightBlocks + worldY / 8;

                if (!blockCache.TryGetValue(blockIndex, out var block))
                {
                    block = entries is null
                        ? ReadFlatBlock(mapFilePath, blockIndex)
                        : ReadUopBlock(mapFilePath, entries, entryCache, blockIndex);
                    blockCache[blockIndex] = block;
                }

                int tileOffset = 4 + (worldY % 8 * 8 + worldX % 8) * 3;
                IReadOnlyList<MapStaticTileInfo> statics = idxStream is not null && staticsStream is not null
                    ? ReadStatics(idxStream, staticsStream, blockIndex, worldX % 8, worldY % 8)
                    : [];

                yield return new MapCoordinateInfo(
                    worldX, worldY, BitConverter.ToUInt16(block, tileOffset), (sbyte)block[tileOffset + 2], statics);
            }
        }
    }

    private static bool IsUopContainer(string mapFilePath)
    {
        using var stream = File.OpenRead(mapFilePath);
        if (stream.Length < 4)
            return false;

        using var reader = new BinaryReader(stream);
        return reader.ReadUInt32() == UopMagic;
    }

    /// <summary>Throws if the rectangle leaves the facet; returns the facet height in blocks.</summary>
    private static int EnsureInBounds(string mapFilePath, int facetWidthBlocks, int x, int y, int width, int height)
    {
        int heightBlocks = ResolveHeightBlocks(mapFilePath, facetWidthBlocks);
        long widthTiles = facetWidthBlocks * 8L;
        long heightTiles = heightBlocks * 8L;

        if (x < 0 || y < 0 || (long)x + width > widthTiles || (long)y + height > heightTiles)
        {
            throw new InvalidOperationException(
                $"Out of range: this map is {facetWidthBlocks} x {heightBlocks} blocks = {widthTiles} x {heightTiles} tiles ({widthTiles} x {heightTiles} px in a paint program, 1 px = 1 tile) (valid X 0-{widthTiles - 1}, Y 0-{heightTiles - 1}); requested X {x}-{(long)x + width - 1}, Y {y}-{(long)y + height - 1}.");
        }

        return heightBlocks;
    }

    private static byte[] ReadFlatBlock(string mapFilePath, int blockIndex)
    {
        long offset = (long)blockIndex * BlockSize;
        using var stream = File.OpenRead(mapFilePath);
        if (offset + BlockSize > stream.Length)
            throw new ArgumentOutOfRangeException(nameof(blockIndex), $"Block index {blockIndex} was not found in {mapFilePath}.");

        stream.Seek(offset, SeekOrigin.Begin);
        var block = new byte[BlockSize];
        stream.ReadExactly(block);
        return block;
    }

    private static byte[] ReadUopBlock(string mapFilePath, List<UopEntry> entries, Dictionary<int, byte[]> entryCache, int blockIndex)
    {
        long blocksSoFar = 0;
        foreach (var entry in entries)
        {
            long blocksInEntry = entry.DecompressedLength / BlockSize;
            if (blockIndex < blocksSoFar + blocksInEntry)
            {
                if (!entryCache.TryGetValue(entry.Index, out var data))
                {
                    data = UopFileReader.ReadEntryData(mapFilePath, entry);
                    entryCache[entry.Index] = data;
                }

                long start = (blockIndex - blocksSoFar) * BlockSize;
                if (start + BlockSize > data.Length)
                    throw new InvalidDataException($"UOP entry {entry.Index} in {mapFilePath} is shorter than its header says.");

                return data.AsSpan((int)start, BlockSize).ToArray();
            }

            blocksSoFar += blocksInEntry;
        }

        throw new ArgumentOutOfRangeException(nameof(blockIndex), $"Block index {blockIndex} was not found in {mapFilePath}.");
    }

    private static List<MapStaticTileInfo> ReadStatics(FileStream idxStream, FileStream staticsStream, int blockIndex, int tileX, int tileY)
    {
        var results = new List<MapStaticTileInfo>();
        long idxOffset = (long)blockIndex * IndexRecordSize;
        if (idxOffset + IndexRecordSize > idxStream.Length)
            return results;

        using var idxReader = new BinaryReader(idxStream, Encoding.UTF8, leaveOpen: true);
        idxStream.Seek(idxOffset, SeekOrigin.Begin);
        int offset = idxReader.ReadInt32();
        int length = idxReader.ReadInt32();

        if (offset < 0 || length <= 0)
            return results;

        if ((long)offset + length > staticsStream.Length)
            throw new InvalidDataException($"Statics block {blockIndex} points past the end of {staticsStream.Name}.");

        using var reader = new BinaryReader(staticsStream, Encoding.UTF8, leaveOpen: true);
        staticsStream.Seek(offset, SeekOrigin.Begin);

        for (int i = 0; i < length / StaticRecordSize; i++)
        {
            int tileId = reader.ReadUInt16();
            int recordX = reader.ReadByte();
            int recordY = reader.ReadByte();
            int z = reader.ReadSByte();
            int hue = reader.ReadUInt16();

            if (recordX == tileX && recordY == tileY)
                results.Add(new MapStaticTileInfo(tileId, recordX, recordY, z, hue));
        }

        return results;
    }
}
