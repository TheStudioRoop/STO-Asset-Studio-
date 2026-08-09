using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Buffers.Binary;
using System.Text;

namespace STOAzerothStudio;

public sealed class MsetParseResult
{
    public required string FilePath { get; init; }
    public required string AssetName { get; init; }
    public required IReadOnlyList<MsetFileReference> References { get; init; }
    public required MsetMaterialMetadata MaterialMetadata { get; init; }

    public IReadOnlyList<string> MaterialFamilies => MaterialMetadata.TextureFamilies;

    public string? Geo2Reference =>
        References.FirstOrDefault(r =>
            r.Path.EndsWith(".Geo2", StringComparison.OrdinalIgnoreCase))?.Path;

    public string? LodInfoReference =>
        References.FirstOrDefault(r =>
            r.Path.EndsWith(".Lodinfo", StringComparison.OrdinalIgnoreCase))?.Path;
}

public sealed record MsetFileReference(
    string Path,
    uint StoredValue,
    string? ResolvedPath);

public static class MsetParser
{
    private static readonly byte[] Files1Marker = Encoding.ASCII.GetBytes("Files1");

    public static MsetParseResult Parse(string filePath, string assetRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(assetRoot);

        if (!File.Exists(filePath))
            throw new FileNotFoundException("The MSET file was not found.", filePath);

        byte[] data = File.ReadAllBytes(filePath);

        if (data.Length < 32)
            throw new InvalidDataException("The MSET file is too small.");

        string assetName = ReadAssetName(data);
        int markerOffset = FindSequence(data, Files1Marker);

        if (markerOffset < 2)
            throw new InvalidDataException("The Files1 section was not found.");

        int cursor = markerOffset + Files1Marker.Length;

        EnsureAvailable(data, cursor, 8);

        uint sectionSize = BinaryPrimitives.ReadUInt32LittleEndian(
            data.AsSpan(cursor, 4));
        cursor += 4;

        uint referenceCount = BinaryPrimitives.ReadUInt32LittleEndian(
            data.AsSpan(cursor, 4));
        cursor += 4;

        if (referenceCount > 10000)
            throw new InvalidDataException(
                $"The reference count is unreasonable: {referenceCount}.");

        var references = new List<MsetFileReference>((int)referenceCount);

        for (int index = 0; index < referenceCount; index++)
        {
            int recordOffset = cursor;
            EnsureAvailable(data, cursor, 2);

            ushort stringLength = BinaryPrimitives.ReadUInt16LittleEndian(
                data.AsSpan(cursor, 2));
            cursor += 2;

            EnsureAvailable(data, cursor, stringLength);

            string reference = Encoding.UTF8
                .GetString(data, cursor, stringLength)
                .TrimEnd('\0');

            cursor += stringLength;

            // The stored length excludes the null terminator. Cryptic pads the
            // complete record payload (two-byte length + text + terminator) to
            // four bytes. This is record-relative; the Files1 block itself is
            // not guaranteed to begin at an aligned file offset.
            int storedValueOffset = checked(
                recordOffset + AlignToFour(2 + stringLength + 1));
            EnsureAvailable(data, cursor, storedValueOffset - cursor);
            cursor = storedValueOffset;

            EnsureAvailable(data, cursor, 4);
            uint storedValue = BinaryPrimitives.ReadUInt32LittleEndian(
                data.AsSpan(cursor, 4));
            cursor += 4;

            string? resolved = ResolveReference(assetRoot, reference);

            references.Add(new MsetFileReference(
                reference,
                storedValue,
                resolved));
        }

        MsetMaterialMetadata materialMetadata;
        try
        {
            materialMetadata = MsetMaterialMetadataReader.Read(filePath);
        }
        catch (Exception ex) when (
            ex is InvalidDataException or EndOfStreamException or OverflowException)
        {
            // Older or unusual MSET variants can still use the existing
            // geometry/reference workflow even when their material table is
            // not understood yet.
            materialMetadata = new MsetMaterialMetadata(
                Array.Empty<MsetModelMaterialSet>());
        }

        return new MsetParseResult
        {
            FilePath = filePath,
            AssetName = assetName,
            References = references,
            MaterialMetadata = materialMetadata
        };
    }

    private static string ReadAssetName(byte[] data)
    {
        // The supplied Borg cube sample stores a one-byte name length
        // at offset 15, followed by the UTF-8 asset name.
        const int nameLengthOffset = 15;

        EnsureAvailable(data, nameLengthOffset, 1);

        int length = data[nameLengthOffset];
        int nameOffset = nameLengthOffset + 1;

        EnsureAvailable(data, nameOffset, length);

        return Encoding.UTF8
            .GetString(data, nameOffset, length)
            .TrimEnd('\0');
    }

    private static string? ResolveReference(
        string assetRoot,
        string reference)
    {
        string normalized = reference
            .Replace('/', Path.DirectorySeparatorChar)
            .Replace('\\', Path.DirectorySeparatorChar)
            .TrimStart(Path.DirectorySeparatorChar);

        string directPath = Path.Combine(assetRoot, normalized);

        if (File.Exists(directPath))
            return directPath;

        string fileName = Path.GetFileName(normalized);

        if (string.IsNullOrWhiteSpace(fileName))
            return null;

        try
        {
            return Directory
                .EnumerateFiles(
                    assetRoot,
                    fileName,
                    SearchOption.AllDirectories)
                .FirstOrDefault();
        }
        catch
        {
            return null;
        }
    }

    private static int FindSequence(byte[] source, byte[] sequence)
    {
        for (int i = 0; i <= source.Length - sequence.Length; i++)
        {
            bool matches = true;

            for (int j = 0; j < sequence.Length; j++)
            {
                if (source[i + j] != sequence[j])
                {
                    matches = false;
                    break;
                }
            }

            if (matches)
                return i;
        }

        return -1;
    }

    private static int AlignToFour(int value) => checked((value + 3) & ~3);

    private static void EnsureAvailable(
        byte[] data,
        int offset,
        int count)
    {
        if (offset < 0 ||
            count < 0 ||
            offset > data.Length - count)
        {
            throw new EndOfStreamException(
                "The MSET file ended unexpectedly.");
        }
    }
}
