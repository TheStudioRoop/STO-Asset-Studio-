using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;

namespace STOAzerothStudio;

public readonly record struct MsetVertexColor(
    byte Red,
    byte Green,
    byte Blue,
    byte Alpha)
{
    public bool HasVisibleRgb => Red != 0 || Green != 0 || Blue != 0;
}

public sealed record MsetVertexColorStream(
    IReadOnlyList<MsetVertexColor> Colors)
{
    public int VisibleRgbCount { get; } = Colors.Count(color => color.HasVisibleRgb);
}

public static class MsetVertexColorReader
{
    private const int StreamCount = 12;
    private const int VertexColorStream = 7;
    private const int MaximumReasonableVertexCount = 20_000_000;

    public static MsetVertexColorStream? ReadFirstModel(string filePath)
    {
        if (!File.Exists(filePath))
            throw new FileNotFoundException("The MSET file was not found.", filePath);

        byte[] fileData = File.ReadAllBytes(filePath);
        var reader = new BigEndianReader(fileData);

        reader.Skip(12);
        int definitionCount = reader.ReadInt16();
        if (definitionCount is < 0 or > 10000)
            throw new InvalidDataException("The MSET model-definition count is invalid.");

        ModelOffset? firstModel = null;
        for (int definitionIndex = 0; definitionIndex < definitionCount; definitionIndex++)
        {
            int nameLength = reader.ReadInt16();
            reader.Skip(nameLength);

            int offsetCount = reader.ReadInt16();
            if (offsetCount is < 0 or > 10000)
                throw new InvalidDataException("The MSET model-offset count is invalid.");

            for (int offsetIndex = 0; offsetIndex < offsetCount; offsetIndex++)
            {
                int offset = reader.ReadInt32();
                int length = reader.ReadInt32();
                if (firstModel is null && offset > 0)
                    firstModel = new ModelOffset(offset, length);
            }

            reader.Skip(12);
        }

        if (firstModel is null)
            return null;

        reader.Position = firstModel.Offset;
        reader.Skip(4);
        int vertexCount = reader.ReadInt32();
        reader.Skip(24);

        if (vertexCount is <= 0 or > MaximumReasonableVertexCount)
            throw new InvalidDataException("The MSET vertex count is invalid.");

        DataOffset? colorOffset = null;
        for (int streamIndex = 0; streamIndex < StreamCount; streamIndex++)
        {
            int compressedSize = reader.ReadInt32();
            int storedDecompressedSize = reader.ReadInt32();
            int relativeOffset = reader.ReadInt32();

            if (streamIndex == VertexColorStream && relativeOffset > 0)
            {
                colorOffset = new DataOffset(
                    compressedSize,
                    Math.Abs(storedDecompressedSize),
                    relativeOffset);
            }
        }

        if (colorOffset is null)
            return null;

        int storedSize = colorOffset.CompressedSize > 0
            ? colorOffset.CompressedSize
            : colorOffset.DecompressedSize;
        int absoluteOffset = checked(firstModel.Offset + colorOffset.RelativeOffset);
        byte[] storedData = reader.ReadBytes(absoluteOffset, storedSize);
        byte[] colorData = colorOffset.CompressedSize > 0
            ? Decompress(storedData, colorOffset.DecompressedSize)
            : storedData;

        int requiredBytes = checked(vertexCount * 4);
        if (colorData.Length < requiredBytes)
        {
            throw new InvalidDataException(
                $"The MSET vertex-color stream is incomplete ({colorData.Length:N0} / {requiredBytes:N0} bytes).");
        }

        var colors = new MsetVertexColor[vertexCount];
        for (int vertexIndex = 0; vertexIndex < vertexCount; vertexIndex++)
        {
            int offset = vertexIndex * 4;
            colors[vertexIndex] = new MsetVertexColor(
                colorData[offset],
                colorData[offset + 1],
                colorData[offset + 2],
                colorData[offset + 3]);
        }

        return new MsetVertexColorStream(colors);
    }

    private static byte[] Decompress(byte[] storedData, int expectedSize)
    {
        using var input = new MemoryStream(storedData, writable: false);
        using var zlib = new ZLibStream(input, CompressionMode.Decompress);
        using var output = expectedSize > 0
            ? new MemoryStream(expectedSize)
            : new MemoryStream();

        zlib.CopyTo(output);
        byte[] decompressed = output.ToArray();
        if (expectedSize > 0 && decompressed.Length != expectedSize)
        {
            throw new InvalidDataException(
                $"The MSET vertex-color stream decompressed to an unexpected size ({decompressed.Length:N0} / {expectedSize:N0} bytes).");
        }

        return decompressed;
    }

    private sealed class BigEndianReader
    {
        private readonly byte[] _data;

        public BigEndianReader(byte[] data) => _data = data;

        public int Position { get; set; }

        public short ReadInt16()
        {
            EnsureAvailable(Position, 2);
            short value = BinaryPrimitives.ReadInt16BigEndian(_data.AsSpan(Position, 2));
            Position += 2;
            return value;
        }

        public int ReadInt32()
        {
            EnsureAvailable(Position, 4);
            int value = BinaryPrimitives.ReadInt32BigEndian(_data.AsSpan(Position, 4));
            Position += 4;
            return value;
        }

        public byte[] ReadBytes(int offset, int count)
        {
            EnsureAvailable(offset, count);
            return _data.AsSpan(offset, count).ToArray();
        }

        public void Skip(int count)
        {
            EnsureAvailable(Position, count);
            Position += count;
        }

        private void EnsureAvailable(int offset, int count)
        {
            if (offset < 0 || count < 0 || offset > _data.Length - count)
                throw new EndOfStreamException("The MSET file ended unexpectedly.");
        }
    }

    private sealed record ModelOffset(int Offset, int Length);
    private sealed record DataOffset(
        int CompressedSize,
        int DecompressedSize,
        int RelativeOffset);
}
