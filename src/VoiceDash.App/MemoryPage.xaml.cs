using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using VoiceDash.App.Features;
using VoiceDash.App.Services;

namespace VoiceDash.App;

/// <summary>What VoiceDash was asked to remember: search, forget, tidy and export.</summary>
public partial class MemoryPage : UserControl
{
    public MemoryPage()
    {
        InitializeComponent();
        IsVisibleChanged += (_, _) => { if (IsVisible) _ = Center?.Notebook.RefreshAsync(About.Text); };
    }

    private CommandCenter? Center => DataContext as CommandCenter;

    private void Search_Click(object sender, RoutedEventArgs e) => _ = Center?.Notebook.RefreshAsync(About.Text);
    private void About_KeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) Search_Click(sender, e); }
    private void Tidy_Click(object sender, RoutedEventArgs e) => _ = Center?.Tidy.RunAsync();

    private void Forget_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is MemoryRow row) _ = Center?.Notebook.ForgetAsync([row.Note]);
    }

    private void Folder_Click(object sender, RoutedEventArgs e) { if (Center is { } center) center.Opener.Folder(center.Notebook.Root); }

    private void Choose_Click(object sender, RoutedEventArgs e)
    {
        var pick = new OpenFolderDialog { Title = "Where to keep the notes. Those you have now stay in the old folder." };
        if (pick.ShowDialog(Window.GetWindow(this)) == true) Center?.Notebook.Choose(pick.FolderName);
    }

    private async void Export_Click(object sender, RoutedEventArgs e)
    {
        var pick = new SaveFileDialog { Filter = "Zip|*.zip", FileName = "VoiceDash memory.zip", Title = "The export isn't encrypted" };
        if (Center is not { } center || pick.ShowDialog(Window.GetWindow(this)) != true) return;
        try { await center.Notebook.ExportAsync(pick.FileName); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppPaths.LogError("Exporting memory", ex);
            MessageBox.Show(Window.GetWindow(this), "Couldn't write the file: " + ex.Message, "Export", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
