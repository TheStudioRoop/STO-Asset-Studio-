using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
namespace STOAzerothStudio;

public sealed class GeoAnalysisResult
{
    public required string FilePath { get; init; }
    public required string FileName { get; init; }
    public long FileSize { get; init; }
    public required string Sha256 { get; init; }
    public required string HeaderHex { get; init; }
    public required string HeaderAscii { get; init; }
    public uint? FirstUInt32LittleEndian { get; init; }
    public uint? FirstUInt32BigEndian { get; init; }
    public required IReadOnlyList<GeoStringRecord> Strings { get; init; }
}

public sealed record GeoStringRecord(long Offset, string Value);

public static class GeoAnalyzer
{
    public static GeoAnalysisResult Analyze(string filePath)
    {
        if (!File.Exists(filePath))
            throw new FileNotFoundException("The referenced GEO file was not found.", filePath);

        byte[] bytes = File.ReadAllBytes(filePath);
        ReadOnlySpan<byte> header = bytes.AsSpan(0, Math.Min(128, bytes.Length));

        return new GeoAnalysisResult
        {
            FilePath = filePath,
            FileName = Path.GetFileName(filePath),
            FileSize = bytes.LongLength,
            Sha256 = Convert.ToHexString(SHA256.HashData(bytes)),
            HeaderHex = FormatHex(header),
            HeaderAscii = FormatAscii(header),
            FirstUInt32LittleEndian = bytes.Length >= 4
                ? BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(0, 4))
                : null,
            FirstUInt32BigEndian = bytes.Length >= 4
                ? BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(0, 4))
                : null,
            Strings = ExtractPrintableStrings(bytes, 4)
        };
    }

    private static IReadOnlyList<GeoStringRecord> ExtractPrintableStrings(
        byte[] bytes,
        int minimumLength)
    {
        var results = new List<GeoStringRecord>();
        var builder = new StringBuilder();
        long startOffset = 0;

        for (int i = 0; i < bytes.Length; i++)
        {
            byte value = bytes[i];
            bool printable = value is >= 32 and <= 126 || value == 9;

            if (printable)
            {
                if (builder.Length == 0)
                    startOffset = i;

                builder.Append((char)value);
            }
            else
            {
                Flush(results, builder, startOffset, minimumLength);
            }
        }

        Flush(results, builder, startOffset, minimumLength);
        return results;
    }

    private static void Flush(
        ICollection<GeoStringRecord> results,
        StringBuilder builder,
        long startOffset,
        int minimumLength)
    {
        if (builder.Length >= minimumLength)
        {
            string value = builder.ToString().Trim();
            if (value.Length >= minimumLength)
                results.Add(new GeoStringRecord(startOffset, value));
        }

        builder.Clear();
    }

    private static string FormatHex(ReadOnlySpan<byte> bytes)
    {
        var builder = new StringBuilder();

        for (int row = 0; row < bytes.Length; row += 16)
        {
            builder.Append(row.ToString("X8"));
            builder.Append("  ");

            int count = Math.Min(16, bytes.Length - row);

            for (int col = 0; col < 16; col++)
            {
                builder.Append(col < count ? bytes[row + col].ToString("X2") : "  ");
                builder.Append(col == 7 ? "  " : " ");
            }

            builder.Append(" |");
            for (int col = 0; col < count; col++)
            {
                byte value = bytes[row + col];
                builder.Append(value is >= 32 and <= 126 ? (char)value : '.');
            }

            builder.AppendLine("|");
        }

        return builder.ToString();
    }

    private static string FormatAscii(ReadOnlySpan<byte> bytes)
    {
        var builder = new StringBuilder(bytes.Length);

        foreach (byte value in bytes)
            builder.Append(value is >= 32 and <= 126 ? (char)value : '.');

        return builder.ToString();
    }
}
