using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using VoiceDash.App.Services;

namespace VoiceDash.App;

/// <summary>What VoiceDash was asked to remember: search, forget, tidy and export.</summary>
public partial class MemoryPage : UserControl
{
    public MemoryPage()
    {
        InitializeComponent();
        IsVisibleChanged += (_, _) => { if (IsVisible) _ = Center?.RefreshMemoryAsync(About.Text); };
    }

    private CommandCenter? Center => DataContext as CommandCenter;

    private void Search_Click(object sender, RoutedEventArgs e) => _ = Center?.RefreshMemoryAsync(About.Text);
    private void About_KeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) Search_Click(sender, e); }
    private void Tidy_Click(object sender, RoutedEventArgs e) => _ = Center?.TidyAsync();

    private void Forget_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is MemoryRow row) _ = Center?.ForgetAsync([row.Note]);
    }

    private void Folder_Click(object sender, RoutedEventArgs e)
    {
        if (Center is { } center) Processes.Start(new ProcessStartInfo(Directory.CreateDirectory(center.MemoryRoot).FullName) { UseShellExecute = true });
    }

    private void Choose_Click(object sender, RoutedEventArgs e)
    {
        var pick = new OpenFolderDialog { Title = "Where to keep the notes. Those you have now stay in the old folder." };
        if (pick.ShowDialog(Window.GetWindow(this)) == true) Center?.ChooseMemoryFolder(pick.FolderName);
    }

    private async void Export_Click(object sender, RoutedEventArgs e)
    {
        var pick = new SaveFileDialog { Filter = "Zip|*.zip", FileName = "VoiceDash memory.zip", Title = "The export isn't encrypted" };
        if (Center is not { } center || pick.ShowDialog(Window.GetWindow(this)) != true) return;
        try { await center.ExportMemoryAsync(pick.FileName); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppPaths.LogError("Exporting memory", ex);
            MessageBox.Show(Window.GetWindow(this), "Couldn't write the file: " + ex.Message, "Export", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
