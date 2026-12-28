using System.Diagnostics;
using System.Windows;
using Microsoft.Win32;
using VoiceDash.Core;

namespace VoiceDash.App;

public partial class AddAppWindow : Window
{
    public AddAppWindow() => InitializeComponent();

    public AppEntry? Result { get; private set; }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Choose an app or shortcut",
            Filter = "Apps and shortcuts (*.exe;*.lnk)|*.exe;*.lnk|All files (*.*)|*.*",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu),
            DereferenceLinks = false, // keep the shortcut itself, so its arguments are kept
        };
        if (dialog.ShowDialog(this) != true) return;

        PathBox.Text = dialog.FileName;
        if (string.IsNullOrWhiteSpace(NameBox.Text)) NameBox.Text = FriendlyName(dialog.FileName);
    }

    private static string FriendlyName(string path)
    {
        if (path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            var description = FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim();
            if (!string.IsNullOrWhiteSpace(description) && description.Length <= 40) return description;
        }
        return Path.GetFileNameWithoutExtension(path);
    }

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        var path = PathBox.Text.Trim().Trim('"');
        var name = NameBox.Text.Trim();

        if (path.Length == 0) { Warn("Choose the app or shortcut to open."); return; }
        if (TextNormalizer.Normalize(name).Length == 0) { Warn("Give it a name you can say."); return; }

        var isWeb = Uri.TryCreate(path, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" or "ms-settings";
        var expanded = Environment.ExpandEnvironmentVariables(path);
        if (!isWeb && !File.Exists(expanded) && !Directory.Exists(expanded))
        {
            Warn("That file or folder doesn't exist.");
            return;
        }

        var aliases = AliasBox.Text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(a => TextNormalizer.Normalize(a).Length > 0)
            .ToList();

        Result = new AppEntry(name, path, aliases);
        DialogResult = true;
    }

    private void Warn(string message) => MessageBox.Show(this, message, "Add an app", MessageBoxButton.OK, MessageBoxImage.Warning);
}
