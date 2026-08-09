using System.Diagnostics;
using System.Text;
using System.Windows;

namespace STOAzerothStudio;

public partial class GeoAnalysisWindow : Window
{
    private readonly GeoAnalysisResult _result;
    private readonly string _overview;

    public GeoAnalysisWindow(GeoAnalysisResult result)
    {
        InitializeComponent();
        WindowTitleBarStyler.Apply(this);

        _result = result;
        _overview = BuildOverview(result);

        TitleTextBlock.Text = result.FileName;
        SummaryTextBlock.Text =
            $"{result.FileSize:N0} bytes • " +
            $"{result.Strings.Count:N0} printable strings";

        OverviewTextBox.Text = _overview;
        HeaderHexTextBox.Text =
            result.HeaderHex +
            Environment.NewLine +
            "ASCII: " +
            result.HeaderAscii;

        StringsListView.ItemsSource = result.Strings
            .Select(s => new StringRow($"0x{s.Offset:X8}", s.Value))
            .ToArray();
    }

    private void CopyOverview_Click(object sender, RoutedEventArgs e) =>
        Clipboard.SetText(_overview);

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        Process.Start("explorer.exe", $"/select,\"{_result.FilePath}\"");
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private static string BuildOverview(GeoAnalysisResult result)
    {
        var builder = new StringBuilder();

        builder.AppendLine($"File: {result.FileName}");
        builder.AppendLine($"Path: {result.FilePath}");
        builder.AppendLine($"Size: {result.FileSize:N0} bytes");
        builder.AppendLine($"SHA-256: {result.Sha256}");
        builder.AppendLine();
        builder.AppendLine("First four bytes:");
        builder.AppendLine($"Little-endian UInt32: {FormatUInt32(result.FirstUInt32LittleEndian)}");
        builder.AppendLine($"Big-endian UInt32: {FormatUInt32(result.FirstUInt32BigEndian)}");
        builder.AppendLine($"ASCII: {result.HeaderAscii[..Math.Min(4, result.HeaderAscii.Length)]}");
        builder.AppendLine();
        builder.AppendLine($"Printable strings: {result.Strings.Count:N0}");
        builder.AppendLine();
        builder.AppendLine("Status:");
        builder.AppendLine("Header and string analysis complete.");
        builder.AppendLine("Vertex/index decoding is the next stage.");

        return builder.ToString();
    }

    private static string FormatUInt32(uint? value) =>
        value.HasValue ? $"0x{value.Value:X8} ({value.Value})" : "Unavailable";

    private sealed record StringRow(string OffsetHex, string Value);
}
