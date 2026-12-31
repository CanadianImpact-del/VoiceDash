using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using VoiceDash.App.Features;
using VoiceDash.Core;

namespace VoiceDash.App;

/// <summary>Four small panels under the command center: today's brief, timers and reminders, skills, and memory.</summary>
public partial class DashboardPanels : UserControl
{
    public DashboardPanels()
    {
        InitializeComponent();
        IsVisibleChanged += (_, _) => { if (IsVisible && Center is { } center) { _ = center.Skills.RefreshAsync(); _ = center.Notebook.RefreshAsync(About.Text); } };
    }

    private CommandCenter? Center => DataContext as CommandCenter;

    /// <summary>Two next to each other; a single one gets the whole width.</summary>
    protected override Size MeasureOverride(Size constraint)
    {
        Row.Columns = Row.Children.OfType<UIElement>().Count(c => c.Visibility == Visibility.Visible) == 1 ? 1 : 2;
        return base.MeasureOverride(constraint);
    }

    /// <summary>Called every second while the window shows, for the time that's left.</summary>
    public void Tick()
    {
        if (Center is not { Dashboard.ShowTimersPanel: true } center) return;
        var coming = center.Upcoming;
        if (TimerList.ItemsSource is not IReadOnlyList<ComingUp> now || !now.SequenceEqual(coming)) TimerList.ItemsSource = coming;
        NoTimers.Visibility = coming.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Hide_Click(object sender, RoutedEventArgs e) => Center?.Dashboard.ShowPanel((string)((Button)sender).Tag, false);

    private void Panels_Click(object sender, RoutedEventArgs e)
    {
        if (Center is not { } center) return;
        var menu = new ContextMenu { PlacementTarget = PanelsButton };
        foreach (var (id, title) in Dashboard.Panels)
        {
            var item = new MenuItem { Header = title, IsCheckable = true, IsChecked = center.Dashboard.Shows(id) };
            item.Click += (_, _) => center.Dashboard.ShowPanel(id, item.IsChecked);
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    private void Read_Click(object sender, RoutedEventArgs e) => Center?.HandleTyped("give me my brief");
    private void About_KeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) _ = Center?.Notebook.RefreshAsync(About.Text); }
    private void Open_Click(object sender, RoutedEventArgs e) { if ((sender as FrameworkElement)?.DataContext is BriefLine line) Center?.Opener.Link(line.Link); }

    private void Run_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is SkillRow row) _ = Center?.Starter.RunAsync(row.Skill, "", CommandSource.Typed);
    }
}
