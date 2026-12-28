using System.Windows;
using VoiceDash.App.Services;
using VoiceDash.Core;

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
        Follows.Text = settings.FollowUp ?? (Policies.Current.WakeWord && Core.FollowUp.IsOn(null, Policies.Current.Profile))
            ? $"For {settings.FollowUpSeconds} seconds after it answers you out loud, VoiceDash also takes a question without the wake word, and shows a countdown. Then it only answers, pauses music or turns the sound down; anything else needs the wake word. A question goes to Claude like any other, so other people talking then could be sent too, although VoiceDash ignores what doesn't look like a question. Say “stop” to end it, or turn it off in Settings."
            : "VoiceDash can also take a follow-up question without the wake word for a few seconds after it answers. That's off; you can turn it on in Settings.";
        Where.Text = $"In {AppPaths.Folder}, for your Windows account only.";
    }

    private void Accept_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
