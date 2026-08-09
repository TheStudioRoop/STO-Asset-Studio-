using System.IO;

namespace STOAzerothStudio;

public sealed class TextureLibraryIndex
{
    private static readonly HashSet<string> SupportedExtensions =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ".wtex", ".htex", ".dds", ".tga", ".png", ".jpg", ".jpeg"
        };

    private static TextureLibraryIndex? _cached;

    private TextureLibraryIndex(
        string rootPath,
        IReadOnlyList<TextureReference> entries)
    {
        RootPath = rootPath;
        Entries = entries;
    }

    public string RootPath { get; }
    public IReadOnlyList<TextureReference> Entries { get; }

    public static TextureLibraryIndex Load(string rootPath, bool force = false)
    {
        string normalized = Path.GetFullPath(rootPath.Trim());

        if (!force &&
            _cached is not null &&
            string.Equals(_cached.RootPath, normalized, StringComparison.OrdinalIgnoreCase))
        {
            return _cached;
        }

        var entries = new List<TextureReference>();

        if (Directory.Exists(normalized))
        {
            try
            {
                foreach (string file in Directory.EnumerateFiles(
                    normalized,
                    "*",
                    SearchOption.AllDirectories))
                {
                    string extension = Path.GetExtension(file);
                    if (!SupportedExtensions.Contains(extension))
                        continue;

                    string name = Path.GetFileNameWithoutExtension(file);
                    entries.Add(new TextureReference
                    {
                        Name = name,
                        FullPath = file,
                        RelativePath = Path.GetRelativePath(normalized, file)
                            .Replace('\\', '/'),
                        TextureType = GuessType(name),
                        MatchKind = "LIBRARY"
                    });
                }
            }
            catch (UnauthorizedAccessException)
            {
                // Keep the entries that were accessible.
            }
            catch (DirectoryNotFoundException)
            {
                // The extraction folder changed while it was being indexed.
            }
        }

        _cached = new TextureLibraryIndex(
            normalized,
            entries
                .OrderBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase)
                .ToArray());

        return _cached;
    }

    public static void Invalidate() => _cached = null;

    private static string GuessType(string name)
    {
        string value = name.ToLowerInvariant();

        if (value.EndsWith("_n") || value.EndsWith("_nx") ||
            value.EndsWith("_norm") || value.Contains("normal"))
            return "Normal";
        if (value.EndsWith("_s") || value.EndsWith("_spec") || value.Contains("specular"))
            return "Specular";
        if (value.EndsWith("_g") || value.EndsWith("_l") ||
            value.EndsWith("_glow") || value.Contains("emissive") ||
            value.Contains("lumi"))
            return "Glow";
        if (value.EndsWith("_d") || value.EndsWith("_diff") || value.Contains("diffuse"))
            return "Diffuse";

        return "Unknown";
    }
}
