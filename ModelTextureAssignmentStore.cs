using System.IO;
using System.Text.Json;

namespace STOAzerothStudio;

public sealed record SavedModelTextureAssignment(
    string MsetPath,
    long MsetLength,
    long MsetLastWriteUtcTicks,
    int ModelIndex,
    string Mode,
    string Name,
    string? DiffusePath,
    string? NormalPath,
    string? GlowPath,
    string? SpecularPath);

public sealed record AssignmentProfileItemInspection(
    int ModelIndex,
    string Mode,
    string Name,
    string Action,
    string Detail,
    string? PreviewPath,
    bool IsValid);

public sealed record AssignmentProfileInspection(
    string ProfilePath,
    string ProfileMsetName,
    string TargetMsetName,
    int Version,
    IReadOnlyList<AssignmentProfileItemInspection> Items,
    IReadOnlyList<string> Warnings,
    string ThumbnailDirectory)
{
    public int AddCount => Items.Count(item => item.Action == "ADD");
    public int ReplaceCount => Items.Count(item => item.Action == "REPLACE");
    public int SkipCount => Items.Count(item => !item.IsValid);
    public bool CanImport => Items.Any(item => item.IsValid);
}

public static class ModelTextureAssignmentStore
{
    private static readonly object SyncRoot = new();
    private static readonly string StorePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "STOAzerothStudio",
        "model-texture-assignments.json");

    public static SavedModelTextureAssignment? Find(string msetPath, int modelIndex)
    {
        lock (SyncRoot)
        {
            var msetInfo = new FileInfo(msetPath);
            if (!msetInfo.Exists)
                return null;

            SavedModelTextureAssignment? assignment = Load()
                .LastOrDefault(item =>
                    item.ModelIndex == modelIndex &&
                    item.MsetPath.Equals(msetInfo.FullName, StringComparison.OrdinalIgnoreCase));
            if (assignment is null ||
                assignment.MsetLength != msetInfo.Length ||
                assignment.MsetLastWriteUtcTicks != msetInfo.LastWriteTimeUtc.Ticks ||
                string.IsNullOrWhiteSpace(assignment.DiffusePath) ||
                !File.Exists(assignment.DiffusePath))
            {
                return null;
            }

            return assignment;
        }
    }

    public static void Save(
        string msetPath,
        int modelIndex,
        string mode,
        string name,
        TextureFamilyPreviewPaths previews)
    {
        lock (SyncRoot)
        {
            var msetInfo = new FileInfo(msetPath);
            if (!msetInfo.Exists ||
                string.IsNullOrWhiteSpace(previews.DiffusePath) ||
                !File.Exists(previews.DiffusePath))
            {
                return;
            }

            List<SavedModelTextureAssignment> assignments = Load();
            assignments.RemoveAll(item =>
                item.ModelIndex == modelIndex &&
                item.MsetPath.Equals(msetInfo.FullName, StringComparison.OrdinalIgnoreCase));
            assignments.Add(new SavedModelTextureAssignment(
                msetInfo.FullName,
                msetInfo.Length,
                msetInfo.LastWriteTimeUtc.Ticks,
                modelIndex,
                mode,
                name,
                previews.DiffusePath,
                previews.NormalPath,
                previews.GlowPath,
                previews.SpecularPath));

            Write(assignments);
        }
    }

    public static bool Remove(string msetPath, int modelIndex)
    {
        lock (SyncRoot)
        {
            string fullPath = Path.GetFullPath(msetPath);
            List<SavedModelTextureAssignment> assignments = Load();
            int removed = assignments.RemoveAll(item =>
                item.ModelIndex == modelIndex &&
                item.MsetPath.Equals(fullPath, StringComparison.OrdinalIgnoreCase));
            if (removed > 0)
                Write(assignments);
            return removed > 0;
        }
    }

    public static int RemoveAll(string msetPath)
    {
        lock (SyncRoot)
        {
            string fullPath = Path.GetFullPath(msetPath);
            List<SavedModelTextureAssignment> assignments = Load();
            int removed = assignments.RemoveAll(item =>
                item.MsetPath.Equals(fullPath, StringComparison.OrdinalIgnoreCase));
            if (removed > 0)
                Write(assignments);
            return removed;
        }
    }

    public static int ExportProfile(string msetPath, string destinationPath)
    {
        lock (SyncRoot)
        {
            string fullPath = Path.GetFullPath(msetPath);
            PortableAssignment[] entries = Load()
                .Where(item => item.MsetPath.Equals(fullPath, StringComparison.OrdinalIgnoreCase))
                .Select(item => new PortableAssignment(
                    item.ModelIndex,
                    item.Mode,
                    item.Name,
                    Embed(item.DiffusePath),
                    Embed(item.NormalPath),
                    Embed(item.GlowPath),
                    Embed(item.SpecularPath)))
                .Where(item => item.Diffuse is not null)
                .ToArray();
            var profile = new AssignmentProfile(1, Path.GetFileName(msetPath), entries);
            File.WriteAllText(
                destinationPath,
                JsonSerializer.Serialize(
                    profile,
                    new JsonSerializerOptions { WriteIndented = true }));
            return entries.Length;
        }
    }

    public static int ImportProfile(string msetPath, string sourcePath)
    {
        lock (SyncRoot)
        {
            AssignmentProfile? profile = JsonSerializer.Deserialize<AssignmentProfile>(
                File.ReadAllText(sourcePath));
            if (profile is null || profile.Version != 1)
                throw new InvalidDataException("This assignment profile version is not supported.");

            var msetInfo = new FileInfo(msetPath);
            if (!msetInfo.Exists)
                throw new FileNotFoundException("The target MSET no longer exists.", msetPath);

            string importDirectory = Path.Combine(
                Path.GetDirectoryName(StorePath)!,
                "ImportedAssignmentProfiles",
                Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(importDirectory);

            List<SavedModelTextureAssignment> assignments = Load();
            assignments.RemoveAll(item => item.MsetPath.Equals(
                msetInfo.FullName,
                StringComparison.OrdinalIgnoreCase));

            int imported = 0;
            int modelCount = MsetMaterialMetadataReader.Read(msetPath).Models.Count;
            var seenIndexes = new HashSet<int>();
            foreach (PortableAssignment item in profile.Assignments)
            {
                if (item.ModelIndex < 0 ||
                    item.ModelIndex >= modelCount ||
                    !seenIndexes.Add(item.ModelIndex) ||
                    !IsValidPreview(item.Diffuse))
                {
                    continue;
                }

                string? diffuse = Restore(item.Diffuse, importDirectory, item.ModelIndex, "diffuse");
                if (string.IsNullOrWhiteSpace(diffuse))
                    continue;

                assignments.Add(new SavedModelTextureAssignment(
                    msetInfo.FullName,
                    msetInfo.Length,
                    msetInfo.LastWriteTimeUtc.Ticks,
                    item.ModelIndex,
                    item.Mode,
                    item.Name,
                    diffuse,
                    Restore(item.Normal, importDirectory, item.ModelIndex, "normal"),
                    Restore(item.Glow, importDirectory, item.ModelIndex, "glow"),
                    Restore(item.Specular, importDirectory, item.ModelIndex, "specular")));
                imported++;
            }

            Write(assignments);
            return imported;
        }
    }

    public static AssignmentProfileInspection InspectProfile(
        string msetPath,
        string sourcePath)
    {
        lock (SyncRoot)
        {
            AssignmentProfile? profile = JsonSerializer.Deserialize<AssignmentProfile>(
                File.ReadAllText(sourcePath));
            if (profile is null)
                throw new InvalidDataException("The selected file is not an assignment profile.");
            if (profile.Version != 1)
                throw new InvalidDataException(
                    $"Assignment profile version {profile.Version} is not supported.");

            int modelCount = MsetMaterialMetadataReader.Read(msetPath).Models.Count;
            string fullMsetPath = Path.GetFullPath(msetPath);
            HashSet<int> existing = Load()
                .Where(item => item.MsetPath.Equals(fullMsetPath, StringComparison.OrdinalIgnoreCase))
                .Select(item => item.ModelIndex)
                .ToHashSet();
            var seen = new HashSet<int>();
            var items = new List<AssignmentProfileItemInspection>();
            string thumbnailDirectory = Path.Combine(
                Path.GetDirectoryName(StorePath)!,
                "ProfileInspectionCache",
                Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(thumbnailDirectory);

            foreach (PortableAssignment item in profile.Assignments)
            {
                bool indexValid = item.ModelIndex >= 0 && item.ModelIndex < modelCount;
                bool unique = seen.Add(item.ModelIndex);
                bool imageValid = IsValidPreview(item.Diffuse);
                bool valid = indexValid && unique && imageValid;
                string? previewPath = imageValid
                    ? Restore(
                        item.Diffuse,
                        thumbnailDirectory,
                        item.ModelIndex,
                        $"preview-{items.Count:N0}")
                    : null;
                string action = !valid
                    ? "SKIP"
                    : existing.Contains(item.ModelIndex)
                        ? "REPLACE"
                        : "ADD";
                string detail = !indexValid
                    ? $"Model/LOD index is outside the target range 0–{Math.Max(0, modelCount - 1)}."
                    : !unique
                        ? "Duplicate model/LOD index in the profile."
                        : !imageValid
                            ? "Diffuse preview data is missing or invalid."
                            : existing.Contains(item.ModelIndex)
                                ? "Existing saved assignment will be replaced."
                                : "New saved assignment will be added.";
                items.Add(new AssignmentProfileItemInspection(
                    item.ModelIndex,
                    item.Mode,
                    item.Name,
                    action,
                    detail,
                    previewPath,
                    valid));
            }

            var warnings = new List<string>();
            if (!profile.MsetName.Equals(
                    Path.GetFileName(msetPath),
                    StringComparison.OrdinalIgnoreCase))
            {
                warnings.Add(
                    $"Profile was exported for {profile.MsetName}; target is {Path.GetFileName(msetPath)}.");
            }
            if (items.Count == 0)
                warnings.Add("The profile contains no assignment entries.");

            return new AssignmentProfileInspection(
                sourcePath,
                profile.MsetName,
                Path.GetFileName(msetPath),
                profile.Version,
                items,
                warnings,
                thumbnailDirectory);
        }
    }

    private static PortablePreview? Embed(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return null;
        return new PortablePreview(
            Path.GetExtension(path),
            Convert.ToBase64String(File.ReadAllBytes(path)));
    }

    private static bool IsValidPreview(PortablePreview? preview)
    {
        return DecodePreviewBytes(preview) is not null;
    }

    private static byte[]? DecodePreviewBytes(PortablePreview? preview)
    {
        if (preview is null || string.IsNullOrWhiteSpace(preview.Base64))
            return null;
        try
        {
            byte[] data = Convert.FromBase64String(preview.Base64);
            const int maximumPreviewBytes = 25 * 1024 * 1024;
            if (data.Length is < 8 or > maximumPreviewBytes)
                return null;

            bool png = data.AsSpan(0, 8).SequenceEqual(
                new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
            bool jpeg = data[0] == 0xFF && data[1] == 0xD8;
            return png || jpeg ? data : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private static string? Restore(
        PortablePreview? preview,
        string directory,
        int modelIndex,
        string channel)
    {
        byte[]? data = DecodePreviewBytes(preview);
        if (data is null)
            return null;
        string extension = data[0] == 0xFF && data[1] == 0xD8 ? ".jpg" : ".png";
        string path = Path.Combine(directory, $"model-{modelIndex:N0}-{channel}{extension}");
        File.WriteAllBytes(path, data);
        return path;
    }

    private static void Write(List<SavedModelTextureAssignment> assignments)
    {
        string? directory = Path.GetDirectoryName(StorePath);
        if (!string.IsNullOrWhiteSpace(directory))
            Directory.CreateDirectory(directory);
        File.WriteAllText(
            StorePath,
            JsonSerializer.Serialize(
                assignments,
                new JsonSerializerOptions { WriteIndented = true }));
    }

    private static List<SavedModelTextureAssignment> Load()
    {
        try
        {
            if (!File.Exists(StorePath))
                return new List<SavedModelTextureAssignment>();
            return JsonSerializer.Deserialize<List<SavedModelTextureAssignment>>(
                File.ReadAllText(StorePath)) ?? new List<SavedModelTextureAssignment>();
        }
        catch
        {
            return new List<SavedModelTextureAssignment>();
        }
    }

    private sealed record AssignmentProfile(
        int Version,
        string MsetName,
        IReadOnlyList<PortableAssignment> Assignments);

    private sealed record PortableAssignment(
        int ModelIndex,
        string Mode,
        string Name,
        PortablePreview? Diffuse,
        PortablePreview? Normal,
        PortablePreview? Glow,
        PortablePreview? Specular);

    private sealed record PortablePreview(string Extension, string Base64);
}
