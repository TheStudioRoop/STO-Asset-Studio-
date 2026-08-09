using System.Buffers.Binary;
using System.IO;
using System.Text;

namespace STOAzerothStudio;

public sealed record MsetModelMaterialSet(
    string ModelName,
    int LodIndex,
    int VertexCount,
    int FaceCount,
    IReadOnlyList<string> TextureFamilies,
    bool HasVertexColors,
    bool HasSecondaryTextureCoordinates,
    bool HasWeightStream,
    bool HasMaterialIdStream,
    IReadOnlyList<MsetStreamDescriptor> Streams)
{
    public bool HasExactSingleFamily => TextureFamilies
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .Take(2)
        .Count() == 1;

    public string AssignmentState => TextureFamilies.Count switch
    {
        0 => "NO FAMILY",
        1 => "EXACT",
        _ when HasMaterialIdStream => "MULTI-ID",
        _ when HasSecondaryTextureCoordinates => "LAYERED",
        _ => "UNRESOLVED"
    };
}

public sealed record MsetStreamDescriptor(
    int Index,
    int CompressedSize,
    int DecodedSize,
    int RelativeOffset)
{
    public int ExpandedSize => Math.Abs(DecodedSize);
    public int StoredSize => CompressedSize > 0 ? CompressedSize : ExpandedSize;
    public bool IsCompressed => CompressedSize > 0;
    public bool IsPresent => ExpandedSize > 0 && RelativeOffset > 0;
}

public sealed record MsetMaterialMetadata(
    IReadOnlyList<MsetModelMaterialSet> Models)
{
    public IReadOnlyList<string> TextureFamilies { get; } = Models
        .SelectMany(model => model.TextureFamilies)
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToArray();
}

public static class MsetMaterialMetadataReader
{
    private const int StreamCount = 12;
    private const int SecondaryTextureCoordinateStream = 6;
    private const int VertexColorStream = 7;
    private const int WeightStream = 8;
    private const int MaterialIdStream = 9;

    public static MsetMaterialMetadata Read(string filePath)
    {
        if (!File.Exists(filePath))
            throw new FileNotFoundException("The MSET file was not found.", filePath);

        byte[] data = File.ReadAllBytes(filePath);
        var reader = new BigEndianReader(data);

        reader.Skip(4);
        reader.Skip(8);
        int definitionCount = reader.ReadInt16();
        if (definitionCount is < 0 or > 10000)
            throw new InvalidDataException("The MSET model-definition count is invalid.");

        var definitions = new List<ModelDefinition>(definitionCount);
        for (int definitionIndex = 0; definitionIndex < definitionCount; definitionIndex++)
        {
            int nameLength = reader.ReadInt16();
            string modelName = reader.ReadAscii(nameLength);
            int offsetCount = reader.ReadInt16();
            if (offsetCount is < 0 or > 10000)
                throw new InvalidDataException("The MSET model-offset count is invalid.");

            var offsets = new List<ModelOffset>(offsetCount);
            for (int offsetIndex = 0; offsetIndex < offsetCount; offsetIndex++)
                offsets.Add(new ModelOffset(reader.ReadInt32(), reader.ReadInt32()));

            reader.Skip(12);
            definitions.Add(new ModelDefinition(modelName, offsets));
        }

        var models = new List<MsetModelMaterialSet>();
        foreach (ModelDefinition definition in definitions)
        {
            int lodIndex = 0;
            foreach (ModelOffset modelOffset in definition.Offsets)
            {
                if (modelOffset.Offset <= 0)
                    continue;

                reader.Position = modelOffset.Offset;
                int dataSize = reader.ReadInt32();
                int vertexCount = reader.ReadInt32();
                int faceCount = reader.ReadInt32();
                int textureCount = reader.ReadInt32();

                if (dataSize < 0 || vertexCount < 0 || faceCount < 0 ||
                    textureCount is < 0 or > 4096)
                {
                    throw new InvalidDataException("An MSET model header contains invalid counts.");
                }

                reader.Skip(16);
                var streamOffsets = new int[StreamCount];
                var streams = new List<MsetStreamDescriptor>(StreamCount);
                for (int streamIndex = 0; streamIndex < StreamCount; streamIndex++)
                {
                    int storedSize = reader.ReadInt32();
                    int codecParameter = reader.ReadInt32();
                    int relativeOffset = reader.ReadInt32();
                    streamOffsets[streamIndex] = relativeOffset;
                    streams.Add(new MsetStreamDescriptor(
                        streamIndex,
                        storedSize,
                        codecParameter,
                        relativeOffset));
                }

                int textureTableOffset = checked(modelOffset.Offset + dataSize);
                IReadOnlyList<string> textureFamilies = ReadTextureFamilies(
                    reader,
                    textureTableOffset,
                    textureCount,
                    modelOffset);

                models.Add(new MsetModelMaterialSet(
                    definition.Name,
                    lodIndex++,
                    vertexCount,
                    faceCount,
                    textureFamilies,
                    streamOffsets[VertexColorStream] > 0,
                    streamOffsets[SecondaryTextureCoordinateStream] > 0,
                    streamOffsets[WeightStream] > 0,
                    streamOffsets[MaterialIdStream] > 0,
                    streams));
            }
        }

        return new MsetMaterialMetadata(models);
    }

    private static IReadOnlyList<string> ReadTextureFamilies(
        BigEndianReader reader,
        int tableOffset,
        int expectedCount,
        ModelOffset modelOffset)
    {
        if (expectedCount == 0)
            return Array.Empty<string>();

        int modelEnd = checked(modelOffset.Offset + modelOffset.Length);
        if (tableOffset < modelOffset.Offset || tableOffset > modelEnd - 2)
            throw new InvalidDataException("The MSET texture-family table offset is invalid.");

        reader.Position = tableOffset;
        int storedCount = reader.ReadInt16();
        if (storedCount != expectedCount)
        {
            throw new InvalidDataException(
                $"The MSET texture-family count does not match its model header ({storedCount} / {expectedCount}).");
        }

        var names = new List<string>(storedCount);
        for (int index = 0; index < storedCount; index++)
        {
            int length = reader.ReadInt16();
            if (length is < 0 or > 4096 || reader.Position > modelEnd - length)
                throw new InvalidDataException("An MSET texture-family name is invalid.");

            string name = reader.ReadAscii(length).TrimEnd('\0');
            if (!string.IsNullOrWhiteSpace(name))
                names.Add(name);
        }

        return names;
    }

    private sealed class BigEndianReader
    {
        private readonly byte[] _data;

        public BigEndianReader(byte[] data) => _data = data;

        public int Position { get; set; }

        public short ReadInt16()
        {
            EnsureAvailable(2);
            short value = BinaryPrimitives.ReadInt16BigEndian(_data.AsSpan(Position, 2));
            Position += 2;
            return value;
        }

        public int ReadInt32()
        {
            EnsureAvailable(4);
            int value = BinaryPrimitives.ReadInt32BigEndian(_data.AsSpan(Position, 4));
            Position += 4;
            return value;
        }

        public string ReadAscii(int length)
        {
            EnsureAvailable(length);
            string value = Encoding.ASCII.GetString(_data, Position, length);
            Position += length;
            return value;
        }

        public void Skip(int count)
        {
            EnsureAvailable(count);
            Position += count;
        }

        private void EnsureAvailable(int count)
        {
            if (Position < 0 || count < 0 || Position > _data.Length - count)
                throw new EndOfStreamException("The MSET file ended unexpectedly.");
        }
    }

    private sealed record ModelDefinition(string Name, IReadOnlyList<ModelOffset> Offsets);
    private sealed record ModelOffset(int Offset, int Length);
}
