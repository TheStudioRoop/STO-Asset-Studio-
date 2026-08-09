using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace STOAzerothStudio;

public partial class TextureWindow : Window
{
    private readonly TextureLibraryIndex _index;
    private readonly IReadOnlyList<TextureReference> _suggestions;
    private readonly MsetParseResult _mset;
    private readonly TextureFamilyMatch? _bestFamily;
    private readonly IReadOnlyList<TextureFamilyMatch> _declaredFamilies;
    private readonly bool _isExactAssignment;
    private readonly ObservableCollection<TextureReference> _visibleTextures = new();
    private readonly TexturePreviewService _previewService = new();
    private CancellationTokenSource? _previewCancellation;
    private bool _isExactBatchRunning;
    private TexturePreviewResult? _selectedPreviewResult;
    private string? _selectedPreviewTexturePath;

    public bool AppliedToModel { get; private set; }
    public string? AppliedTextureName { get; private set; }
    public string? AppliedAssignmentMode { get; private set; }

    public TextureWindow(
        MsetParseResult mset,
        TextureLibraryIndex index,
        IReadOnlyList<TextureReference> suggestions,
        int displayedModelIndex = 0)
    {
        InitializeComponent();
        WindowTitleBarStyler.Apply(this);
        _mset = mset;
        _index = index;
        _suggestions = suggestions;
        _declaredFamilies = TextureFamilyResolver.FindDeclared(mset, index.Entries);
        MsetModelMaterialSet? displayedModel = displayedModelIndex >= 0 &&
            displayedModelIndex < mset.MaterialMetadata.Models.Count
                ? mset.MaterialMetadata.Models[displayedModelIndex]
                : mset.MaterialMetadata.Models.FirstOrDefault();
        string? exactFamilyName = displayedModel is { HasExactSingleFamily: true }
            ? TextureFamilyResolver.GetFamilyBaseName(
                displayedModel.TextureFamilies.First())
            : null;
        TextureFamilyMatch? exactFamily = string.IsNullOrWhiteSpace(exactFamilyName)
            ? null
            : _declaredFamilies.FirstOrDefault(family =>
                family.CanApply &&
                family.BaseName.Equals(exactFamilyName, StringComparison.OrdinalIgnoreCase));
        _bestFamily = exactFamily ?? TextureFamilyResolver.FindBest(mset, suggestions);
        _isExactAssignment = exactFamily is not null;
        string assetName = mset.AssetName;
        HeadingTextBlock.Text = $"TEXTURES — {assetName}";
        TextureListView.ItemsSource = _visibleTextures;
        AutoApplyFamilyButton.IsEnabled = _bestFamily is not null;
        AutoApplyFamilyButton.Content = _isExactAssignment
            ? "AUTO-APPLY EXACT FAMILY"
            : "AUTO-APPLY BEST FAMILY (HEURISTIC)";
        AutoApplyFamilyButton.ToolTip = _bestFamily is null
            ? "No complete suggested texture family was found."
            : BuildAutoApplyToolTip(_bestFamily);
        int exactBatchCount = GetExactBatchCandidates().Count;
        ApplyAllExactFamiliesButton.IsEnabled = exactBatchCount > 0;
        ApplyAllExactFamiliesButton.ToolTip = exactBatchCount > 0
            ? $"Apply indexed texture families to {exactBatchCount:N0} exactly assignable model/LOD entries."
            : "No model/LOD has both one exact family and an indexed diffuse channel.";
        TextureDetailsTextBox.Text = BuildMaterialReport();
        ApplyFilter();
    }

    private void TextureSearchTextBox_TextChanged(object sender, TextChangedEventArgs e)
        => ApplyFilter();

    private void ClearSearch_Click(object sender, RoutedEventArgs e)
    {
        TextureSearchTextBox.Clear();
        TextureSearchTextBox.Focus();
    }

    private void ClearSelectedAssignment_Click(object sender, RoutedEventArgs e)
    {
        if (_isExactBatchRunning)
            return;

        if (Owner is MainWindow mainWindow &&
            mainWindow.ClearSelectedModelTextureAssignment())
        {
            TextureDetailsTextBox.Text = BuildMaterialReport() +
                "\n\nSaved assignment cleared for the selected model/LOD. " +
                "The extracted texture files were not modified.";
            StatusTextBlock.Text = "Selected model/LOD assignment cleared";
        }
    }

    private void ClearAllAssignments_Click(object sender, RoutedEventArgs e)
    {
        if (_isExactBatchRunning || Owner is not MainWindow mainWindow)
            return;

        MessageBoxResult confirmation = MessageBox.Show(
            "Clear every saved preview assignment for this MSET?\n\n" +
            "Extracted game assets and texture files will not be modified.",
            "Clear MSET Assignments",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (confirmation != MessageBoxResult.Yes)
            return;

        int removed = mainWindow.ClearAllModelTextureAssignments();
        TextureDetailsTextBox.Text = BuildMaterialReport() +
            $"\n\nCleared {removed:N0} saved assignment(s) for this MSET. " +
            "The extracted texture files were not modified.";
        StatusTextBlock.Text = $"Cleared {removed:N0} saved MSET assignment(s)";
    }

    private async void ExportAssignmentProfile_Click(object sender, RoutedEventArgs e)
    {
        if (_isExactBatchRunning)
            return;

        var dialog = new SaveFileDialog
        {
            Title = "Export MSET Preview Assignment Profile",
            Filter = "STO assignment profile (*.stoassign.json)|*.stoassign.json|JSON files (*.json)|*.json",
            FileName = Path.GetFileNameWithoutExtension(_mset.FilePath) + ".stoassign.json",
            AddExtension = true,
            OverwritePrompt = true
        };
        if (dialog.ShowDialog(this) != true)
            return;

        try
        {
            StatusTextBlock.Text = "Exporting self-contained assignment profile...";
            int exported = await Task.Run(() =>
                ModelTextureAssignmentStore.ExportProfile(_mset.FilePath, dialog.FileName));
            StatusTextBlock.Text = $"Exported {exported:N0} assignment(s)";
            TextureDetailsTextBox.Text +=
                $"\n\nPROFILE EXPORT\nAssignments: {exported:N0}\nFile:\n{dialog.FileName}";
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"The assignment profile could not be exported.\n\n{ex.Message}",
                "Profile Export",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    private async void ImportAssignmentProfile_Click(object sender, RoutedEventArgs e)
    {
        if (_isExactBatchRunning || Owner is not MainWindow mainWindow)
            return;

        var dialog = new OpenFileDialog
        {
            Title = "Import MSET Preview Assignment Profile",
            Filter = "STO assignment profile (*.stoassign.json)|*.stoassign.json|JSON files (*.json)|*.json",
            CheckFileExists = true,
            Multiselect = false
        };
        if (dialog.ShowDialog(this) != true)
            return;

        try
        {
            StatusTextBlock.Text = "Validating assignment profile...";
            AssignmentProfileInspection inspection = await Task.Run(() =>
                ModelTextureAssignmentStore.InspectProfile(_mset.FilePath, dialog.FileName));
            var previewWindow = new AssignmentProfilePreviewWindow(inspection)
            {
                Owner = this
            };
            if (previewWindow.ShowDialog() != true)
            {
                StatusTextBlock.Text = "Profile import cancelled";
                return;
            }

            StatusTextBlock.Text = "Importing assignment profile...";
            int imported = await Task.Run(() =>
                ModelTextureAssignmentStore.ImportProfile(_mset.FilePath, dialog.FileName));
            mainWindow.ReloadSavedModelTextureAssignments();
            StatusTextBlock.Text = $"Imported {imported:N0} assignment(s)";
            TextureDetailsTextBox.Text = BuildMaterialReport() +
                $"\n\nPROFILE IMPORT\nAssignments: {imported:N0}\nFile:\n{dialog.FileName}";
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"The assignment profile could not be imported.\n\n{ex.Message}",
                "Profile Import",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    private void ApplyFilter()
    {
        string query = TextureSearchTextBox.Text.Trim();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        IEnumerable<TextureReference> results;

        if (string.IsNullOrWhiteSpace(query))
        {
            results = _suggestions.Concat(TextureResolver.Search(_index, "", 25000));
        }
        else
        {
            IEnumerable<TextureReference> matchingSuggestions = _suggestions.Where(texture =>
                Matches(texture, query));
            results = matchingSuggestions.Concat(TextureResolver.Search(_index, query, 25000));
        }

        _visibleTextures.Clear();
        foreach (TextureReference texture in results)
        {
            if (seen.Add(texture.FullPath))
                _visibleTextures.Add(texture);

            if (_visibleTextures.Count >= 25000)
                break;
        }

        if (_index.Entries.Count == 0)
        {
            StatusTextBlock.Text =
                "Texture library is empty. Open TEXTURE LIBRARY in the main window to configure extraction.";
        }
        else
        {
            StatusTextBlock.Text =
                $"Showing {_visibleTextures.Count:N0} • {_suggestions.Count:N0} suggested • " +
                $"{_index.Entries.Count:N0} indexed";
            if (_mset.MaterialFamilies.Count > 0)
            {
                int readyFamilies = _declaredFamilies.Count(family => family.CanApply);
                StatusTextBlock.Text +=
                    $" | {readyFamilies:N0}/{_mset.MaterialFamilies.Count:N0} " +
                    "declared MSET material(s) image-ready";
            }
        }
    }

    private static bool Matches(TextureReference texture, string query) =>
        texture.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
        texture.RelativePath.Contains(query, StringComparison.OrdinalIgnoreCase) ||
        texture.TextureType.Contains(query, StringComparison.OrdinalIgnoreCase) ||
        texture.MatchKind.Contains(query, StringComparison.OrdinalIgnoreCase);

    private async void TextureListView_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _previewCancellation?.Cancel();
        _previewCancellation?.Dispose();
        _previewCancellation = new CancellationTokenSource();
        CancellationToken cancellationToken = _previewCancellation.Token;
        _selectedPreviewResult = null;
        _selectedPreviewTexturePath = null;

        PreviewImage.Source = null;

        if (TextureListView.SelectedItem is not TextureReference texture)
        {
            PreviewTextBlock.Text = "Select a texture";
            PreviewTextBlock.Visibility = Visibility.Visible;
            TextureDetailsTextBox.Text = BuildMaterialReport();
            return;
        }

        var info = new FileInfo(texture.FullPath);
        TextureDetailsTextBox.Text = BuildMaterialReport() +
            "\n\nSELECTED TEXTURE\n" +
            $"Name: {texture.Name}\n\n" +
            $"Match: {texture.MatchKind}\n" +
            $"Type: {texture.TextureType}\n" +
            $"Extension: {info.Extension}\n" +
            $"Size: {(info.Exists ? info.Length : 0):N0} bytes\n\n" +
            $"Path:\n{texture.FullPath}";

        try
        {
            PreviewTextBlock.Text = "Preparing preview…";
            PreviewTextBlock.Visibility = Visibility.Visible;

            TexturePreviewResult result = await _previewService.CreatePreviewAsync(
                texture,
                cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();

            if (TextureListView.SelectedItem is not TextureReference selected ||
                !string.Equals(selected.FullPath, texture.FullPath, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            TextureDetailsTextBox.Text += $"\n\nPreview: {result.Message}";
            if (!result.Success || string.IsNullOrWhiteSpace(result.PreviewPath))
            {
                PreviewTextBlock.Text = result.Message;
                PreviewTextBlock.Visibility = Visibility.Visible;
                return;
            }

            _selectedPreviewResult = result;
            _selectedPreviewTexturePath = texture.FullPath;

            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.UriSource = new Uri(result.PreviewPath);
            image.EndInit();
            image.Freeze();
            PreviewImage.Source = image;
            PreviewTextBlock.Visibility = Visibility.Collapsed;
        }
        catch (OperationCanceledException)
        {
            // A newer selection replaced this preview request.
        }
        catch (Exception ex)
        {
            PreviewTextBlock.Text = $"Preview failed\n{ex.Message}";
            PreviewTextBlock.Visibility = Visibility.Visible;
        }
    }

    private async void ApplyToModel_Click(object sender, RoutedEventArgs e)
    {
        if (TextureListView.SelectedItem is not TextureReference texture)
        {
            PreviewTextBlock.Text = "Select a texture first.";
            PreviewTextBlock.Visibility = Visibility.Visible;
            return;
        }

        if (_selectedPreviewResult is not { Success: true } preview ||
            string.IsNullOrWhiteSpace(preview.PreviewPath) ||
            !string.Equals(
                _selectedPreviewTexturePath,
                texture.FullPath,
                StringComparison.OrdinalIgnoreCase))
        {
            PreviewTextBlock.Text = "Wait for the selected texture preview to finish.";
            PreviewTextBlock.Visibility = Visibility.Visible;
            return;
        }

        if (Owner is not MainWindow mainWindow)
        {
            PreviewTextBlock.Text = "The model window is not available.";
            PreviewTextBlock.Visibility = Visibility.Visible;
            return;
        }

        try
        {
            PreviewTextBlock.Text = "Loading model and applying texture…";
            PreviewTextBlock.Visibility = Visibility.Visible;

            TextureApplicationResult result = await mainWindow.ApplyTextureToSelectedModelAsync(
                texture,
                preview.PreviewPath);

            if (!result.Success)
            {
                TextureDetailsTextBox.Text += $"\n\nModel: {result.Message}";
                PreviewTextBlock.Text = result.Message;
                PreviewTextBlock.Visibility = Visibility.Visible;
                return;
            }

            AppliedToModel = true;
            AppliedTextureName = texture.Name;
            AppliedAssignmentMode = "MANUAL";
            DialogResult = true;
        }
        catch (Exception ex)
        {
            PreviewTextBlock.Text = $"Texture application failed\n{ex.Message}";
            PreviewTextBlock.Visibility = Visibility.Visible;
        }
    }

    private async void AutoApplyFamily_Click(object sender, RoutedEventArgs e)
    {
        if (_bestFamily is not { } family)
        {
            PreviewTextBlock.Text = "No suggested diffuse texture family is available for this MSET.";
            PreviewTextBlock.Visibility = Visibility.Visible;
            return;
        }

        if (Owner is not MainWindow mainWindow)
        {
            PreviewTextBlock.Text = "The model window is not available.";
            PreviewTextBlock.Visibility = Visibility.Visible;
            return;
        }

        AutoApplyFamilyButton.IsEnabled = false;
        _previewCancellation?.Cancel();
        _previewCancellation?.Dispose();
        _previewCancellation = new CancellationTokenSource();
        CancellationToken cancellationToken = _previewCancellation.Token;

        try
        {
            PreviewTextBlock.Text = $"Preparing {family.BaseName}...";
            PreviewTextBlock.Visibility = Visibility.Visible;

            TextureFamilyPreviewPaths previews = await PrepareFamilyPreviewsAsync(
                family,
                cancellationToken);

            if (string.IsNullOrWhiteSpace(previews.DiffusePath))
            {
                PreviewTextBlock.Text = "The best family diffuse texture could not be converted.";
                PreviewTextBlock.Visibility = Visibility.Visible;
                return;
            }

            PreviewTextBlock.Text = "Loading model and applying texture family...";
            TextureApplicationResult result = await mainWindow.ApplyTextureFamilyToSelectedModelAsync(
                family,
                previews,
                _isExactAssignment ? "EXACT" : "HEURISTIC");

            if (!result.Success)
            {
                TextureDetailsTextBox.Text += $"\n\nModel: {result.Message}";
                PreviewTextBlock.Text = result.Message;
                PreviewTextBlock.Visibility = Visibility.Visible;
                return;
            }

            AppliedToModel = true;
            AppliedTextureName = family.BaseName;
            AppliedAssignmentMode = _isExactAssignment ? "EXACT" : "HEURISTIC";
            DialogResult = true;
        }
        catch (OperationCanceledException)
        {
            PreviewTextBlock.Text = "Automatic texture application was cancelled.";
            PreviewTextBlock.Visibility = Visibility.Visible;
        }
        catch (Exception ex)
        {
            PreviewTextBlock.Text = $"Automatic texture application failed\n{ex.Message}";
            PreviewTextBlock.Visibility = Visibility.Visible;
        }
        finally
        {
            AutoApplyFamilyButton.IsEnabled = _bestFamily is not null;
        }
    }

    private async void ApplyAllExactFamilies_Click(object sender, RoutedEventArgs e)
    {
        if (_isExactBatchRunning)
        {
            _previewCancellation?.Cancel();
            ApplyAllExactFamiliesButton.IsEnabled = false;
            ApplyAllExactFamiliesButton.Content = "CANCELLING...";
            return;
        }

        if (Owner is not MainWindow mainWindow)
            return;

        IReadOnlyList<(int Index, TextureFamilyMatch Family)> candidates =
            GetExactBatchCandidates();
        if (candidates.Count == 0)
        {
            PreviewTextBlock.Text = "No safely assignable model/LOD has an indexed diffuse family.";
            PreviewTextBlock.Visibility = Visibility.Visible;
            return;
        }

        _isExactBatchRunning = true;
        ApplyAllExactFamiliesButton.IsEnabled = true;
        ApplyAllExactFamiliesButton.Content = "CANCEL BATCH";
        AutoApplyFamilyButton.IsEnabled = false;
        _previewCancellation?.Cancel();
        _previewCancellation?.Dispose();
        _previewCancellation = new CancellationTokenSource();
        CancellationToken cancellationToken = _previewCancellation.Token;
        int applied = 0;
        int processed = 0;
        var failures = new List<string>();
        BatchProgressBar.Maximum = candidates.Count;
        BatchProgressBar.Value = 0;
        BatchProgressBar.Visibility = Visibility.Visible;
        StatusTextBlock.Text = $"Applying exact families: 0 / {candidates.Count:N0}";

        try
        {
            var prepared = new Dictionary<string, TextureFamilyPreviewPaths>(
                StringComparer.OrdinalIgnoreCase);
            foreach ((int index, TextureFamilyMatch family) in candidates)
            {
                cancellationToken.ThrowIfCancellationRequested();
                PreviewTextBlock.Text =
                    $"Applying exact family {processed + 1:N0} of {candidates.Count:N0}...";
                PreviewTextBlock.Visibility = Visibility.Visible;

                if (!prepared.TryGetValue(family.BaseName, out TextureFamilyPreviewPaths? previews))
                {
                    previews = await PrepareFamilyPreviewsAsync(family, cancellationToken);
                    prepared[family.BaseName] = previews;
                }

                if (string.IsNullOrWhiteSpace(previews.DiffusePath))
                {
                    failures.Add($"{family.BaseName}: diffuse preview unavailable");
                    processed++;
                    BatchProgressBar.Value = processed;
                    StatusTextBlock.Text =
                        $"Applying exact families: {processed:N0} / {candidates.Count:N0}";
                    continue;
                }

                TextureApplicationResult result = mainWindow.ApplyTextureFamilyToModelIndex(
                    index,
                    family,
                    previews);
                if (result.Success)
                    applied++;
                else
                    failures.Add($"{family.BaseName}: {result.Message}");
                processed++;
                BatchProgressBar.Value = processed;
                StatusTextBlock.Text =
                    $"Applying exact families: {processed:N0} / {candidates.Count:N0}";
            }

            int ambiguous = _mset.MaterialMetadata.Models.Count(model =>
                model.TextureFamilies.Count > 1);
            AppliedToModel = applied > 0;
            AppliedTextureName = $"{applied:N0} exact model/LOD family/families";
            AppliedAssignmentMode = "EXACT BATCH";
            TextureDetailsTextBox.Text +=
                $"\n\nBATCH EXACT RESULT\nApplied: {applied:N0}\n" +
                $"Skipped ambiguous: {ambiguous:N0}\nFailed: {failures.Count:N0}" +
                (failures.Count == 0 ? string.Empty : $"\n{string.Join("\n", failures)}");

            if (applied > 0)
                DialogResult = true;
        }
        catch (OperationCanceledException)
        {
            AppliedToModel = applied > 0;
            AppliedTextureName = $"{applied:N0} exact model/LOD family/families";
            AppliedAssignmentMode = "EXACT BATCH";
            PreviewTextBlock.Text =
                $"Batch cancelled after {processed:N0} of {candidates.Count:N0}. " +
                $"{applied:N0} completed assignment(s) were preserved.";
            PreviewTextBlock.Visibility = Visibility.Visible;
            TextureDetailsTextBox.Text +=
                $"\n\nBATCH CANCELLED\nProcessed: {processed:N0} of {candidates.Count:N0}\n" +
                $"Applied and preserved: {applied:N0}\nFailed: {failures.Count:N0}";
            StatusTextBlock.Text =
                $"Batch cancelled • {applied:N0} completed assignment(s) preserved";
        }
        finally
        {
            _isExactBatchRunning = false;
            BatchProgressBar.Visibility = Visibility.Collapsed;
            ApplyAllExactFamiliesButton.Content = "APPLY EXACT FAMILIES TO ALL LODS";
            ApplyAllExactFamiliesButton.IsEnabled = GetExactBatchCandidates().Count > 0;
            AutoApplyFamilyButton.IsEnabled = _bestFamily is not null;
        }
    }

    private IReadOnlyList<(int Index, TextureFamilyMatch Family)> GetExactBatchCandidates()
    {
        var candidates = new List<(int, TextureFamilyMatch)>();
        for (int index = 0; index < _mset.MaterialMetadata.Models.Count; index++)
        {
            MsetModelMaterialSet model = _mset.MaterialMetadata.Models[index];
            if (!model.HasExactSingleFamily)
                continue;

            string baseName = TextureFamilyResolver.GetFamilyBaseName(
                model.TextureFamilies.First());
            TextureFamilyMatch? family = _declaredFamilies.FirstOrDefault(item =>
                item.CanApply &&
                item.BaseName.Equals(baseName, StringComparison.OrdinalIgnoreCase));
            if (family is not null)
                candidates.Add((index, family));
        }

        return candidates;
    }

    private async Task<TextureFamilyPreviewPaths> PrepareFamilyPreviewsAsync(
        TextureFamilyMatch family,
        CancellationToken cancellationToken)
    {
        async Task<string?> PrepareAsync(TextureReference? texture)
        {
            if (texture is null)
                return null;

            TexturePreviewResult result = await _previewService.CreatePreviewAsync(
                texture,
                cancellationToken);
            return result.Success ? result.PreviewPath : null;
        }

        string? diffusePath = await PrepareAsync(family.Diffuse);
        string? normalPath = await PrepareAsync(family.Normal);
        string? glowPath = await PrepareAsync(family.Glow);
        string? specularPath = await PrepareAsync(family.Specular);

        return new TextureFamilyPreviewPaths(
            family.BaseName,
            diffusePath,
            normalPath,
            glowPath,
            specularPath,
            BuildMaterialAssignmentNote(family));
    }

    private string BuildAutoApplyToolTip(TextureFamilyMatch family)
    {
        int unresolvedSlots = _declaredFamilies.Count(item => item.ChannelCount == 0);
        string slotNote = unresolvedSlots == 0
            ? string.Empty
            : $"; {unresolvedSlots:N0} declared slot(s) have no indexed image channels";

        string mode = _isExactAssignment
            ? "Exact single-family MSET assignment"
            : "Heuristic preview; face-level assignment is unresolved";
        return $"{mode}: apply {family.BaseName} ({family.ChannelCount} matched channels){slotNote}.";
    }

    private string BuildMaterialReport()
    {
        if (_declaredFamilies.Count == 0)
            return "MSET MATERIALS\nNo readable material-family declarations were found.";

        var lines = new List<string>
        {
            "MSET MATERIALS",
            _bestFamily is null
                ? "AUTO MODE - no applicable diffuse family"
                : _isExactAssignment
                    ? $"AUTO MODE - exact: {_bestFamily.BaseName}"
                    : $"AUTO MODE - heuristic preview: {_bestFamily.BaseName}"
        };

        foreach (TextureFamilyMatch family in _declaredFamilies)
        {
            string state = family.CanApply
                ? "READY"
                : family.ChannelCount == 0
                    ? "NO IMAGE CHANNELS"
                    : "NO DIFFUSE CHANNEL";
            lines.Add($"{state} - {family.BaseName} ({family.ChannelSummary})");
        }

        if (_mset.MaterialMetadata.Models.Count > 0)
        {
            lines.Add(string.Empty);
            lines.Add("MODEL / LOD ASSIGNMENT PLAN");
            foreach (MsetModelMaterialSet model in _mset.MaterialMetadata.Models)
            {
                string families = model.TextureFamilies.Count == 0
                    ? "none declared"
                    : string.Join(", ", model.TextureFamilies);
                string mappingEvidence = model.TextureFamilies.Count <= 1
                    ? string.Empty
                    : model.HasMaterialIdStream
                        ? "; material-ID stream present, decoder pending"
                        : model.HasSecondaryTextureCoordinates
                            ? "; secondary UV layer, no face IDs"
                            : "; no face IDs";
                lines.Add(
                    $"{model.AssignmentState} - {model.ModelName}, LOD {model.LodIndex}: " +
                    $"{families} ({model.FaceCount:N0} faces{mappingEvidence})");
            }

            int exactModels = _mset.MaterialMetadata.Models.Count(model => model.HasExactSingleFamily);
            int layeredModels = _mset.MaterialMetadata.Models.Count(model =>
                model.TextureFamilies.Count > 1 &&
                model.HasSecondaryTextureCoordinates &&
                !model.HasMaterialIdStream);
            int pendingIdModels = _mset.MaterialMetadata.Models.Count(model =>
                model.TextureFamilies.Count > 1 && model.HasMaterialIdStream);
            int unresolvedModels = _mset.MaterialMetadata.Models.Count(model =>
                model.TextureFamilies.Count > 1 &&
                !model.HasSecondaryTextureCoordinates &&
                !model.HasMaterialIdStream);
            lines.Add(
                $"Safe exact assignments: {exactModels:N0}; layered without face IDs: {layeredModels:N0}; " +
                $"material-ID decoder pending: {pendingIdModels:N0}; unresolved: {unresolvedModels:N0}.");
        }

        if (_mset.MaterialMetadata.Models.Any(model =>
            model.TextureFamilies.Count > 1 && !model.HasMaterialIdStream))
        {
            lines.Add(
                "This MSET declares multiple texture layers but does not contain face-material IDs " +
                "for them. Studio can preview the primary diffuse family, but will not invent a face split.");
        }

        if (_mset.MaterialMetadata.Models.Any(model =>
            model.TextureFamilies.Count > 1 && model.HasMaterialIdStream))
        {
            lines.Add(
                "A material-ID stream is present for one or more model/LODs, but the current converter " +
                "does not decode it into OBJ material groups. Studio leaves those assignments pending.");
        }

        if (_declaredFamilies.Any(family => !family.CanApply))
        {
            lines.Add(
                "Declared slots without an indexed diffuse channel remain unapplied; Studio will not " +
                "fabricate a texture or blend for them.");
        }

        return string.Join("\n", lines);
    }

    private string? BuildMaterialAssignmentNote(TextureFamilyMatch appliedFamily)
    {
        if (_declaredFamilies.Count <= 1)
            return null;

        string[] unresolved = _declaredFamilies
            .Where(family => !family.CanApply)
            .Select(family => family.BaseName)
            .ToArray();
        string[] otherResolved = _declaredFamilies
            .Where(family =>
                family.CanApply &&
                !family.BaseName.Equals(
                    appliedFamily.BaseName,
                    StringComparison.OrdinalIgnoreCase))
            .Select(family => family.BaseName)
            .ToArray();

        var notes = new List<string>();
        if (unresolved.Length > 0)
        {
            notes.Add(
                $"Declared material slot(s) {string.Join(", ", unresolved)} have no " +
                "indexed diffuse family and were not fabricated as a blend.");
        }

        if (otherResolved.Length > 0)
        {
            notes.Add(
                $"Other resolved material family/families {string.Join(", ", otherResolved)} " +
                "cannot be assigned by face with the current OBJ export.");
        }

        return notes.Count == 0 ? null : string.Join(" ", notes);
    }

    protected override void OnClosed(EventArgs e)
    {
        _previewCancellation?.Cancel();
        _previewCancellation?.Dispose();
        base.OnClosed(e);
    }

    private void TextureListView_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        => OpenSelectedTexture();

    private void OpenTextureFile_Click(object sender, RoutedEventArgs e)
        => OpenSelectedTexture();

    private void OpenSelectedTexture()
    {
        if (TextureListView.SelectedItem is not TextureReference texture ||
            !File.Exists(texture.FullPath))
            return;

        Process.Start(new ProcessStartInfo(texture.FullPath) { UseShellExecute = true });
    }

    private void OpenTextureFolder_Click(object sender, RoutedEventArgs e)
    {
        if (TextureListView.SelectedItem is not TextureReference texture)
            return;

        Process.Start("explorer.exe", $"/select,\"{texture.FullPath}\"");
    }
}
