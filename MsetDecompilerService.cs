using HelixToolkit.Wpf;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace STOAzerothStudio;

public sealed class MsetDecompilerService
{
    private readonly string _decompilerExe;

    public MsetDecompilerService(string applicationFolder)
    {
        _decompilerExe = ExternalToolLocator.ResolveFile(
            "STO_AZEROTH_MSET2",
            applicationFolder,
            "Tools",
            "MsetDecompiler",
            "mset2.exe");
    }

    public string DecompilerPath => _decompilerExe;
    public bool IsInstalled => File.Exists(_decompilerExe);

    public async Task<MsetConversionResult> ConvertToObjAsync(
        string msetPath,
        CancellationToken cancellationToken = default)
    {
        if (!File.Exists(msetPath))
        {
            throw new FileNotFoundException(
                "The selected MSET file could not be found.",
                msetPath);
        }

        if (!IsInstalled)
        {
            throw new FileNotFoundException(
                "The MSET converter is not installed.\n\nExpected location:\n" +
                _decompilerExe,
                _decompilerExe);
        }

        string outputFolder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "STOAzerothStudio",
            "ConvertedModels",
            Path.GetFileNameWithoutExtension(msetPath) + "_" +
            DateTime.Now.ToString("yyyyMMdd_HHmmss"));

        Directory.CreateDirectory(outputFolder);

        string arguments = $"-e:OBJ -r -d:\"{outputFolder}\" \"{msetPath}\"";

        var startInfo = new ProcessStartInfo
        {
            FileName = _decompilerExe,
            Arguments = arguments,
            WorkingDirectory = Path.GetDirectoryName(_decompilerExe) ?? AppContext.BaseDirectory,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

        using var process = new Process
        {
            StartInfo = startInfo,
            EnableRaisingEvents = true
        };

        var outputLines = new List<string>();
        var errorLines = new List<string>();

        process.OutputDataReceived += (_, e) =>
        {
            if (e.Data is not null)
            {
                outputLines.Add(e.Data);
            }
        };

        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is not null)
            {
                errorLines.Add(e.Data);
            }
        };

        if (!process.Start())
        {
            throw new InvalidOperationException("The MSET converter did not start.");
        }

        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        await process.WaitForExitAsync(cancellationToken);

        string[] objFiles = Directory
            .EnumerateFiles(outputFolder, "*.obj", SearchOption.AllDirectories)
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        string[] rawMeshFiles = Directory
            .EnumerateFiles(outputFolder, "*.raw_3d", SearchOption.AllDirectories)
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (process.ExitCode != 0 || objFiles.Length == 0)
        {
            string outputText = string.Join(Environment.NewLine, outputLines);
            string errorText = string.Join(Environment.NewLine, errorLines);

            throw new InvalidOperationException(
                "The converter did not create an OBJ file.\n\n" +
                $"Exit code: {process.ExitCode}\n\n" +
                $"Output:\n{outputText}\n\n" +
                $"Errors:\n{errorText}");
        }

        return new MsetConversionResult(
            outputFolder,
            objFiles,
            rawMeshFiles,
            string.Join(Environment.NewLine, outputLines),
            string.Join(Environment.NewLine, errorLines));
    }

    public static Model3DGroup LoadObj(string objPath)
    {
        if (!File.Exists(objPath))
        {
            throw new FileNotFoundException(
                "The converted OBJ file could not be found.",
                objPath);
        }

        var reader = new ObjReader();
        Model3DGroup? model = reader.Read(objPath);
        if (model is null)
        {
            throw new InvalidDataException(
                "The converted OBJ file did not contain a readable model.");
        }

        MakeVisible(model);

        Rect3D bounds = model.Bounds;

        if (!bounds.IsEmpty)
        {
            double largestDimension = Math.Max(
                bounds.SizeX,
                Math.Max(bounds.SizeY, bounds.SizeZ));

            if (largestDimension > 0 &&
                !double.IsNaN(largestDimension) &&
                !double.IsInfinity(largestDimension))
            {
                double scale = 10.0 / largestDimension;

                double centerX = bounds.X + bounds.SizeX / 2.0;
                double centerY = bounds.Y + bounds.SizeY / 2.0;
                double centerZ = bounds.Z + bounds.SizeZ / 2.0;

                var transforms = new Transform3DGroup();

                transforms.Children.Add(
                    new TranslateTransform3D(
                        -centerX,
                        -centerY,
                        -centerZ));

                transforms.Children.Add(
                    new ScaleTransform3D(
                        scale,
                        scale,
                        scale));

                model.Transform = transforms;
            }
        }

        return model;
    }

    private static void MakeVisible(Model3D model)
    {
        if (model is GeometryModel3D geometry)
        {
            if (geometry.Material is null)
            {
                geometry.Material =
                    MaterialHelper.CreateMaterial(Colors.LightGray);
            }

            geometry.BackMaterial = geometry.Material;
            return;
        }

        if (model is Model3DGroup group)
        {
            foreach (Model3D child in group.Children)
            {
                MakeVisible(child);
            }
        }
    }
}

public sealed record MsetConversionResult(
    string OutputFolder,
    IReadOnlyList<string> ObjFiles,
    IReadOnlyList<string> RawMeshFiles,
    string StandardOutput,
    string StandardError);
