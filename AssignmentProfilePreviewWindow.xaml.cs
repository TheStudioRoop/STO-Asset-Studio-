using System.Windows;
using System.IO;

namespace STOAzerothStudio;

public partial class AssignmentProfilePreviewWindow : Window
{
    private readonly string _thumbnailDirectory;

    public AssignmentProfilePreviewWindow(AssignmentProfileInspection inspection)
    {
        InitializeComponent();
        WindowTitleBarStyler.Apply(this);
        AssignmentListView.ItemsSource = inspection.Items;
        SummaryTextBlock.Text =
            $"Profile: {inspection.ProfileMsetName}  →  Target: {inspection.TargetMsetName}\n" +
            $"Add {inspection.AddCount:N0}  •  Replace {inspection.ReplaceCount:N0}  •  " +
            $"Skip {inspection.SkipCount:N0}";
        WarningTextBlock.Text = inspection.Warnings.Count == 0
            ? "Only validated items will be imported. Extracted game assets will not be modified."
            : string.Join("\n", inspection.Warnings);
        ImportButton.IsEnabled = inspection.CanImport;
        _thumbnailDirectory = inspection.ThumbnailDirectory;
    }

    private void Import_Click(object sender, RoutedEventArgs e) => DialogResult = true;

    protected override void OnClosed(EventArgs e)
    {
        AssignmentListView.ItemsSource = null;
        try
        {
            if (Directory.Exists(_thumbnailDirectory))
                Directory.Delete(_thumbnailDirectory, true);
        }
        catch
        {
            // A later inspection-cache cleanup can remove locked thumbnails.
        }

        base.OnClosed(e);
    }
}
