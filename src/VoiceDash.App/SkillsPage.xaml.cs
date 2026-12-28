using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App;

/// <summary>The skills there are, what each may do, and a switch for each.</summary>
public partial class SkillsPage : UserControl
{
    public SkillsPage()
    {
        InitializeComponent();
        IsVisibleChanged += (_, _) => { if (IsVisible) _ = Center?.RefreshSkillsAsync(); };
    }

    private CommandCenter? Center => DataContext as CommandCenter;

    private void Run_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is SkillRow row) _ = Center?.RunSkillAsync(row.Skill, "", CommandSource.Typed);
    }

    private void Folder_Click(object sender, RoutedEventArgs e) =>
        Processes.Start(new ProcessStartInfo(Directory.CreateDirectory(CommandCenter.SkillsFolder).FullName) { UseShellExecute = true });
}
