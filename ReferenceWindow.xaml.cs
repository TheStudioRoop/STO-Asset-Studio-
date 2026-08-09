using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Input;
namespace STOAzerothStudio;

public partial class ReferenceWindow : Window
{
    private readonly string _assetRoot;

    public ReferenceWindow(
        string assetName,
        IEnumerable<string> references,
        string assetRoot)
    {
        InitializeComponent();
        WindowTitleBarStyler.Apply(this);

        _assetRoot = assetRoot;

        ReferenceRow[] rows = references
            .Select(reference =>
            {
                string? resolved = ResolveReference(assetRoot, reference);
                string extension = Path.GetExtension(reference).TrimStart('.');

                return new ReferenceRow(
                    resolved is null ? "Missing" : "Found",
                    string.IsNullOrWhiteSpace(extension)
                        ? "Unknown"
                        : extension.ToUpperInvariant(),
                    reference,
                    resolved ?? "(not found)");
            })
            .ToArray();

        HeaderTextBlock.Text = $"{assetName} — {rows.Length} references";
        RootTextBlock.Text = $"Search root: {assetRoot}";
        ReferencesListView.ItemsSource = rows;
    }

    private void CopySelected_Click(object sender, RoutedEventArgs e)
    {
        if (ReferencesListView.SelectedItem is ReferenceRow row)
            Clipboard.SetText(row.Reference);
    }

    private void OpenFile_Click(object sender, RoutedEventArgs e) =>
        OpenSelectedFile();

    private void AnalyzeGeo_Click(object sender, RoutedEventArgs e)
    {
        if (ReferencesListView.SelectedItem is not ReferenceRow row)
            return;

        if (!Path.GetExtension(row.Reference)
            .Equals(".geo", StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show(
                "Select a .Geo reference first.",
                "STO Asset Studio",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        if (!File.Exists(row.ResolvedPath))
        {
            MessageBox.Show(
                "The referenced GEO file could not be found.",
                "STO Asset Studio",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        try
        {
            GeoAnalysisResult result = GeoAnalyzer.Analyze(row.ResolvedPath);

            var window = new GeoAnalysisWindow(result)
            {
                Owner = this
            };

            window.ShowDialog();
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"The GEO file could not be analyzed.\n\n{ex.Message}",
                "GEO Analyzer",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    private void ReferencesListView_MouseDoubleClick(
        object sender,
        MouseButtonEventArgs e)
    {
        OpenSelectedFile();
    }

    private void OpenSelectedFile()
    {
        if (ReferencesListView.SelectedItem is not ReferenceRow row)
            return;

        if (!File.Exists(row.ResolvedPath))
        {
            MessageBox.Show(
                "The referenced file could not be found.",
                "STO Asset Studio",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        Process.Start(new ProcessStartInfo(row.ResolvedPath)
        {
            UseShellExecute = true
        });
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private static string? ResolveReference(string root, string reference)
    {
        string normalized = reference
            .Replace('/', Path.DirectorySeparatorChar)
            .Replace('\\', Path.DirectorySeparatorChar)
            .TrimStart(Path.DirectorySeparatorChar);

        string direct = Path.Combine(root, normalized);
        if (File.Exists(direct))
            return direct;

        string fileName = Path.GetFileName(normalized);
        if (string.IsNullOrWhiteSpace(fileName))
            return null;

        try
        {
            return Directory.EnumerateFiles(
                    root,
                    fileName,
                    SearchOption.AllDirectories)
                .FirstOrDefault();
        }
        catch
        {
            return null;
        }
    }

    private sealed record ReferenceRow(
        string Status,
        string Type,
        string Reference,
        string ResolvedPath);
}
