using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;

namespace STOAzerothStudio;

public sealed record TextureApplicationResult(
    bool Success,
    string Message,
    int TexturedParts = 0,
    int TotalParts = 0)
{
    public static TextureApplicationResult Failure(string message) =>
        new(false, message);
}

public sealed record TextureFamilyPreviewPaths(
    string FamilyName,
    string? DiffusePath,
    string? NormalPath,
    string? GlowPath,
    string? SpecularPath,
    string? MaterialAssignmentNote = null)
{
    public bool HasNormalMap => File.Exists(NormalPath);
}

public static class ModelTextureService
{
    private const double DarkTextureLuminanceThreshold = 42.0;
    private const double DarkTextureGamma = 0.40;

    public static TextureApplicationResult ApplyTextureFamily(
        Model3D? model,
        TextureFamilyPreviewPaths textures)
    {
        if (model is null)
            return TextureApplicationResult.Failure("Load an MSET model before applying textures.");

        if (string.IsNullOrWhiteSpace(textures.DiffusePath) ||
            !File.Exists(textures.DiffusePath))
        {
            return TextureApplicationResult.Failure(
                "The matched diffuse texture could not be prepared for the viewport.");
        }

        var material = new MaterialGroup();
        var appliedChannels = new List<string>();
        PreparedDiffuseBrush diffuse;

        try
        {
            diffuse = CreateDiffusePreviewBrush(textures.DiffusePath);
            material.Children.Add(new DiffuseMaterial(diffuse.Brush));
            appliedChannels.Add("diffuse");

            if (File.Exists(textures.GlowPath))
            {
                material.Children.Add(new EmissiveMaterial(CreateImageBrush(textures.GlowPath!)));
                appliedChannels.Add("glow");
            }

            if (File.Exists(textures.SpecularPath))
            {
                material.Children.Add(new SpecularMaterial(
                    CreateImageBrush(textures.SpecularPath!),
                    40));
                appliedChannels.Add("specular");
            }

            material.Freeze();
        }
        catch (Exception ex)
        {
            return TextureApplicationResult.Failure(
                $"A matched texture could not be loaded: {ex.Message}");
        }

        int totalParts = 0;
        int texturedParts = 0;
        int missingUvParts = 0;
        ApplyRecursive(model, material, ref totalParts, ref texturedParts, ref missingUvParts);

        if (texturedParts == 0)
        {
            return TextureApplicationResult.Failure(
                totalParts == 0
                    ? "The converted OBJ did not contain a renderable mesh."
                    : "This converted model has no usable UV coordinates. Studio left it unchanged.");
        }

        string skipped = missingUvParts > 0
            ? $" {missingUvParts:N0} part(s) without usable UVs were left unchanged."
            : string.Empty;
        string normalNote = textures.HasNormalMap
            ? " A normal map was matched but the current viewport cannot render normal maps yet."
            : string.Empty;
        string exposureNote = diffuse.ExposureAdjusted
            ? " Dark-source preview exposure was adjusted for visibility; the source texture was not modified."
            : string.Empty;

        return new TextureApplicationResult(
            true,
            $"Applied {string.Join(", ", appliedChannels)} from {textures.FamilyName} " +
            $"to {texturedParts:N0} of {totalParts:N0} UV mesh part(s)." + skipped + normalNote + exposureNote +
            " The converter does not expose face-to-material IDs, so this primary family is " +
            "applied to all UV-capable meshes." + FormatAssignmentNote(textures),
            texturedParts,
            totalParts);
    }

    public static TextureApplicationResult ApplyDiffuseTexture(
        Model3D? model,
        string imagePath)
    {
        if (model is null)
            return TextureApplicationResult.Failure("Load an MSET model before applying a texture.");

        if (!File.Exists(imagePath))
            return TextureApplicationResult.Failure("The converted texture preview is missing.");

        PreparedDiffuseBrush diffuse;
        try
        {
            diffuse = CreateDiffusePreviewBrush(imagePath);
        }
        catch (Exception ex)
        {
            return TextureApplicationResult.Failure(
                $"The converted texture could not be loaded: {ex.Message}");
        }

        var material = new DiffuseMaterial(diffuse.Brush);
        material.Freeze();

        int totalParts = 0;
        int texturedParts = 0;
        int missingUvParts = 0;
        ApplyRecursive(model, material, ref totalParts, ref texturedParts, ref missingUvParts);

        if (texturedParts == 0)
        {
            return TextureApplicationResult.Failure(
                totalParts == 0
                    ? "The converted OBJ did not contain a renderable mesh."
                    : "This converted model has no usable UV coordinates. " +
                      "Studio left the model unchanged instead of applying a misleading texture.");
        }

        string skipped = missingUvParts > 0
            ? $" {missingUvParts:N0} part(s) without usable UVs were left unchanged."
            : string.Empty;

        return new TextureApplicationResult(
            true,
            $"Applied as a manual diffuse preview to {texturedParts:N0} of {totalParts:N0} mesh part(s)." +
            skipped +
            (diffuse.ExposureAdjusted
                ? " Dark-source preview exposure was adjusted for visibility; the source texture was not modified."
                : string.Empty) +
            " Exact STO material assignments are not present in the current OBJ export.",
            texturedParts,
            totalParts);
    }

    private static ImageBrush CreateImageBrush(string imagePath)
    {
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.UriSource = new Uri(imagePath, UriKind.Absolute);
        image.EndInit();
        image.Freeze();

        var brush = new ImageBrush(image)
        {
            Stretch = Stretch.Fill,
            TileMode = TileMode.None,
            ViewportUnits = BrushMappingMode.RelativeToBoundingBox
        };
        brush.Freeze();
        return brush;
    }

    private static PreparedDiffuseBrush CreateDiffusePreviewBrush(string imagePath)
    {
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.UriSource = new Uri(imagePath, UriKind.Absolute);
        image.EndInit();
        image.Freeze();

        var converted = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
        converted.Freeze();

        int stride = converted.PixelWidth * 4;
        var pixels = new byte[stride * converted.PixelHeight];
        converted.CopyPixels(pixels, stride, 0);

        double luminanceTotal = 0;
        long sampleCount = 0;
        int pixelCount = converted.PixelWidth * converted.PixelHeight;
        int sampleStep = Math.Max(1, pixelCount / 100_000);
        for (int pixel = 0; pixel < pixelCount; pixel += sampleStep)
        {
            int offset = pixel * 4;
            if (pixels[offset + 3] == 0)
                continue;

            luminanceTotal +=
                (0.0722 * pixels[offset]) +
                (0.7152 * pixels[offset + 1]) +
                (0.2126 * pixels[offset + 2]);
            sampleCount++;
        }

        bool adjustExposure = sampleCount > 0 &&
            luminanceTotal / sampleCount < DarkTextureLuminanceThreshold;
        BitmapSource brushSource = image;

        if (adjustExposure)
        {
            for (int offset = 0; offset < pixels.Length; offset += 4)
            {
                pixels[offset] = ApplyGamma(pixels[offset]);
                pixels[offset + 1] = ApplyGamma(pixels[offset + 1]);
                pixels[offset + 2] = ApplyGamma(pixels[offset + 2]);
            }

            brushSource = BitmapSource.Create(
                converted.PixelWidth,
                converted.PixelHeight,
                converted.DpiX,
                converted.DpiY,
                PixelFormats.Bgra32,
                null,
                pixels,
                stride);
            brushSource.Freeze();
        }

        var brush = new ImageBrush(brushSource)
        {
            Stretch = Stretch.Fill,
            TileMode = TileMode.None,
            ViewportUnits = BrushMappingMode.RelativeToBoundingBox
        };
        brush.Freeze();
        return new PreparedDiffuseBrush(brush, adjustExposure);
    }

    private static byte ApplyGamma(byte channel) =>
        (byte)Math.Clamp(
            Math.Round(Math.Pow(channel / 255.0, DarkTextureGamma) * 255.0),
            byte.MinValue,
            byte.MaxValue);

    private sealed record PreparedDiffuseBrush(ImageBrush Brush, bool ExposureAdjusted);

    private static string FormatAssignmentNote(TextureFamilyPreviewPaths textures) =>
        string.IsNullOrWhiteSpace(textures.MaterialAssignmentNote)
            ? string.Empty
            : $" {textures.MaterialAssignmentNote.Trim()}";

    private static void ApplyRecursive(
        Model3D model,
        Material material,
        ref int totalParts,
        ref int texturedParts,
        ref int missingUvParts)
    {
        if (model is GeometryModel3D geometry)
        {
            totalParts++;
            if (geometry.IsFrozen ||
                geometry.Geometry is not MeshGeometry3D mesh ||
                !HasUsableTextureCoordinates(mesh))
            {
                missingUvParts++;
                return;
            }

            geometry.Material = material;
            geometry.BackMaterial = material;
            texturedParts++;
            return;
        }

        if (model is not Model3DGroup group)
            return;

        foreach (Model3D child in group.Children)
        {
            ApplyRecursive(
                child,
                material,
                ref totalParts,
                ref texturedParts,
                ref missingUvParts);
        }
    }

    private static bool HasUsableTextureCoordinates(MeshGeometry3D mesh)
    {
        PointCollection coordinates = mesh.TextureCoordinates;
        if (coordinates is null ||
            coordinates.Count == 0 ||
            coordinates.Count != mesh.Positions.Count)
        {
            return false;
        }

        double minU = double.PositiveInfinity;
        double maxU = double.NegativeInfinity;
        double minV = double.PositiveInfinity;
        double maxV = double.NegativeInfinity;

        foreach (Point point in coordinates)
        {
            if (!double.IsFinite(point.X) || !double.IsFinite(point.Y))
                return false;

            minU = Math.Min(minU, point.X);
            maxU = Math.Max(maxU, point.X);
            minV = Math.Min(minV, point.Y);
            maxV = Math.Max(maxV, point.Y);
        }

        const double minimumRange = 0.000001;
        return maxU - minU > minimumRange && maxV - minV > minimumRange;
    }
}
