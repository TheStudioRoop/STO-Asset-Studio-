using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace STOAzerothStudio;

public sealed record TexturePreviewResult(
    bool Success,
    string? PreviewPath,
    string Message,
    bool CacheHit = false,
    string? PreviewSourcePath = null)
{
    public static TexturePreviewResult Failure(string message) =>
        new(false, null, message);
}

public sealed class TexturePreviewService
{
    private static readonly HashSet<string> DirectImageExtensions = new(
        new[] { ".png", ".jpg", ".jpeg", ".bmp", ".gif" },
        StringComparer.OrdinalIgnoreCase);

    private readonly string _converterPath;
    private readonly string _cacheDirectory;

    public TexturePreviewService()
    {
        _converterPath = ExternalToolLocator.ResolveFile(
            "STO_AZEROTH_NOESIS",
            AppContext.BaseDirectory,
            "Tools",
            "Noesis",
            "Noesis.exe");

        _cacheDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "STOAzerothStudio",
            "TexturePreviewCache");
    }

    public async Task<TexturePreviewResult> CreatePreviewAsync(
        TextureReference texture,
        CancellationToken cancellationToken)
    {
        string sourcePath = texture.FullPath;
        if (!File.Exists(sourcePath))
            return TexturePreviewResult.Failure("The texture file no longer exists.");

        string extension = Path.GetExtension(sourcePath).ToLowerInvariant();
        if (DirectImageExtensions.Contains(extension))
        {
            return new TexturePreviewResult(
                true,
                sourcePath,
                "Original image preview",
                PreviewSourcePath: sourcePath);
        }

        string? note = null;
        if (extension == ".htex")
        {
            string matchingWtex = Path.ChangeExtension(sourcePath, ".Wtex");
            if (!File.Exists(matchingWtex))
            {
                return TexturePreviewResult.Failure(
                    "This HTEX high-resolution stream has no matching WTEX base image to preview.");
            }

            sourcePath = matchingWtex;
            extension = ".wtex";
            note = "HTEX high-resolution stream — showing its matching WTEX base image.";
        }

        if (extension is not (".wtex" or ".dds" or ".tga"))
        {
            return TexturePreviewResult.Failure(
                $"{extension.TrimStart('.').ToUpperInvariant()} preview is not supported.");
        }

        if (!File.Exists(_converterPath))
        {
            return TexturePreviewResult.Failure(
                "Noesis is optional and was not found. Install your own copy under " +
                "Tools\\Noesis or set STO_AZEROTH_NOESIS to Noesis.exe.");
        }

        Directory.CreateDirectory(_cacheDirectory);
        string cacheKey = CreateCacheKey(sourcePath);
        string cachedPngPath = Path.Combine(_cacheDirectory, cacheKey + ".png");
        if (File.Exists(cachedPngPath) && new FileInfo(cachedPngPath).Length > 0)
        {
            return new TexturePreviewResult(
                true,
                cachedPngPath,
                AppendCacheNote(note, true),
                true,
                sourcePath);
        }

        string? temporaryInputPath = null;
        string conversionInputPath = sourcePath;
        string temporaryOutputPath = Path.Combine(
            _cacheDirectory,
            $"{cacheKey}.{Guid.NewGuid():N}.tmp.png");

        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (extension == ".wtex")
            {
                WtexPayload payload = await ExtractWtexPayloadAsync(
                    sourcePath,
                    cacheKey,
                    cancellationToken);
                temporaryInputPath = payload.Path;
                conversionInputPath = payload.Path;
            }

            TexturePreviewResult conversion = await RunConverterAsync(
                conversionInputPath,
                temporaryOutputPath,
                cancellationToken);

            if (!conversion.Success)
                return conversion;

            File.Move(temporaryOutputPath, cachedPngPath, true);
            return new TexturePreviewResult(
                true,
                cachedPngPath,
                AppendCacheNote(note, false),
                false,
                sourcePath);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (InvalidDataException ex)
        {
            return TexturePreviewResult.Failure(ex.Message);
        }
        catch (Exception ex)
        {
            return TexturePreviewResult.Failure($"Preview conversion failed: {ex.Message}");
        }
        finally
        {
            DeleteTemporaryFile(temporaryInputPath);
            DeleteTemporaryFile(temporaryOutputPath);
        }
    }

    private async Task<TexturePreviewResult> RunConverterAsync(
        string inputPath,
        string outputPath,
        CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = _converterPath,
            WorkingDirectory = Path.GetDirectoryName(_converterPath)!,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        startInfo.ArgumentList.Add("?cmode");
        startInfo.ArgumentList.Add(inputPath);
        startInfo.ArgumentList.Add(outputPath);

        using var process = new Process { StartInfo = startInfo };
        if (!process.Start())
            return TexturePreviewResult.Failure("The texture preview converter could not be started.");

        Task<string> standardOutputTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        Task<string> standardErrorTask = process.StandardError.ReadToEndAsync(cancellationToken);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));

        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            TryStopProcess(process);
            if (cancellationToken.IsCancellationRequested)
                throw;

            return TexturePreviewResult.Failure(
                "Preview conversion timed out after 30 seconds.");
        }

        string standardOutput = await standardOutputTask;
        string standardError = await standardErrorTask;
        if (File.Exists(outputPath) && new FileInfo(outputPath).Length > 0)
            return new TexturePreviewResult(true, outputPath, "Converted preview");

        string converterMessage = string.Join(
            " ",
            new[] { standardError.Trim(), standardOutput.Trim() }
                .Where(value => !string.IsNullOrWhiteSpace(value)));

        if (converterMessage.Length > 240)
            converterMessage = converterMessage[..240] + "…";

        return TexturePreviewResult.Failure(
            string.IsNullOrWhiteSpace(converterMessage)
                ? "The texture converter could not decode this file."
                : $"The texture converter could not decode this file: {converterMessage}");
    }

    private async Task<WtexPayload> ExtractWtexPayloadAsync(
        string sourcePath,
        string cacheKey,
        CancellationToken cancellationToken)
    {
        await using var input = new FileStream(
            sourcePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            131072,
            FileOptions.Asynchronous | FileOptions.SequentialScan);

        if (input.Length < 12)
            throw new InvalidDataException("The WTEX file is too small to contain a texture.");

        byte[] header = new byte[4];
        await input.ReadExactlyAsync(header, cancellationToken);
        int payloadOffset = BitConverter.ToInt32(header, 0);
        if (payloadOffset < 4 || payloadOffset > input.Length - 4)
            throw new InvalidDataException("The WTEX payload offset is invalid.");

        input.Position = payloadOffset;
        byte[] signature = new byte[4];
        await input.ReadExactlyAsync(signature, cancellationToken);
        input.Position = payloadOffset;

        string payloadExtension = signature.AsSpan(0, 4).SequenceEqual("DDS "u8)
            ? ".dds"
            : signature[0] == (byte)'H' && signature[1] == (byte)'x'
                ? ".crn"
                : throw new InvalidDataException(
                    "The WTEX file does not contain a recognized DDS or CRN texture payload.");

        string temporaryPath = Path.Combine(
            _cacheDirectory,
            $"{cacheKey}.{Guid.NewGuid():N}{payloadExtension}");
        await using var output = new FileStream(
            temporaryPath,
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None,
            131072,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        await input.CopyToAsync(output, cancellationToken);
        return new WtexPayload(temporaryPath);
    }

    private static string CreateCacheKey(string sourcePath)
    {
        var info = new FileInfo(sourcePath);
        string identity = string.Join(
            "|",
            Path.GetFullPath(sourcePath).ToUpperInvariant(),
            info.Length,
            info.LastWriteTimeUtc.Ticks);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
    }

    private static string AppendCacheNote(string? note, bool cacheHit)
    {
        string status = cacheHit ? "Cached converted preview" : "Converted preview";
        return string.IsNullOrWhiteSpace(note) ? status : $"{note} {status}.";
    }

    private static void TryStopProcess(Process process)
    {
        try
        {
            if (!process.HasExited)
                process.Kill(true);
        }
        catch
        {
            // The process already exited or could not be terminated.
        }
    }

    private static void DeleteTemporaryFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return;

        try
        {
            File.Delete(path);
        }
        catch
        {
            // A later cache cleanup can remove an abandoned temporary file.
        }
    }

    private sealed record WtexPayload(string Path);
}
