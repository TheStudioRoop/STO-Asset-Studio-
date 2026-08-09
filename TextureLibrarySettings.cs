using System.Text.Json;
using System.IO;

namespace STOAzerothStudio;

public sealed class TextureLibrarySettings
{
    public string AssetDirectory { get; set; } =
        DefaultStudioPaths.GetAssetDirectory();

    public string ArchiveDirectory { get; set; } =
        DefaultStudioPaths.GetArchiveDirectory();

    public string ExtractionDirectory { get; set; } =
        DefaultStudioPaths.GetTextureDirectory();

    public string GibbedToolPath { get; set; } = ExternalToolLocator.ResolveFile(
        "STO_AZEROTH_GIBBED",
        AppContext.BaseDirectory,
        "Tools",
        "Gibbed",
        "Gibbed.Cryptic.Unpack.exe");

    public Dictionary<string, string> CompletedArchives { get; set; } =
        new(StringComparer.OrdinalIgnoreCase);
}

public static class TextureLibrarySettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public static string SettingsPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "STOAzerothStudio",
        "texture-library.json");

    public static TextureLibrarySettings Load()
    {
        try
        {
            if (!File.Exists(SettingsPath))
                return new TextureLibrarySettings();

            string json = File.ReadAllText(SettingsPath);
            TextureLibrarySettings settings =
                JsonSerializer.Deserialize<TextureLibrarySettings>(json, JsonOptions)
                ?? new TextureLibrarySettings();

            UseCurrentBundledToolWhenAppropriate(settings);
            return settings;
        }
        catch
        {
            return new TextureLibrarySettings();
        }
    }

    public static void Save(TextureLibrarySettings settings)
    {
        string? directory = Path.GetDirectoryName(SettingsPath);
        if (!string.IsNullOrWhiteSpace(directory))
            Directory.CreateDirectory(directory);

        string temporaryPath = SettingsPath + ".tmp";
        File.WriteAllText(
            temporaryPath,
            JsonSerializer.Serialize(settings, JsonOptions));

        File.Move(temporaryPath, SettingsPath, true);
    }

    private static void UseCurrentBundledToolWhenAppropriate(
        TextureLibrarySettings settings)
    {
        string bundledToolPath = Path.Combine(
            AppContext.BaseDirectory,
            "Tools",
            "Gibbed",
            "Gibbed.Cryptic.Unpack.exe");

        if (!File.Exists(bundledToolPath))
            return;

        string configuredPath = settings.GibbedToolPath ?? string.Empty;
        if (string.IsNullOrWhiteSpace(configuredPath) ||
            !File.Exists(configuredPath) ||
            IsBuildOutputPath(configuredPath))
        {
            settings.GibbedToolPath = bundledToolPath;
        }
    }

    private static bool IsBuildOutputPath(string path)
    {
        string separator = Path.DirectorySeparatorChar.ToString();
        string debugSegment = $"{separator}bin{separator}Debug{separator}";
        string releaseSegment = $"{separator}bin{separator}Release{separator}";

        return path.Contains(debugSegment, StringComparison.OrdinalIgnoreCase) ||
               path.Contains(releaseSegment, StringComparison.OrdinalIgnoreCase);
    }
}

public static class DefaultStudioPaths
{
    public static string GetAssetDirectory()
    {
        string? configured = Environment.GetEnvironmentVariable("STO_AZEROTH_ASSETS");
        if (Directory.Exists(configured))
            return Path.GetFullPath(configured);

        string legacy = Path.Combine(
            Path.GetPathRoot(Environment.SystemDirectory) ?? string.Empty,
            "STOExtract");
        if (Directory.Exists(legacy))
            return legacy;

        return Path.Combine(GetUserDataRoot(), "ExtractedAssets");
    }

    public static string GetArchiveDirectory()
    {
        string? configured = Environment.GetEnvironmentVariable("STO_AZEROTH_PIGGS");
        if (Directory.Exists(configured))
            return Path.GetFullPath(configured);

        string programFilesX86 = Environment.GetFolderPath(
            Environment.SpecialFolder.ProgramFilesX86);
        string[] candidates =
        {
            Path.Combine(
                programFilesX86,
                "Arc",
                "Star Trek Online_en",
                "Star Trek Online",
                "Live",
                "piggs"),
            Path.Combine(
                programFilesX86,
                "Steam",
                "steamapps",
                "common",
                "Star Trek Online",
                "Star Trek Online",
                "Live",
                "piggs")
        };

        return candidates.FirstOrDefault(Directory.Exists) ?? string.Empty;
    }

    public static string GetTextureDirectory()
    {
        string? configured = Environment.GetEnvironmentVariable("STO_AZEROTH_TEXTURES");
        if (!string.IsNullOrWhiteSpace(configured))
            return Path.GetFullPath(configured);

        string legacy = Path.Combine(
            Path.GetPathRoot(Environment.SystemDirectory) ?? string.Empty,
            "STOTextures");
        if (Directory.Exists(legacy))
            return legacy;

        return Path.Combine(GetUserDataRoot(), "Textures");
    }

    private static string GetUserDataRoot() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "STOAzerothStudio");
}
