using Microsoft.Win32;
using HelixToolkit.SharpDX.Utilities;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;

namespace STOAzerothStudio;

public partial class MainWindow : Window
{
    private readonly ObservableCollection<AssetRecord> _visibleAssets = new();
    private readonly List<AssetRecord> _allAssets = new();
    private readonly MsetDecompilerService _msetDecompiler;
    private readonly TexturePreviewService _texturePreviewService = new();
    private readonly TextureLibrarySettings _settings;
    private CancellationTokenSource? _assetPreviewCancellation;
    private SharpDxModelViewportService? _gpuViewport;

    private string _selectedCategory = "All Assets";
    private string? _loadedMsetPath;
    private bool _isGpuViewportActive;
    private bool _suppressModelLodSelection;
    private int _selectedMsetModelIndex;
    private readonly Dictionary<string, Model3DGroup> _convertedModelCache =
        new(StringComparer.OrdinalIgnoreCase);

    public MainWindow()
    {
        InitializeComponent();

        _settings = TextureLibrarySettingsStore.Load();
        AssetFolderTextBox.Text = _settings.AssetDirectory;

        _msetDecompiler =
            new MsetDecompilerService(AppContext.BaseDirectory);

        try
        {
            _gpuViewport = new SharpDxModelViewportService();
            GpuModelViewport.EffectsManager = _gpuViewport.EffectsManager;
            GpuModelViewport.RenderExceptionOccurred +=
                GpuModelViewport_RenderExceptionOccurred;
        }
        catch
        {
            _gpuViewport = null;
            ActivateClassicViewport();
        }

        AssetListView.ItemsSource = _visibleAssets;
        ApplyThemePresentation();

        Loaded += (_, _) =>
        {
            if (Directory.Exists(AssetFolderTextBox.Text))
            {
                ScanAssets();
            }
        };
    }


    private void TitleBar_MouseLeftButtonDown(
        object sender,
        MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            ToggleWindowState();
            return;
        }

        if (e.LeftButton == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private void MinimizeWindow_Click(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState.Minimized;
    }

    private void MaximizeRestoreWindow_Click(object sender, RoutedEventArgs e)
    {
        ToggleWindowState();
    }

    private void CloseWindow_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void ToggleWindowState()
    {
        WindowState = WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;
    }

    private void ThemeToggleButton_Click(object sender, RoutedEventArgs e)
    {
        StudioTheme nextTheme = StudioThemeManager.Current switch
        {
            StudioTheme.Federation => StudioTheme.Kdf,
            StudioTheme.Kdf => StudioTheme.Romulan,
            _ => StudioTheme.Federation
        };

        StudioThemeManager.Apply(nextTheme);
        ApplyThemePresentation();

        StatusTextBlock.Text = nextTheme switch
        {
            StudioTheme.Kdf => "KDF tactical console active",
            StudioTheme.Romulan => "Romulan command console active",
            _ => "L-CARS theme active"
        };
    }

    private void ApplyThemePresentation()
    {
        StudioTheme theme = StudioThemeManager.Current;
        bool isConsoleTheme = theme != StudioTheme.Federation;
        bool isRomulan = theme == StudioTheme.Romulan;

        Title = theme switch
        {
            StudioTheme.Kdf => "STO Asset Studio — KDF Console — Studio Roop",
            StudioTheme.Romulan => "STO Asset Studio — Romulan Console — Studio Roop",
            _ => "STO Asset Studio — L-CARS — Studio Roop"
        };
        WindowHeadingTextBlock.Text = theme switch
        {
            StudioTheme.Kdf => "  •  KDF DATABASE  •  BY STUDIO ROOP",
            StudioTheme.Romulan => "  •  ROMULAN DATABASE  •  BY STUDIO ROOP",
            _ => "  •  L-CARS DATABASE  •  BY STUDIO ROOP"
        };
        InterfaceNameTextBlock.Text = theme switch
        {
            StudioTheme.Kdf => "KDF",
            StudioTheme.Romulan => "ROM",
            _ => "L-CARS"
        };
        string localViewportImage = theme switch
        {
            StudioTheme.Kdf => "/STOAzerothStudio;component/Assets/Kdf_Emblem.png",
            StudioTheme.Romulan => "/STOAzerothStudio;component/Assets/Romulan_Emblem.png",
            _ => "/STOAzerothStudio;component/Assets/Ufp_Emblem_Lcars.png"
        };
        string publicViewportImage = theme switch
        {
            StudioTheme.Kdf => "/STOAzerothStudio;component/Assets/Public/Warrior_Tactical_Emblem.png",
            StudioTheme.Romulan => "/STOAzerothStudio;component/Assets/Public/Emerald_Command_Emblem.png",
            _ => "/STOAzerothStudio;component/Assets/Public/Alliance_Navigation_Emblem.png"
        };
        BitmapImage? localViewportLogo =
            LoadOptionalResourceImage(localViewportImage);
        BitmapImage? publicViewportLogo =
            LoadOptionalResourceImage(publicViewportImage);
        bool usingPublicLogo =
            localViewportLogo is null && publicViewportLogo is not null;
        BitmapImage? interfaceLogo = isRomulan
            ? localViewportLogo ?? publicViewportLogo
            : usingPublicLogo
                ? publicViewportLogo
                : null;
        InterfaceLogoImage.Source = interfaceLogo;
        InterfaceLogoImage.Visibility = interfaceLogo is null
            ? Visibility.Collapsed
            : Visibility.Visible;
        InterfaceNameTextBlock.Visibility = interfaceLogo is not null
            ? Visibility.Collapsed
            : Visibility.Visible;
        DatabaseNameTextBlock.Text = theme switch
        {
            StudioTheme.Kdf => "TACTICAL CONTROL NETWORK",
            StudioTheme.Romulan => "REPUBLIC COMMAND NETWORK",
            _ => "LCARS 47 DATABASE"
        };
        FactionNameTextBlock.Text = theme switch
        {
            StudioTheme.Kdf => "KDF TACTICAL COMMAND",
            StudioTheme.Romulan => "ROMULAN COMMAND",
            _ => "UNITED FEDERATION OF PLANETS"
        };

        string backdropImage = theme switch
        {
            StudioTheme.Kdf => "/STOAzerothStudio;component/Assets/Kdf_Control_Screen.png",
            StudioTheme.Romulan => "/STOAzerothStudio;component/Assets/Romulan_Console_Frame.png",
            _ => "/STOAzerothStudio;component/Assets/Ufp_Emblem_Lcars.png"
        };
        BitmapImage? viewportLogo = localViewportLogo ?? publicViewportLogo;
        EmptyViewportLogo.Source = viewportLogo;
        EmptyViewportLogo.Visibility = viewportLogo is null
            ? Visibility.Collapsed
            : Visibility.Visible;
        EmptyViewportFallback.Visibility = viewportLogo is null
            ? Visibility.Visible
            : Visibility.Collapsed;
        EmptyViewportLogo.Width = usingPublicLogo
            ? 225
            : theme switch
            {
                StudioTheme.Kdf => 220,
                StudioTheme.Romulan => 140,
                _ => 300
            };
        EmptyViewportLogo.Height = usingPublicLogo
            ? 225
            : theme switch
            {
                StudioTheme.Kdf => 220,
                StudioTheme.Romulan => 140,
                _ => 230
            };
        BitmapImage? romulanConsole = isRomulan
            ? LoadOptionalResourceImage(
                "/STOAzerothStudio;component/Assets/Romulan_Console_Frame.png")
            : null;
        RomulanViewportConsole.Source = romulanConsole;
        RomulanViewportConsole.Visibility = romulanConsole is null
            ? Visibility.Collapsed
            : Visibility.Visible;
        ViewportSubtitleTextBlock.Text = "STO ASSET STUDIO";
        ViewportBrandTextBlock.Text = theme switch
        {
            StudioTheme.Kdf => "KLINGON DEFENSE FORCE  •  BY STUDIO ROOP",
            StudioTheme.Romulan => "ROMULAN REPUBLIC  •  BY STUDIO ROOP",
            _ => "BY STUDIO ROOP"
        };

        BitmapImage? consoleBackdrop = isConsoleTheme
            ? LoadOptionalResourceImage(backdropImage)
            : null;
        ConsoleBackdrop.Source = consoleBackdrop;
        ConsoleBackdrop.Visibility = consoleBackdrop is null
            ? Visibility.Collapsed
            : Visibility.Visible;
        ConsoleFrame.Visibility = isConsoleTheme
            ? Visibility.Visible
            : Visibility.Collapsed;
        ThemeToggleButton.Content = theme switch
        {
            StudioTheme.Kdf => "ROM THEME • 0.5",
            StudioTheme.Romulan => "FED THEME • 0.5",
            _ => "KDF THEME • 0.5"
        };
    }

    private static BitmapImage? LoadOptionalResourceImage(string resourcePath)
    {
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.UriSource = new Uri(
                $"pack://application:,,,{resourcePath}",
                UriKind.Absolute);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (IOException)
        {
            return null;
        }
        catch (NotSupportedException)
        {
            return null;
        }
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Choose the extracted STO folder",
            InitialDirectory = Directory.Exists(AssetFolderTextBox.Text)
                ? AssetFolderTextBox.Text
                : Environment.GetFolderPath(Environment.SpecialFolder.MyComputer)
        };

        if (dialog.ShowDialog() == true)
        {
            AssetFolderTextBox.Text = dialog.FolderName;
            _settings.AssetDirectory = dialog.FolderName;
            TextureLibrarySettingsStore.Save(_settings);
            ScanAssets();
        }
    }

    private void Scan_Click(object sender, RoutedEventArgs e) => ScanAssets();

    private void ScanAssets()
    {
        string root = AssetFolderTextBox.Text.Trim();

        if (!Directory.Exists(root))
        {
            MessageBox.Show($"Folder not found:\n{root}", "STO Asset Studio");
            return;
        }

        StatusTextBlock.Text = "Scanning...";
        _allAssets.Clear();

        try
        {
            foreach (string file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
            {
                var info = new FileInfo(file);
                string relative = Path.GetRelativePath(root, file).Replace('\\', '/');

                _allAssets.Add(new AssetRecord
                {
                    Name = info.Name,
                    FullPath = file,
                    RelativePath = relative,
                    Type = Classify(file),
                    Tags = BuildTags(relative),
                    Size = info.Length
                });
            }

            ApplyFilters();
            StatusTextBlock.Text = $"Indexed {_allAssets.Count:N0} files";
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Scan failed");
            StatusTextBlock.Text = "Scan failed";
        }
    }

    private void SearchTextBox_TextChanged(object sender, TextChangedEventArgs e) => ApplyFilters();

    private void CategoryTree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        _selectedCategory = e.NewValue is TreeViewItem item
            ? item.Header?.ToString() ?? "All Assets"
            : "All Assets";

        ApplyFilters();
    }

    private void ApplyFilters()
    {
        string query = SearchTextBox.Text.Trim();

        IEnumerable<AssetRecord> filtered = _allAssets;

        if (_selectedCategory != "All Assets")
        {
            filtered = _selectedCategory is "Models" or "Textures" or "Sounds" or "Other"
                ? filtered.Where(a => a.Type.Equals(_selectedCategory, StringComparison.OrdinalIgnoreCase))
                : filtered.Where(a => a.Tags.Contains(_selectedCategory, StringComparer.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(query))
        {
            filtered = filtered.Where(a =>
                a.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                a.RelativePath.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                a.Tags.Any(t => t.Contains(query, StringComparison.OrdinalIgnoreCase)));
        }

        _visibleAssets.Clear();
        foreach (AssetRecord asset in filtered.Take(25000))
        {
            _visibleAssets.Add(asset);
        }

        StatusTextBlock.Text = $"Showing {_visibleAssets.Count:N0} of {_allAssets.Count:N0} files";
    }

    private async void AssetListView_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        CancelAssetPreview();

        if (AssetListView.SelectedItem is not AssetRecord asset)
        {
            ClearPreview();
            return;
        }

        DetailsTextBox.Text =
            $"Name: {asset.Name}\n\n" +
            $"Type: {asset.Type}\n" +
            $"Tags: {string.Join(", ", asset.Tags)}\n" +
            $"Size: {asset.Size:N0} bytes\n\n" +
            $"Relative path:\n{asset.RelativePath}\n\n" +
            $"Full path:\n{asset.FullPath}";

        var previewCancellation = new CancellationTokenSource();
        _assetPreviewCancellation = previewCancellation;

        try
        {
            await ShowPreviewAsync(asset, previewCancellation.Token);
        }
        catch (OperationCanceledException) when (previewCancellation.IsCancellationRequested)
        {
            // Selecting a different asset makes this preview obsolete.
        }
        finally
        {
            if (ReferenceEquals(_assetPreviewCancellation, previewCancellation))
                _assetPreviewCancellation = null;

            previewCancellation.Dispose();
        }
    }

    private async Task ShowPreviewAsync(
        AssetRecord asset,
        CancellationToken cancellationToken)
    {
        PreviewImage.Source = null;
        PreviewImage.Visibility = Visibility.Collapsed;
        PreviewPlaceholder.Visibility = Visibility.Visible;
        UpdateViewportEmptyState();

        string ext = Path.GetExtension(asset.FullPath).ToLowerInvariant();

        if (ext is ".png" or ".jpg" or ".jpeg" or ".bmp" or ".gif")
        {
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                DisplayPreviewImage(asset.FullPath);
                StatusTextBlock.Text = $"Previewing {asset.Name}";
                return;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                PreviewPlaceholder.Text = "Image preview failed";
                DetailsTextBox.Text += $"\n\nPreview:\n{ex.Message}";
                StatusTextBlock.Text = "Image preview unavailable";
                return;
            }
        }

        if (ext is ".wtex" or ".htex" or ".dds" or ".tga")
        {
            PreviewPlaceholder.Text = "Preparing texture preview...";
            StatusTextBlock.Text = $"Preparing {asset.Name}...";

            var texture = new TextureReference
            {
                Name = asset.Name,
                FullPath = asset.FullPath,
                RelativePath = asset.RelativePath,
                TextureType = ext.TrimStart('.').ToUpperInvariant(),
                MatchKind = "ASSET BROWSER"
            };

            try
            {
                TexturePreviewResult result = await _texturePreviewService
                    .CreatePreviewAsync(texture, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();

                if (result.Success && !string.IsNullOrWhiteSpace(result.PreviewPath))
                {
                    DisplayPreviewImage(result.PreviewPath);
                    DetailsTextBox.Text +=
                        $"\n\nPreview:\n{result.Message}" +
                        (string.IsNullOrWhiteSpace(result.PreviewSourcePath)
                            ? string.Empty
                            : $"\nSource: {result.PreviewSourcePath}");
                    StatusTextBlock.Text = result.CacheHit
                        ? $"Previewing {asset.Name} (cached)"
                        : $"Preview ready for {asset.Name}";
                    return;
                }

                PreviewPlaceholder.Text = result.Message;
                DetailsTextBox.Text += $"\n\nPreview:\n{result.Message}";
                StatusTextBlock.Text = "Texture preview unavailable";
                return;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                cancellationToken.ThrowIfCancellationRequested();
                PreviewPlaceholder.Text = "Texture preview failed";
                DetailsTextBox.Text += $"\n\nPreview:\n{ex.Message}";
                StatusTextBlock.Text = "Texture preview unavailable";
                return;
            }
        }

        PreviewPlaceholder.Text = ext switch
        {
            ".mset" => "MSET model set\nUse Analyze MSET",
            _ => "No built-in preview for this format"
        };
    }

    private void DisplayPreviewImage(string path)
    {
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.UriSource = new Uri(path, UriKind.Absolute);
        image.EndInit();
        image.Freeze();

        PreviewImage.Source = image;
        PreviewImage.Visibility = Visibility.Visible;
        PreviewPlaceholder.Visibility = Visibility.Collapsed;
        UpdateViewportEmptyState();
    }

    private void CancelAssetPreview()
    {
        _assetPreviewCancellation?.Cancel();
    }

    private void ClearPreview()
    {
        PreviewImage.Source = null;
        PreviewImage.Visibility = Visibility.Collapsed;
        PreviewPlaceholder.Text = "Select an asset";
        PreviewPlaceholder.Visibility = Visibility.Visible;
        DetailsTextBox.Clear();
        UpdateViewportEmptyState();
    }

    private void UpdateViewportEmptyState()
    {
        bool hasImagePreview =
            PreviewImage.Source is not null &&
            PreviewImage.Visibility == Visibility.Visible;

        EmptyViewportVisual.Visibility =
            LoadedModelVisual.Content is null && !hasImagePreview
                ? Visibility.Visible
                : Visibility.Collapsed;
    }

    private void AssetListView_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
        => OpenSelectedFile();

    private void OpenFile_Click(object sender, RoutedEventArgs e) => OpenSelectedFile();

    private void OpenSelectedFile()
    {
        if (AssetListView.SelectedItem is not AssetRecord asset)
        {
            return;
        }

        Process.Start(new ProcessStartInfo(asset.FullPath) { UseShellExecute = true });
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        if (AssetListView.SelectedItem is not AssetRecord asset)
        {
            return;
        }

        Process.Start("explorer.exe", $"/select,\"{asset.FullPath}\"");
    }

    private void CopyPath_Click(object sender, RoutedEventArgs e)
    {
        if (AssetListView.SelectedItem is AssetRecord asset)
        {
            Clipboard.SetText(asset.FullPath);
            StatusTextBlock.Text = "Copied full path";
        }
    }

    private void TextureLibrary_Click(object sender, RoutedEventArgs e)
    {
        var window = new TextureLibraryWindow
        {
            Owner = this
        };

        window.ShowDialog();
    }

    private void Textures_Click(object sender, RoutedEventArgs e)
    {
        if (AssetListView.SelectedItem is not AssetRecord asset)
        {
            MessageBox.Show(
                "Select an MSET asset first.",
                "STO Asset Studio",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        if (!Path.GetExtension(asset.FullPath)
            .Equals(".mset", StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show(
                "Texture lookup currently starts from an .Mset asset.",
                "STO Asset Studio",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        try
        {
            StatusTextBlock.Text = $"Finding textures for {asset.Name}...";

            string assetRoot = AssetFolderTextBox.Text.Trim();

            MsetParseResult mset =
                MsetParser.Parse(asset.FullPath, assetRoot);

            TextureLibrarySettings settings =
                TextureLibrarySettingsStore.Load();

            TextureLibraryIndex index =
                TextureLibraryIndex.Load(settings.ExtractionDirectory);

            if (index.Entries.Count == 0)
            {
                MessageBoxResult configure = MessageBox.Show(
                    "The texture library has not been extracted or indexed yet.\n\n" +
                    "Open Texture Library Setup now?",
                    "Texture Library",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Information);

                if (configure == MessageBoxResult.Yes)
                {
                    var setupWindow = new TextureLibraryWindow
                    {
                        Owner = this
                    };
                    setupWindow.ShowDialog();

                    settings = TextureLibrarySettingsStore.Load();
                    index = TextureLibraryIndex.Load(
                        settings.ExtractionDirectory,
                        force: true);
                }
            }

            IReadOnlyList<TextureReference> textures =
                TextureResolver.FindSuggestions(mset, index);

            var window = new TextureWindow(
                mset,
                index,
                textures,
                _selectedMsetModelIndex)
            {
                Owner = this
            };

            window.ShowDialog();

            if (window.AppliedToModel)
            {
                if (!string.Equals(
                        window.AppliedAssignmentMode,
                        "EXACT BATCH",
                        StringComparison.OrdinalIgnoreCase) &&
                    ModelLodSelector.SelectedItem is ConvertedModelOption option)
                {
                    option.AppliedFamily = window.AppliedTextureName ?? "texture";
                    option.AssignmentStatus = window.AppliedAssignmentMode ?? "APPLIED";
                    ModelLodSelector.Items.Refresh();
                }

                StatusTextBlock.Text =
                    $"Applied {window.AppliedTextureName ?? "texture"} " +
                    $"({window.AppliedAssignmentMode ?? "APPLIED"}) to {asset.Name}";
                return;
            }

            StatusTextBlock.Text = index.Entries.Count == 0
                ? "Texture library is not configured"
                : $"{textures.Count:N0} suggested • {index.Entries.Count:N0} indexed";
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"Textures could not be resolved.\n\n{ex.Message}",
                "Texture Resolver",
                MessageBoxButton.OK,
                MessageBoxImage.Error);

            StatusTextBlock.Text = "Texture lookup failed";
        }
    }

    internal async Task<TextureApplicationResult> ApplyTextureToSelectedModelAsync(
        TextureReference texture,
        string previewPath)
    {
        if (AssetListView.SelectedItem is not AssetRecord asset ||
            !Path.GetExtension(asset.FullPath)
                .Equals(".mset", StringComparison.OrdinalIgnoreCase))
        {
            return TextureApplicationResult.Failure(
                "Select the MSET model that should receive this texture.");
        }

        try
        {
            if (!string.Equals(
                    _loadedMsetPath,
                    asset.FullPath,
                    StringComparison.OrdinalIgnoreCase) ||
                LoadedModelVisual.Content is null)
            {
                StatusTextBlock.Text = $"Loading {asset.Name} for texture preview...";
                PreviewPlaceholder.Text = "Loading model for texture preview...";
                PreviewPlaceholder.Visibility = Visibility.Visible;

                MsetConversionResult conversion = await LoadMsetModelAsync(asset);
                DetailsTextBox.Text +=
                    $"\n\nConverted folder:\n{conversion.OutputFolder}" +
                    $"\n\nOBJ file:\n{conversion.ObjFiles[0]}";
            }

            TextureApplicationResult result = ModelTextureService.ApplyDiffuseTexture(
                LoadedModelVisual.Content,
                previewPath);

            if (_isGpuViewportActive && _gpuViewport is not null)
                result = _gpuViewport.ApplyDiffuseTexture(previewPath);

            if (result.Success)
            {
                ModelTextureAssignmentStore.Save(
                    asset.FullPath,
                    _selectedMsetModelIndex,
                    "MANUAL",
                    texture.Name,
                    new TextureFamilyPreviewPaths(
                        texture.Name,
                        previewPath,
                        null,
                        null,
                        null));
                StatusTextBlock.Text = $"Applied {texture.Name} to {asset.Name}";
                DetailsTextBox.Text +=
                    $"\n\nManual diffuse texture:\n{texture.FullPath}" +
                    $"\n{result.Message}";

                _ = Dispatcher.BeginInvoke(new Action(() =>
                {
                    ZoomLoadedModelExtents();
                }));
            }
            else
            {
                StatusTextBlock.Text = "Texture was not applied";
            }

            return result;
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = "Texture application failed";
            return TextureApplicationResult.Failure(
                $"The model could not be prepared for texturing: {ex.Message}");
        }
    }

    internal async Task<TextureApplicationResult> ApplyTextureFamilyToSelectedModelAsync(
        TextureFamilyMatch family,
        TextureFamilyPreviewPaths previews,
        string assignmentMode)
    {
        if (AssetListView.SelectedItem is not AssetRecord asset ||
            !Path.GetExtension(asset.FullPath)
                .Equals(".mset", StringComparison.OrdinalIgnoreCase))
        {
            return TextureApplicationResult.Failure(
                "Select the MSET model that should receive this texture family.");
        }

        try
        {
            if (!string.Equals(
                    _loadedMsetPath,
                    asset.FullPath,
                    StringComparison.OrdinalIgnoreCase) ||
                LoadedModelVisual.Content is null)
            {
                StatusTextBlock.Text = $"Loading {asset.Name} for automatic texturing...";
                PreviewPlaceholder.Text = "Loading model for automatic texturing...";
                PreviewPlaceholder.Visibility = Visibility.Visible;

                MsetConversionResult conversion = await LoadMsetModelAsync(asset);
                DetailsTextBox.Text +=
                    $"\n\nConverted folder:\n{conversion.OutputFolder}" +
                    $"\n\nOBJ file:\n{conversion.ObjFiles[0]}";
            }

            TextureApplicationResult result = ModelTextureService.ApplyTextureFamily(
                LoadedModelVisual.Content,
                previews);

            if (_isGpuViewportActive && _gpuViewport is not null)
                result = _gpuViewport.ApplyTextureFamily(previews);

            if (result.Success)
            {
                ModelTextureAssignmentStore.Save(
                    asset.FullPath,
                    _selectedMsetModelIndex,
                    assignmentMode,
                    family.BaseName,
                    previews);
                StatusTextBlock.Text = $"Applied {family.BaseName} to {asset.Name}";
                DetailsTextBox.Text +=
                    $"\n\nAutomatic texture family:\n{family.BaseName}" +
                    $"\nExact family name in MSET: {(family.NamedInMset ? "yes" : "no")}" +
                    $"\n{result.Message}";

                _ = Dispatcher.BeginInvoke(new Action(() =>
                {
                    ZoomLoadedModelExtents();
                }));
            }
            else
            {
                StatusTextBlock.Text = "Texture family was not applied";
            }

            return result;
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = "Automatic texture application failed";
            return TextureApplicationResult.Failure(
                $"The model could not be prepared for automatic texturing: {ex.Message}");
        }
    }

    internal TextureApplicationResult ApplyTextureFamilyToModelIndex(
        int modelIndex,
        TextureFamilyMatch family,
        TextureFamilyPreviewPaths previews)
    {
        ConvertedModelOption? option = ModelLodSelector.Items
            .OfType<ConvertedModelOption>()
            .FirstOrDefault(item => item.MetadataIndex == modelIndex);
        if (option is null)
        {
            return TextureApplicationResult.Failure(
                $"Converted model/LOD {modelIndex:N0} is not available.");
        }

        try
        {
            if (!_convertedModelCache.TryGetValue(option.ObjPath, out Model3DGroup? model))
            {
                model = MsetDecompilerService.LoadObj(option.ObjPath);
                _convertedModelCache[option.ObjPath] = model;
            }

            TextureApplicationResult result = ModelTextureService.ApplyTextureFamily(
                model,
                previews);
            if (!result.Success)
                return result;

            option.AppliedFamily = family.BaseName;
            option.AssignmentStatus = "EXACT";
            if (!string.IsNullOrWhiteSpace(_loadedMsetPath))
            {
                ModelTextureAssignmentStore.Save(
                    _loadedMsetPath,
                    modelIndex,
                    "EXACT",
                    family.BaseName,
                    previews);
            }
            ModelLodSelector.Items.Refresh();

            if (ReferenceEquals(LoadedModelVisual.Content, model))
            {
                _ = Dispatcher.BeginInvoke(new Action(() =>
                {
                    ZoomLoadedModelExtents();
                }));
            }

            return result;
        }
        catch (Exception ex)
        {
            return TextureApplicationResult.Failure(
                $"Exact family {family.BaseName} could not be applied: {ex.Message}");
        }
    }

    internal bool ClearSelectedModelTextureAssignment()
    {
        if (string.IsNullOrWhiteSpace(_loadedMsetPath) ||
            ModelLodSelector.SelectedItem is not ConvertedModelOption option)
        {
            return false;
        }

        ModelTextureAssignmentStore.Remove(_loadedMsetPath, option.MetadataIndex);
        _convertedModelCache.Remove(option.ObjPath);
        option.AppliedFamily = null;
        option.AssignmentStatus = "UNASSIGNED";
        ModelLodSelector.Items.Refresh();
        DisplayConvertedModel(option, _loadedMsetPath);
        StatusTextBlock.Text = $"Cleared saved texture assignment for {option.BaseDisplayName}";
        return true;
    }

    internal int ClearAllModelTextureAssignments()
    {
        if (string.IsNullOrWhiteSpace(_loadedMsetPath))
            return 0;

        int removed = ModelTextureAssignmentStore.RemoveAll(_loadedMsetPath);
        ConvertedModelOption? selected = ModelLodSelector.SelectedItem as ConvertedModelOption;
        foreach (ConvertedModelOption option in ModelLodSelector.Items.OfType<ConvertedModelOption>())
        {
            option.AppliedFamily = null;
            option.AssignmentStatus = "UNASSIGNED";
        }

        _convertedModelCache.Clear();
        ModelLodSelector.Items.Refresh();
        if (selected is not null)
            DisplayConvertedModel(selected, _loadedMsetPath);
        StatusTextBlock.Text = $"Cleared {removed:N0} saved assignment(s) for this MSET";
        return removed;
    }

    internal bool ReloadSavedModelTextureAssignments()
    {
        if (string.IsNullOrWhiteSpace(_loadedMsetPath) ||
            ModelLodSelector.SelectedItem is not ConvertedModelOption selected)
        {
            return false;
        }

        foreach (ConvertedModelOption option in ModelLodSelector.Items.OfType<ConvertedModelOption>())
        {
            option.AppliedFamily = null;
            option.AssignmentStatus = "UNASSIGNED";
        }

        _convertedModelCache.Clear();
        ModelLodSelector.Items.Refresh();
        DisplayConvertedModel(selected, _loadedMsetPath);
        StatusTextBlock.Text = "Imported assignment profile restored";
        return true;
    }

    private async Task<MsetConversionResult> LoadMsetModelAsync(AssetRecord asset)
    {
        MsetConversionResult conversion =
            await _msetDecompiler.ConvertToObjAsync(asset.FullPath);

        _convertedModelCache.Clear();

        MsetMaterialMetadata metadata = MsetMaterialMetadataReader.Read(asset.FullPath);
        var options = conversion.ObjFiles
            .Select((objPath, index) =>
            {
                MsetModelMaterialSet? modelMetadata = index < metadata.Models.Count
                    ? metadata.Models[index]
                    : null;
                string displayName = modelMetadata is null
                    ? Path.GetFileNameWithoutExtension(objPath)
                    : $"{modelMetadata.ModelName}  •  LOD {modelMetadata.LodIndex}  •  " +
                      $"{modelMetadata.FaceCount:N0} faces  •  {modelMetadata.AssignmentState}";
                string? rawPath = conversion.RawMeshFiles.FirstOrDefault(path =>
                    path.Equals(objPath + ".raw_3d", StringComparison.OrdinalIgnoreCase));
                return new ConvertedModelOption(index, displayName, objPath, rawPath, modelMetadata);
            })
            .ToArray();

        _suppressModelLodSelection = true;
        ModelLodSelector.ItemsSource = options;
        ModelLodSelector.SelectedIndex = 0;
        ModelLodSelector.Visibility = options.Length > 1
            ? Visibility.Visible
            : Visibility.Collapsed;
        _suppressModelLodSelection = false;

        DisplayConvertedModel(options[0], asset.FullPath);
        _loadedMsetPath = asset.FullPath;

        return conversion;
    }

    private void ModelLodSelector_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressModelLodSelection ||
            ModelLodSelector.SelectedItem is not ConvertedModelOption option ||
            string.IsNullOrWhiteSpace(_loadedMsetPath))
        {
            return;
        }

        try
        {
            DisplayConvertedModel(option, _loadedMsetPath);
            StatusTextBlock.Text = $"Showing {option.DisplayName}";
            DetailsTextBox.Text +=
                $"\n\nSelected converted model / LOD:\n{option.DisplayName}" +
                $"\nOBJ:\n{option.ObjPath}" +
                (string.IsNullOrWhiteSpace(option.RawMeshPath)
                    ? string.Empty
                    : $"\nRaw mesh:\n{option.RawMeshPath}");
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = "Model / LOD switch failed";
            MessageBox.Show(
                $"The selected model / LOD could not be displayed.\n\n{ex.Message}",
                "STO Asset Studio",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    private void DisplayConvertedModel(ConvertedModelOption option, string msetPath)
    {
        bool wasCached = _convertedModelCache.TryGetValue(
            option.ObjPath,
            out Model3DGroup? model);
        if (!wasCached)
        {
            model = MsetDecompilerService.LoadObj(option.ObjPath);
            _convertedModelCache[option.ObjPath] = model;

            SavedModelTextureAssignment? saved = ModelTextureAssignmentStore.Find(
                msetPath,
                option.MetadataIndex);
            if (saved is not null)
            {
                var previews = new TextureFamilyPreviewPaths(
                    saved.Name,
                    saved.DiffusePath,
                    saved.NormalPath,
                    saved.GlowPath,
                    saved.SpecularPath,
                    "Restored from the saved Studio preview assignment.");
                TextureApplicationResult restored = ModelTextureService.ApplyTextureFamily(
                    model,
                    previews);
                if (restored.Success)
                {
                    option.AppliedFamily = saved.Name;
                    option.AssignmentStatus = saved.Mode;
                    ModelLodSelector.Items.Refresh();
                }
            }
        }

        LoadedModelVisual.Content = model!;
        TryLoadGpuModel(model!, msetPath);
        _selectedMsetModelIndex = option.MetadataIndex;

        PreviewImage.Visibility = Visibility.Collapsed;
        PreviewImage.Source = null;
        PreviewPlaceholder.Visibility = Visibility.Collapsed;
        UpdateViewportEmptyState();

        _ = Dispatcher.BeginInvoke(new Action(() =>
        {
            ZoomLoadedModelExtents();
        }));

    }

    private void TryLoadGpuModel(Model3D model, string msetPath)
    {
        if (_gpuViewport is null)
        {
            ActivateClassicViewport();
            return;
        }

        try
        {
            _gpuViewport.LoadModel(model, GpuModelGroup, msetPath);
            GpuModelViewport.EffectsManager = _gpuViewport.EffectsManager;
            GpuModelViewport.Visibility = Visibility.Collapsed;
            ModelViewport.Visibility = Visibility.Visible;
            _isGpuViewportActive = false;

            if (GpuModelViewport.Camera is
                HelixToolkit.Wpf.SharpDX.ProjectionCamera camera)
            {
                camera.Position = new Point3D(18, 18, 18);
                camera.LookDirection = new Vector3D(-18, -18, -18);
                camera.UpDirection = new Vector3D(0, 0, 1);
                camera.NearPlaneDistance = 0.01;
                camera.FarPlaneDistance = 1000000;
            }

            if (_gpuViewport.VertexColorSummary is { } vertexColorSummary)
            {
                DetailsTextBox.Text +=
                    $"\n\nGPU surface data:\n{vertexColorSummary}";
            }
        }
        catch
        {
            ActivateClassicViewport();
        }
    }

    private void ActivateClassicViewport()
    {
        _isGpuViewportActive = false;
        if (GpuModelViewport is not null)
            GpuModelViewport.Visibility = Visibility.Collapsed;
        if (ModelViewport is not null)
            ModelViewport.Visibility = Visibility.Visible;
    }

    private void ZoomLoadedModelExtents()
    {
        if (_isGpuViewportActive &&
            _gpuViewport is not null &&
            !_gpuViewport.ViewBounds.IsEmpty)
        {
            GpuModelViewport.ZoomExtents(_gpuViewport.ViewBounds, 0);
        }
        else
            ModelViewport.ZoomExtents();
    }

    private void GpuModelViewport_RenderExceptionOccurred(
        object? sender,
        RelayExceptionEventArgs e)
    {
        e.Handled = true;
        ActivateClassicViewport();
        StatusTextBlock.Text =
            "GPU viewport unavailable; using the compatible 3D renderer";
    }

    private async void AnalyzeMset_Click(object sender, RoutedEventArgs e)
    {
        if (AssetListView.SelectedItem is not AssetRecord asset)
            return;

        if (!Path.GetExtension(asset.FullPath)
            .Equals(".mset", StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show(
                "Select an .Mset file first.",
                "STO Asset Studio",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        try
        {
            StatusTextBlock.Text = $"Converting {asset.Name}...";
            PreviewPlaceholder.Text = "Converting model...";
            PreviewPlaceholder.Visibility = Visibility.Visible;

            MsetConversionResult conversion = await LoadMsetModelAsync(asset);

            StatusTextBlock.Text =
                $"Loaded {asset.Name}";

            DetailsTextBox.Text +=
                $"\n\nConverted folder:\n{conversion.OutputFolder}" +
                $"\n\nOBJ file:\n{conversion.ObjFiles[0]}" +
                (conversion.RawMeshFiles.Count > 0
                    ? $"\n\nRaw decoded mesh:\n{conversion.RawMeshFiles[0]}"
                    : "\n\nRaw decoded mesh:\nNot produced by the converter.") +
                BuildMaterialStreamDiagnostic(asset.FullPath);
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"The model could not be opened.\n\n{ex.Message}",
                "MSET Model Loader",
                MessageBoxButton.OK,
                MessageBoxImage.Error);

            StatusTextBlock.Text = "Model loading failed";
            PreviewPlaceholder.Text = "Model loading failed";
            PreviewPlaceholder.Visibility = Visibility.Visible;
        }
    }

    private static string BuildMaterialStreamDiagnostic(string msetPath)
    {
        try
        {
            MsetMaterialMetadata metadata = MsetMaterialMetadataReader.Read(msetPath);
            if (metadata.Models.Count == 0)
                return "\n\nMaterial stream diagnostic:\nNo model streams were decoded.";

            var lines = new List<string>
            {
                "",
                "Material stream diagnostic:"
            };

            foreach (MsetModelMaterialSet model in metadata.Models)
            {
                string populated = string.Join(", ", model.Streams
                    .Where(stream => stream.IsPresent)
                    .Select(stream =>
                        $"{stream.Index} ({stream.StoredSize:N0} stored / " +
                        $"{stream.ExpandedSize:N0} decoded bytes @ {stream.RelativeOffset:N0})"));
                string mapping = model.TextureFamilies.Count <= 1
                    ? "single-family mapping"
                    : model.HasMaterialIdStream
                        ? "material-ID stream present; decoder pending"
                        : model.HasSecondaryTextureCoordinates
                            ? "layered UV data; no face-material IDs"
                            : "no face-material IDs";
                lines.Add(
                    $"{model.ModelName}, LOD {model.LodIndex}: " +
                    $"{model.TextureFamilies.Count:N0} material family/families; {mapping}; " +
                    $"streams {populated}.");
            }

            bool hasPendingMaterialIds = metadata.Models.Any(model =>
                model.TextureFamilies.Count > 1 && model.HasMaterialIdStream);
            bool hasLayeredWithoutIds = metadata.Models.Any(model =>
                model.TextureFamilies.Count > 1 && !model.HasMaterialIdStream);
            if (hasLayeredWithoutIds)
            {
                lines.Add(
                    "The MSET stores multiple layer names and may include secondary UVs, but no " +
                    "face-material IDs for these model/LODs. Studio will not fabricate a face split.");
            }
            if (hasPendingMaterialIds)
            {
                lines.Add(
                    "An auxiliary material-ID stream exists, but the converter does not map it to OBJ " +
                    "faces yet. Exact assignment remains disabled until that stream is decoded safely.");
            }
            return string.Join(Environment.NewLine, lines);
        }
        catch (Exception ex) when (
            ex is InvalidDataException or EndOfStreamException or OverflowException)
        {
            return $"\n\nMaterial stream diagnostic:\nUnavailable: {ex.Message}";
        }
    }
    private static string Classify(string file)
    {
        string ext = Path.GetExtension(file).ToLowerInvariant();

        return ext switch
        {
            ".mset" or ".geo" or ".skel" or ".anim" => "Models",
            ".png" or ".jpg" or ".jpeg" or ".bmp" or ".gif" or ".wtex" or ".htex" or ".dds" or ".tga" => "Textures",
            ".wav" or ".ogg" or ".mp3" or ".fsb" => "Sounds",
            _ => "Other"
        };
    }

    private static List<string> BuildTags(string relative)
    {
        string lower = relative.ToLowerInvariant();
        var tags = new List<string>();

        AddTag(tags, lower, "Borg", "borg", "assimilat", "collective", "nanoprobe");
        AddTag(tags, lower, "Ships", "ship", "starship", "shuttle", "cruiser", "escort", "carrier", "cube", "sphere", "warbird");
        AddTag(tags, lower, "Federation", "federation", "starfleet", "enterprise", "_fed", "fed_");
        AddTag(tags, lower, "Klingon", "klingon", "kdf", "birdofprey", "bird_of_prey");
        AddTag(tags, lower, "Romulan", "romulan", "warbird");
        AddTag(tags, lower, "Characters", "character", "costume", "humanoid", "uniform", "head", "body");
        AddTag(tags, lower, "Interiors", "interior", "hallway", "bridge", "room", "engineering", "sickbay");
        AddTag(tags, lower, "Maps", "map", "planet", "ground", "zone");

        return tags;
    }

    private static void AddTag(List<string> tags, string text, string tag, params string[] needles)
    {
        if (needles.Any(text.Contains))
        {
            tags.Add(tag);
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        CancelAssetPreview();

        if (_gpuViewport is not null)
        {
            GpuModelViewport.RenderExceptionOccurred -=
                GpuModelViewport_RenderExceptionOccurred;
            GpuModelViewport.EffectsManager = null;
            _gpuViewport.Dispose();
            _gpuViewport = null;
        }

        base.OnClosed(e);
    }
}

public sealed class AssetRecord
{
    public required string Name { get; init; }
    public required string FullPath { get; init; }
    public required string RelativePath { get; init; }
    public required string Type { get; init; }
    public required List<string> Tags { get; init; }
    public long Size { get; init; }
}

public sealed class ConvertedModelOption
{
    public ConvertedModelOption(
        int metadataIndex,
        string displayName,
        string objPath,
        string? rawMeshPath,
        MsetModelMaterialSet? metadata)
    {
        MetadataIndex = metadataIndex;
        BaseDisplayName = displayName;
        ObjPath = objPath;
        RawMeshPath = rawMeshPath;
        Metadata = metadata;
    }

    public int MetadataIndex { get; }
    public string BaseDisplayName { get; }
    public string ObjPath { get; }
    public string? RawMeshPath { get; }
    public MsetModelMaterialSet? Metadata { get; }
    public string? AppliedFamily { get; set; }
    public string AssignmentStatus { get; set; } = "UNASSIGNED";

    public string DisplayName => string.IsNullOrWhiteSpace(AppliedFamily)
        ? $"{BaseDisplayName}  •  UNASSIGNED"
        : $"{BaseDisplayName}  •  {AssignmentStatus}: {AppliedFamily}";
}
