using System.Diagnostics;
using System.IO;

namespace STOAzerothStudio;

public sealed record TextureExtractionProgress(
    string ArchiveName,
    string Message,
    int CompletedArchives,
    int TotalArchives);

public sealed record TextureExtractionResult(
    int ExtractedArchives,
    int SkippedArchives,
    string OutputDirectory);

public sealed class TextureExtractionService
{
    private static readonly string[] ArchiveNames =
    {
        "texture.hogg",
        "texture2.hogg",
        "texture3.hogg"
    };

    private const long RequiredFreeBytes = 100L * 1024 * 1024 * 1024;

    public IReadOnlyList<string> Validate(TextureLibrarySettings settings)
    {
        var problems = new List<string>();

        if (!File.Exists(settings.GibbedToolPath))
            problems.Add($"Gibbed extractor not found: {settings.GibbedToolPath}");

        if (!Directory.Exists(settings.ArchiveDirectory))
        {
            problems.Add($"STO archive folder not found: {settings.ArchiveDirectory}");
        }
        else
        {
            foreach (string archiveName in ArchiveNames)
            {
                string archivePath = Path.Combine(settings.ArchiveDirectory, archiveName);
                if (!File.Exists(archivePath))
                    problems.Add($"Archive not found: {archivePath}");
            }
        }

        try
        {
            string fullOutput = Path.GetFullPath(settings.ExtractionDirectory);
            string? driveRoot = Path.GetPathRoot(fullOutput);
            if (string.IsNullOrWhiteSpace(driveRoot))
            {
                problems.Add("The extraction folder does not have a valid drive.");
            }
            else
            {
                var drive = new DriveInfo(driveRoot);
                if (drive.AvailableFreeSpace < RequiredFreeBytes)
                {
                    problems.Add(
                        $"At least 100 GB free is required. " +
                        $"Available: {drive.AvailableFreeSpace / 1024d / 1024d / 1024d:N1} GB.");
                }
            }
        }
        catch (Exception ex)
        {
            problems.Add($"The extraction folder is invalid: {ex.Message}");
        }

        return problems;
    }

    public async Task<TextureExtractionResult> ExtractAsync(
        TextureLibrarySettings settings,
        IProgress<TextureExtractionProgress>? progress,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<string> problems = Validate(settings);
        if (problems.Count > 0)
            throw new InvalidOperationException(string.Join(Environment.NewLine, problems));

        Directory.CreateDirectory(settings.ExtractionDirectory);

        int extracted = 0;
        int skipped = 0;
        int completed = 0;

        foreach (string archiveName in ArchiveNames)
        {
            cancellationToken.ThrowIfCancellationRequested();

            string archivePath = Path.Combine(settings.ArchiveDirectory, archiveName);
            string outputPath = Path.Combine(
                settings.ExtractionDirectory,
                Path.GetFileNameWithoutExtension(archiveName));
            string signature = GetArchiveSignature(archivePath);

            if (settings.CompletedArchives.TryGetValue(archiveName, out string? saved) &&
                string.Equals(saved, signature, StringComparison.Ordinal) &&
                Directory.Exists(outputPath) &&
                Directory.EnumerateFileSystemEntries(outputPath).Any())
            {
                skipped++;
                completed++;
                progress?.Report(new TextureExtractionProgress(
                    archiveName,
                    "Already extracted; skipping.",
                    completed,
                    ArchiveNames.Length));
                continue;
            }

            Directory.CreateDirectory(outputPath);
            progress?.Report(new TextureExtractionProgress(
                archiveName,
                $"Extracting {archiveName}...",
                completed,
                ArchiveNames.Length));

            await RunExtractorAsync(
                settings.GibbedToolPath,
                archivePath,
                outputPath,
                line => progress?.Report(new TextureExtractionProgress(
                    archiveName,
                    line,
                    completed,
                    ArchiveNames.Length)),
                cancellationToken);

            if (!Directory.EnumerateFileSystemEntries(outputPath).Any())
            {
                throw new InvalidOperationException(
                    $"{archiveName} completed without creating output files.");
            }

            settings.CompletedArchives[archiveName] = signature;
            TextureLibrarySettingsStore.Save(settings);
            extracted++;
            completed++;

            progress?.Report(new TextureExtractionProgress(
                archiveName,
                $"Completed {archiveName}.",
                completed,
                ArchiveNames.Length));
        }

        TextureLibraryIndex.Invalidate();
        return new TextureExtractionResult(extracted, skipped, settings.ExtractionDirectory);
    }

    private static async Task RunExtractorAsync(
        string executable,
        string archivePath,
        string outputPath,
        Action<string> report,
        CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = executable,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetDirectoryName(executable) ?? AppContext.BaseDirectory
        };

        startInfo.ArgumentList.Add("-v");
        startInfo.ArgumentList.Add(archivePath);
        startInfo.ArgumentList.Add(outputPath);

        using var process = new Process
        {
            StartInfo = startInfo,
            EnableRaisingEvents = true
        };

        // A texture archive can contain tens of thousands of files. Posting every
        // filename to WPF overwhelms the dispatcher and makes a completed extractor
        // look frozen while the UI replays its progress queue. Keep the full output
        // in the extraction folders, but sample console progress for the on-screen log.
        var outputLock = new object();
        int outputLineCount = 0;
        string? lastOutputLine = null;
        string? lastReportedLine = null;

        void HandleOutput(string? line)
        {
            if (string.IsNullOrWhiteSpace(line))
                return;

            bool shouldReport;
            lock (outputLock)
            {
                outputLineCount++;
                lastOutputLine = line;
                shouldReport = outputLineCount == 1 || outputLineCount % 250 == 0;
                if (shouldReport)
                    lastReportedLine = line;
            }

            if (shouldReport)
                report(line);
        }

        process.OutputDataReceived += (_, eventArgs) => HandleOutput(eventArgs.Data);
        process.ErrorDataReceived += (_, eventArgs) => HandleOutput(eventArgs.Data);

        if (!process.Start())
            throw new InvalidOperationException("The Gibbed extractor did not start.");

        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        using CancellationTokenRegistration registration = cancellationToken.Register(() =>
        {
            try
            {
                if (!process.HasExited)
                    process.Kill(true);
            }
            catch
            {
                // The process may have completed while cancellation was requested.
            }
        });

        await process.WaitForExitAsync(cancellationToken);
        process.WaitForExit(); // Ensure redirected output events have drained.

        string? finalOutputLine;
        lock (outputLock)
        {
            finalOutputLine = string.Equals(
                lastOutputLine,
                lastReportedLine,
                StringComparison.Ordinal)
                ? null
                : lastOutputLine;
        }

        if (!string.IsNullOrWhiteSpace(finalOutputLine))
            report(finalOutputLine);

        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"Gibbed extractor exited with code {process.ExitCode}.");
        }
    }

    private static string GetArchiveSignature(string archivePath)
    {
        var info = new FileInfo(archivePath);
        return $"{info.Length}:{info.LastWriteTimeUtc.Ticks}";
    }
}
