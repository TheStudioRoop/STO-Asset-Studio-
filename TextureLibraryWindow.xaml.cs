using Microsoft.Win32;
using System.IO;
using System.Windows;

namespace STOAzerothStudio;

public partial class TextureLibraryWindow : Window
{
    private readonly TextureExtractionService _extractionService = new();
    private TextureLibrarySettings _settings;
    private CancellationTokenSource? _cancellationTokenSource;

    public TextureLibraryWindow()
    {
        InitializeComponent();
        WindowTitleBarStyler.Apply(this);
        _settings = TextureLibrarySettingsStore.Load();
        ArchiveDirectoryTextBox.Text = _settings.ArchiveDirectory;
        ExtractionDirectoryTextBox.Text = _settings.ExtractionDirectory;
        ToolPathTextBox.Text = _settings.GibbedToolPath;
        RefreshIndexStatus();
    }

    private void BrowseArchives_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Choose the STO piggs folder",
            InitialDirectory = Directory.Exists(ArchiveDirectoryTextBox.Text)
                ? ArchiveDirectoryTextBox.Text
                : Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)
        };

        if (dialog.ShowDialog() == true)
            ArchiveDirectoryTextBox.Text = dialog.FolderName;
    }

    private void BrowseExtraction_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Choose the texture extraction folder",
            InitialDirectory = Directory.Exists(ExtractionDirectoryTextBox.Text)
                ? ExtractionDirectoryTextBox.Text
                : Path.GetPathRoot(Environment.SystemDirectory)
        };

        if (dialog.ShowDialog() == true)
            ExtractionDirectoryTextBox.Text = dialog.FolderName;
    }

    private void BrowseTool_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Choose Gibbed.Cryptic.Unpack.exe",
            Filter = "Gibbed extractor|Gibbed.Cryptic.Unpack.exe|Executable files|*.exe",
            InitialDirectory = Directory.Exists(Path.GetDirectoryName(ToolPathTextBox.Text))
                ? Path.GetDirectoryName(ToolPathTextBox.Text)
                : AppContext.BaseDirectory
        };

        if (dialog.ShowDialog() == true)
            ToolPathTextBox.Text = dialog.FileName;
    }

    private void Validate_Click(object sender, RoutedEventArgs e)
    {
        SaveControls();
        IReadOnlyList<string> problems = _extractionService.Validate(_settings);

        if (problems.Count == 0)
        {
            AppendLog("Validation passed. The three texture archives, output drive, and extractor are ready.");
            StatusTextBlock.Text = "READY TO EXTRACT";
        }
        else
        {
            AppendLog("Validation failed:\n" + string.Join("\n", problems));
            StatusTextBlock.Text = $"{problems.Count} VALIDATION PROBLEM(S)";
        }
    }

    private async void Extract_Click(object sender, RoutedEventArgs e)
    {
        SaveControls();
        IReadOnlyList<string> problems = _extractionService.Validate(_settings);
        if (problems.Count > 0)
        {
            MessageBox.Show(
                string.Join("\n\n", problems),
                "Texture Library Validation",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        SetBusy(true);
        _cancellationTokenSource = new CancellationTokenSource();
        var progress = new Progress<TextureExtractionProgress>(update =>
        {
            ExtractionProgressBar.Value = update.CompletedArchives;
            StatusTextBlock.Text = $"{update.ArchiveName.ToUpperInvariant()} • {update.CompletedArchives}/3";
            AppendLog(update.Message);
        });

        try
        {
            TextureExtractionResult result = await _extractionService.ExtractAsync(
                _settings,
                progress,
                _cancellationTokenSource.Token);

            // Progress<T> posts updates to WPF asynchronously. In the all-skipped
            // resume path the extraction task can finish synchronously, so let the
            // queued archive updates drain before applying the final READY state.
            await Task.Yield();

            TextureLibraryIndex index = TextureLibraryIndex.Load(
                _settings.ExtractionDirectory,
                force: true);

            ExtractionProgressBar.Value = 3;
            StatusTextBlock.Text = $"READY • {index.Entries.Count:N0} TEXTURES INDEXED";
            AppendLog(
                $"Extraction finished. {result.ExtractedArchives} extracted, " +
                $"{result.SkippedArchives} skipped, {index.Entries.Count:N0} textures indexed.");
        }
        catch (OperationCanceledException)
        {
            StatusTextBlock.Text = "EXTRACTION CANCELLED";
            AppendLog("Extraction was cancelled. Completed archives remain resumable.");
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = "EXTRACTION FAILED";
            AppendLog("Extraction failed: " + ex.Message);
            MessageBox.Show(ex.Message, "Texture Extraction", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _cancellationTokenSource?.Dispose();
            _cancellationTokenSource = null;
            SetBusy(false);
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
        => _cancellationTokenSource?.Cancel();

    private void Reindex_Click(object sender, RoutedEventArgs e)
    {
        SaveControls();

        try
        {
            TextureLibraryIndex index = TextureLibraryIndex.Load(
                _settings.ExtractionDirectory,
                force: true);
            StatusTextBlock.Text = $"READY • {index.Entries.Count:N0} TEXTURES INDEXED";
            AppendLog($"Index rebuilt with {index.Entries.Count:N0} texture files.");
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = "INDEX FAILED";
            AppendLog("Index failed: " + ex.Message);
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void SaveControls()
    {
        _settings.ArchiveDirectory = ArchiveDirectoryTextBox.Text.Trim();
        _settings.ExtractionDirectory = ExtractionDirectoryTextBox.Text.Trim();
        _settings.GibbedToolPath = ToolPathTextBox.Text.Trim();
        TextureLibrarySettingsStore.Save(_settings);
    }

    private void SetBusy(bool busy)
    {
        ValidateButton.IsEnabled = !busy;
        ExtractButton.IsEnabled = !busy;
        ReindexButton.IsEnabled = !busy;
        CancelButton.IsEnabled = busy;
        ExtractionProgressBar.IsIndeterminate = busy;
    }

    private void RefreshIndexStatus()
    {
        try
        {
            TextureLibraryIndex index = TextureLibraryIndex.Load(_settings.ExtractionDirectory);
            StatusTextBlock.Text = index.Entries.Count == 0
                ? "NOT CONFIGURED"
                : $"READY • {index.Entries.Count:N0} TEXTURES INDEXED";
        }
        catch
        {
            StatusTextBlock.Text = "NOT CONFIGURED";
        }
    }

    private void AppendLog(string message)
    {
        if (string.IsNullOrWhiteSpace(message))
            return;

        LogTextBox.AppendText($"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}");
        LogTextBox.ScrollToEnd();
    }
}
