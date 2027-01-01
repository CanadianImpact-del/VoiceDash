using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using VoiceDash.App.Features;

namespace VoiceDash.App;

/// <summary>What was found, on numbered cards in the middle of the dashboard, and one of them large or to read.</summary>
public partial class CardsPanel : UserControl
{
    private const double Narrowest = 150, NarrowestText = 215, Widest = 430, MostInARow = 3, ScrollBar = 12;
    private const double LowWithPicture = 245; // below this, there's only room for the picture and the title

    public static readonly DependencyProperty CardWidthProperty = DependencyProperty.Register(nameof(CardWidth), typeof(double), typeof(CardsPanel), new PropertyMetadata(Narrowest));
    public static readonly DependencyProperty CardHeightProperty = DependencyProperty.Register(nameof(CardHeight), typeof(double), typeof(CardsPanel), new PropertyMetadata(Narrowest));

    public static readonly DependencyProperty SummaryProperty = DependencyProperty.Register(nameof(Summary), typeof(Visibility), typeof(CardsPanel), new PropertyMetadata(Visibility.Visible));

    public double CardWidth { get => (double)GetValue(CardWidthProperty); set => SetValue(CardWidthProperty, value); }
    public double CardHeight { get => (double)GetValue(CardHeightProperty); set => SetValue(CardHeightProperty, value); }
    /// <summary>What a page is about, below its title.</summary>
    public Visibility Summary { get => (Visibility)GetValue(SummaryProperty); set => SetValue(SummaryProperty, value); }

    public CardsPanel()
    {
        InitializeComponent();
        Scroll.SizeChanged += (_, _) => Fit();
        Article.SizeChanged += (_, _) => ArticlePicture.MaxHeight = Math.Clamp(Article.ActualHeight * 0.4, 90, 320); // the words begin below it
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is CommandCenter old) { old.Cards.PropertyChanged -= Cards_Changed; old.Cards.Scrolled -= Move; }
            if (e.NewValue is CommandCenter center) { center.Cards.PropertyChanged += Cards_Changed; center.Cards.Scrolled += Move; }
        };
    }

    private Cards? Shown => (DataContext as CommandCenter)?.Cards;

    private void Cards_Changed(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(Cards.Open)) Article.ScrollToTop();
        if (e.PropertyName is not nameof(Cards.Items)) return;
        Scroll.ScrollToTop();
        Fit();
    }

    /// <summary>As many next to each other as there's room for, and as high as shows all of them. When that's too low to see anything, the rest is further down.</summary>
    private void Fit()
    {
        if (Shown is not { Items.Count: > 0 and var count } cards || Scroll.ActualWidth == 0) return;
        double width = Scroll.ActualWidth, height = Scroll.ActualHeight;
        bool withPicture = !cards.Pictures && cards.Items.Any(i => i.HasPicture);
        var (narrowest, least) = cards.Pictures ? (Narrowest, 150) : (NarrowestText, withPicture ? 215 : 165);
        double columns = Math.Clamp(Math.Floor(width / narrowest), 1, Math.Min(MostInARow, count)), rows = Math.Ceiling(count / columns);
        double each = height / rows;
        if (each < least) (each, width) = (least, width - ScrollBar);
        CardWidth = Math.Floor(Math.Min(width / columns, Widest));
        CardHeight = Math.Floor(Math.Min(each, CardWidth * 1.15));
        Summary = withPicture && CardHeight < LowWithPicture ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>"Scroll down": nearly a screen on, so that the last lines are still there to go on from.</summary>
    private void Move(string where, string? howFar)
    {
        var what = Shown?.Open is null ? Scroll : Article;
        double by = what.ViewportHeight * howFar switch { "small" => 0.3, "large" => 2.5, _ => 0.85 };
        what.ScrollToVerticalOffset(where switch { "top" => 0, "bottom" => what.ScrollableHeight, "down" => what.VerticalOffset + by, _ => what.VerticalOffset - by });
    }

    private void Card_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not Card card) return;
        Shown?.Choose(card);
        Article.Focus(); // for the keys that scroll
    }

    private void Browser_Click(object sender, RoutedEventArgs e) { if (Shown is { Open: { } card } cards) cards.InBrowser(card); }
    private void Before_Click(object sender, RoutedEventArgs e) => Shown?.Choose(Shown.Neighbour(-1));
    private void After_Click(object sender, RoutedEventArgs e) => Shown?.Choose(Shown.Neighbour(1));
    private void Back_Click(object sender, RoutedEventArgs e) => Shown?.Back();
    private void Close_Click(object sender, RoutedEventArgs e) => Shown?.Close();
}
