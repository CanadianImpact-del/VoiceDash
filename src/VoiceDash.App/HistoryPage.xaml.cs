using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App;

/// <summary>Questions and answers that were kept: on or off, how long, search, delete and export.</summary>
public partial class HistoryPage : UserControl
{
    public HistoryPage()
    {
        InitializeComponent();
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible || Center is not { } center) return;
            Days.Text = center.ConversationDays.ToString();
            _ = center.RefreshConversationsAsync(About.Text);
        };
    }

    private CommandCenter? Center => DataContext as CommandCenter;

    private void On_Click(object sender, RoutedEventArgs e)
    {
        if (Center is not { } center) return;
        bool on = !center.ConversationsOn;
        if (on && MessageBox.Show(Window.GetWindow(this),
                "VoiceDash will keep the questions you ask it out loud, and the answers: the words, the time and which model answered. " +
                $"They're in its encrypted database on this PC, for {center.ConversationDays} days, and nowhere else. It never keeps sound, what you type, questions about web pages, or anything that looks like a password or key.\n\n" +
                "When you ask the same thing again and the answer can't have changed, you get the old one. You can delete any of it here, or switch on “Don't save this conversation” at any time.\n\nTurn it on?",
                "Keep questions and answers", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) on = false;
        if (on != center.ConversationsOn) center.TurnConversations(on);
        On.GetBindingExpression(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty)?.UpdateTarget();
        _ = center.RefreshConversationsAsync(About.Text);
    }

    private void Days_LostFocus(object sender, RoutedEventArgs e)
    {
        if (Center is not { } center) return;
        if (int.TryParse(Days.Text.Trim(), out var days) && days is >= 1 and <= Conversations.MostDays && days != center.ConversationDays) center.ConversationDays = days;
        Days.Text = center.ConversationDays.ToString();
    }

    private void Search_Click(object sender, RoutedEventArgs e) => _ = Center?.RefreshConversationsAsync(About.Text);
    private void About_KeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) Search_Click(sender, e); }
    private void Clear_Click(object sender, RoutedEventArgs e) => _ = Center?.ClearConversationsAsync();

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is ExchangeRow row) _ = Center?.DeleteExchangeAsync(row);
    }

    private async void Export_Click(object sender, RoutedEventArgs e)
    {
        var pick = new SaveFileDialog { Filter = "JSON|*.json", FileName = "VoiceDash history.json", Title = "The export isn't encrypted" };
        if (Center is not { } center || pick.ShowDialog(Window.GetWindow(this)) != true) return;
        try { await center.ExportConversationsAsync(pick.FileName); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppPaths.LogError("Exporting the history", ex);
            MessageBox.Show(Window.GetWindow(this), "Couldn't write the file: " + ex.Message, "Export", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
