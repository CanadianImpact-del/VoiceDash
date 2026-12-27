using System.Windows;
using VoiceDash.App.Services;

namespace VoiceDash.App;

/// <summary>What VoiceDash hears, keeps and sends. The microphone stays off until this is accepted.</summary>
public partial class NoticeWindow : Window
{
    public NoticeWindow(AppSettings settings)
    {
        InitializeComponent();
        Hears.Text = Policies.Current.WakeWord
            ? $"Everything said near the microphone, to catch the wake word “{settings.WakeWord}”. What isn't meant for VoiceDash is forgotten at once. With the wake word off in Settings, it only listens after you press Ctrl + Alt + Space, or while it waits for your answer."
            : "Only what you say after pressing Ctrl + Alt + Space, or while it waits for your answer, because the wake word is off.";
        Where.Text = $"In {AppPaths.Folder}, for your Windows account only.";
    }

    private void Accept_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
