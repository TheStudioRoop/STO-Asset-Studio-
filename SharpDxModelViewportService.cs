using HelixToolkit;
using HelixToolkit.Maths;
using HelixToolkit.SharpDX;
using HelixToolkit.Wpf.SharpDX;
using System.IO;
using System.Numerics;
using System.Windows.Media.Media3D;
using DxMeshGeometry3D = HelixToolkit.SharpDX.MeshGeometry3D;
using DxMeshGeometryModel3D = HelixToolkit.Wpf.SharpDX.MeshGeometryModel3D;
using WpfGeometryModel3D = System.Windows.Media.Media3D.GeometryModel3D;
using WpfMeshGeometry3D = System.Windows.Media.Media3D.MeshGeometry3D;

namespace STOAzerothStudio;

public sealed class SharpDxModelViewportService : IDisposable
{
    private readonly List<GpuMeshPart> _meshParts = new();
    private int _nativeVertexColorCount;
    private int _visibleVertexColorCount;
    private readonly PhongMaterial _defaultMaterial = new()
    {
        AmbientColor = new Color4(0.16f, 0.18f, 0.22f, 1f),
        DiffuseColor = new Color4(0.72f, 0.76f, 0.82f, 1f),
        SpecularColor = new Color4(0.55f, 0.60f, 0.68f, 1f),
        SpecularShininess = 36f,
        EnableAutoTangent = true
    };

    public DefaultEffectsManager EffectsManager { get; } = new();

    public bool HasModel => _meshParts.Count > 0;

    public int MeshPartCount => _meshParts.Count;

    public int UvMeshPartCount => _meshParts.Count(part => part.HasUsableUvs);

    public Rect3D ViewBounds { get; private set; } = Rect3D.Empty;

    public string? VertexColorSummary => _nativeVertexColorCount == 0
        ? null
        : $"Native MSET vertex colors recovered: {_visibleVertexColorCount:N0} of " +
          $"{_nativeVertexColorCount:N0} vertices carry a visible RGB value " +
          $"({(double)_visibleVertexColorCount / _nativeVertexColorCount:P1}). " +
          "The GPU uses this as a restrained surface-tint preview, not as a fabricated material ID.";

    public void LoadModel(Model3D model, GroupModel3D target, string? msetPath = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(target);

        target.Children.Clear();
        _meshParts.Clear();
        ViewBounds = model.Bounds;

        MsetVertexColorStream? vertexColors = TryReadVertexColors(msetPath, model);
        _nativeVertexColorCount = vertexColors?.Colors.Count ?? 0;
        _visibleVertexColorCount = vertexColors?.VisibleRgbCount ?? 0;
        _defaultMaterial.VertexColorBlendingFactor =
            _visibleVertexColorCount > 0 ? 0.18f : 0f;

        int vertexOffset = 0;
        AddModelParts(
            model,
            Array.Empty<Transform3D>(),
            vertexColors,
            ref vertexOffset);
        foreach (GpuMeshPart part in _meshParts)
        {
            target.Children.Add(part.Model);
        }

        if (_meshParts.Count == 0)
        {
            throw new InvalidDataException(
                "The converted model did not contain a GPU-renderable mesh.");
        }
    }

    public TextureApplicationResult ApplyDiffuseTexture(string imagePath)
    {
        if (!HasModel)
            return TextureApplicationResult.Failure("Load an MSET model before applying a texture.");

        if (!File.Exists(imagePath))
            return TextureApplicationResult.Failure("The converted texture preview is missing.");

        PhongMaterial material;
        try
        {
            material = CreateMaterial(imagePath, null, null, null);
        }
        catch (Exception ex)
        {
            return TextureApplicationResult.Failure(
                $"The converted texture could not be loaded: {ex.Message}");
        }

        int texturedParts = ApplyMaterial(material);
        if (texturedParts == 0)
        {
            return TextureApplicationResult.Failure(
                "This converted model has no usable UV coordinates. Studio left it unchanged.");
        }

        return new TextureApplicationResult(
            true,
            $"Applied as a GPU diffuse preview to {texturedParts:N0} of {_meshParts.Count:N0} mesh part(s). " +
            "Exact STO material assignments are not present in the current OBJ export." +
            FormatVertexColorNote(),
            texturedParts,
            _meshParts.Count);
    }

    public TextureApplicationResult ApplyTextureFamily(TextureFamilyPreviewPaths textures)
    {
        if (!HasModel)
            return TextureApplicationResult.Failure("Load an MSET model before applying textures.");

        if (string.IsNullOrWhiteSpace(textures.DiffusePath) ||
            !File.Exists(textures.DiffusePath))
        {
            return TextureApplicationResult.Failure(
                "The matched diffuse texture could not be prepared for the viewport.");
        }

        PhongMaterial material;
        try
        {
            material = CreateMaterial(
                textures.DiffusePath,
                textures.NormalPath,
                textures.GlowPath,
                textures.SpecularPath);
        }
        catch (Exception ex)
        {
            return TextureApplicationResult.Failure(
                $"A matched texture could not be loaded: {ex.Message}");
        }

        int texturedParts = ApplyMaterial(material);
        if (texturedParts == 0)
        {
            return TextureApplicationResult.Failure(
                "This converted model has no usable UV coordinates. Studio left it unchanged.");
        }

        var channels = new List<string> { "diffuse" };
        if (File.Exists(textures.NormalPath))
            channels.Add("normal");
        if (File.Exists(textures.GlowPath))
            channels.Add("glow");
        if (File.Exists(textures.SpecularPath))
            channels.Add("specular");

        int skippedParts = _meshParts.Count - texturedParts;
        string skipped = skippedParts > 0
            ? $" {skippedParts:N0} part(s) without usable UVs were left unchanged."
            : string.Empty;

        return new TextureApplicationResult(
            true,
            $"GPU material applied {string.Join(", ", channels)} from {textures.FamilyName} " +
            $"to {texturedParts:N0} of {_meshParts.Count:N0} mesh part(s)." + skipped +
            " Tangent-space normal mapping is active when a normal map is listed. " +
            "The converter does not expose face-to-material IDs, so this primary family is " +
            "applied to all UV-capable meshes." + FormatVertexColorNote() +
            FormatAssignmentNote(textures),
            texturedParts,
            _meshParts.Count);
    }

    public void Dispose()
    {
        EffectsManager.Dispose();
    }

    private int ApplyMaterial(PhongMaterial material)
    {
        int texturedParts = 0;
        foreach (GpuMeshPart part in _meshParts)
        {
            if (!part.HasUsableUvs)
                continue;

            part.Model.Material = material;
            texturedParts++;
        }

        return texturedParts;
    }

    private PhongMaterial CreateMaterial(
        string diffusePath,
        string? normalPath,
        string? glowPath,
        string? specularPath)
    {
        var material = new PhongMaterial
        {
            AmbientColor = new Color4(0.18f, 0.18f, 0.18f, 1f),
            DiffuseColor = new Color4(1f, 1f, 1f, 1f),
            SpecularColor = new Color4(0.85f, 0.85f, 0.85f, 1f),
            SpecularShininess = 48f,
            DiffuseMap = TextureModel.Create(diffusePath),
            EnableAutoTangent = true,
            RenderDiffuseMap = true,
            VertexColorBlendingFactor = _visibleVertexColorCount > 0 ? 0.18f : 0f
        };

        if (File.Exists(normalPath))
        {
            material.NormalMap = TextureModel.Create(normalPath!);
            material.RenderNormalMap = true;
        }

        if (File.Exists(glowPath))
        {
            material.EmissiveMap = TextureModel.Create(glowPath!);
            material.EmissiveColor = new Color4(1f, 1f, 1f, 1f);
            material.RenderEmissiveMap = true;
        }

        if (File.Exists(specularPath))
        {
            material.SpecularColorMap = TextureModel.Create(specularPath!);
            material.RenderSpecularColorMap = true;
        }

        return material;
    }

    private static string FormatAssignmentNote(TextureFamilyPreviewPaths textures) =>
        string.IsNullOrWhiteSpace(textures.MaterialAssignmentNote)
            ? string.Empty
            : $" {textures.MaterialAssignmentNote.Trim()}";

    private string FormatVertexColorNote() => VertexColorSummary is null
        ? string.Empty
        : $" {VertexColorSummary}";

    private void AddModelParts(
        Model3D model,
        IReadOnlyList<Transform3D> parentTransforms,
        MsetVertexColorStream? vertexColors,
        ref int vertexOffset)
    {
        var transforms = new List<Transform3D>(parentTransforms);
        if (model.Transform is { } transform && !transform.Value.IsIdentity)
            transforms.Add(transform);

        if (model is WpfGeometryModel3D geometryModel &&
            geometryModel.Geometry is WpfMeshGeometry3D mesh &&
            mesh.Positions.Count > 0 &&
            mesh.TriangleIndices.Count >= 3)
        {
            bool hasUsableUvs = HasUsableTextureCoordinates(mesh);
            DxMeshGeometry3D geometry = ConvertGeometry(
                mesh,
                transforms,
                hasUsableUvs,
                vertexColors,
                vertexOffset);
            bool hasVertexColors = geometry.Colors?.Count == geometry.Positions?.Count;
            vertexOffset += mesh.Positions.Count;
            var gpuModel = new DxMeshGeometryModel3D
            {
                Geometry = geometry,
                Material = _defaultMaterial,
                CullMode = SharpDX.Direct3D11.CullMode.None
            };

            _meshParts.Add(new GpuMeshPart(
                gpuModel,
                hasUsableUvs,
                hasVertexColors));
            return;
        }

        if (model is not Model3DGroup group)
            return;

        foreach (Model3D child in group.Children)
            AddModelParts(child, transforms, vertexColors, ref vertexOffset);
    }

    private static DxMeshGeometry3D ConvertGeometry(
        WpfMeshGeometry3D mesh,
        IReadOnlyList<Transform3D> transforms,
        bool hasUsableUvs,
        MsetVertexColorStream? vertexColors,
        int vertexOffset)
    {
        var positions = new Vector3Collection(
            mesh.Positions.Select(point => ToVector3(TransformPoint(point, transforms))));
        var indices = new IntCollection(mesh.TriangleIndices);

        Vector3Collection? normals = null;
        if (mesh.Normals.Count == mesh.Positions.Count)
        {
            normals = new Vector3Collection(
                mesh.Normals.Select(normal => ToVector3(TransformNormal(normal, transforms))));
        }

        Vector2Collection? textureCoordinates = null;
        if (hasUsableUvs)
        {
            textureCoordinates = new Vector2Collection(
                mesh.TextureCoordinates.Select(point =>
                    new Vector2((float)point.X, (float)point.Y)));
        }

        Color4Collection? colors = null;
        if (vertexColors is not null &&
            vertexOffset >= 0 &&
            vertexOffset <= vertexColors.Colors.Count - mesh.Positions.Count)
        {
            colors = new Color4Collection(
                vertexColors.Colors
                    .Skip(vertexOffset)
                    .Take(mesh.Positions.Count)
                    .Select(color => new Color4(
                        color.Red / 255f,
                        color.Green / 255f,
                        color.Blue / 255f,
                        1f)));
        }

        var geometry = new DxMeshGeometry3D
        {
            Positions = positions,
            Indices = indices,
            Normals = normals,
            TextureCoordinates = textureCoordinates,
            Colors = colors
        };

        if (geometry.Normals is null)
            geometry.UpdateNormals();

        geometry.UpdateBounds();

        return geometry;
    }

    private static MsetVertexColorStream? TryReadVertexColors(
        string? msetPath,
        Model3D model)
    {
        if (string.IsNullOrWhiteSpace(msetPath) || !File.Exists(msetPath))
            return null;

        try
        {
            MsetVertexColorStream? colors =
                MsetVertexColorReader.ReadFirstModel(msetPath);
            return colors?.Colors.Count == CountMeshVertices(model)
                ? colors
                : null;
        }
        catch
        {
            return null;
        }
    }

    private static int CountMeshVertices(Model3D model)
    {
        if (model is WpfGeometryModel3D { Geometry: WpfMeshGeometry3D mesh })
            return mesh.Positions.Count;

        if (model is not Model3DGroup group)
            return 0;

        int count = 0;
        foreach (Model3D child in group.Children)
            count = checked(count + CountMeshVertices(child));

        return count;
    }

    private static Point3D TransformPoint(
        Point3D point,
        IReadOnlyList<Transform3D> transforms)
    {
        for (int index = transforms.Count - 1; index >= 0; index--)
            point = transforms[index].Transform(point);

        return point;
    }

    private static Vector3D TransformNormal(
        Vector3D normal,
        IReadOnlyList<Transform3D> transforms)
    {
        for (int index = transforms.Count - 1; index >= 0; index--)
            normal = transforms[index].Transform(normal);

        if (normal.LengthSquared > 0)
            normal.Normalize();

        return normal;
    }

    private static Vector3 ToVector3(Point3D point) =>
        new((float)point.X, (float)point.Y, (float)point.Z);

    private static Vector3 ToVector3(Vector3D vector) =>
        new((float)vector.X, (float)vector.Y, (float)vector.Z);

    private static bool HasUsableTextureCoordinates(WpfMeshGeometry3D mesh)
    {
        if (mesh.TextureCoordinates.Count == 0 ||
            mesh.TextureCoordinates.Count != mesh.Positions.Count)
        {
            return false;
        }

        double minU = double.PositiveInfinity;
        double maxU = double.NegativeInfinity;
        double minV = double.PositiveInfinity;
        double maxV = double.NegativeInfinity;

        foreach (System.Windows.Point point in mesh.TextureCoordinates)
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

    private sealed record GpuMeshPart(
        DxMeshGeometryModel3D Model,
        bool HasUsableUvs,
        bool HasNativeVertexColors);
}
