using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using VoiceDash.App.Features;

namespace VoiceDash.App;

/// <summary>What was found, on numbered cards in the middle of the dashboard, and one of them large.</summary>
public partial class CardsPanel : UserControl
{
    private const double Narrowest = 150, NarrowestText = 215, Widest = 430, MostInARow = 3, ScrollBar = 12;

    public static readonly DependencyProperty CardWidthProperty = DependencyProperty.Register(nameof(CardWidth), typeof(double), typeof(CardsPanel), new PropertyMetadata(Narrowest));
    public static readonly DependencyProperty CardHeightProperty = DependencyProperty.Register(nameof(CardHeight), typeof(double), typeof(CardsPanel), new PropertyMetadata(Narrowest));

    public double CardWidth { get => (double)GetValue(CardWidthProperty); set => SetValue(CardWidthProperty, value); }
    public double CardHeight { get => (double)GetValue(CardHeightProperty); set => SetValue(CardHeightProperty, value); }

    public CardsPanel()
    {
        InitializeComponent();
        Scroll.SizeChanged += (_, _) => Fit();
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is CommandCenter old) old.Cards.PropertyChanged -= Cards_Changed;
            if (e.NewValue is CommandCenter center) center.Cards.PropertyChanged += Cards_Changed;
        };
    }

    private Cards? Shown => (DataContext as CommandCenter)?.Cards;

    private void Cards_Changed(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not nameof(Cards.Items)) return;
        Scroll.ScrollToTop();
        Fit();
    }

    /// <summary>As many next to each other as there's room for, and as high as shows all of them. When that's too low to see anything, the rest is further down.</summary>
    private void Fit()
    {
        if (Shown is not { Items.Count: > 0 and var count } cards || Scroll.ActualWidth == 0) return;
        double width = Scroll.ActualWidth, height = Scroll.ActualHeight;
        var (narrowest, least) = cards.Pictures ? (Narrowest, 150) : (NarrowestText, 165);
        double columns = Math.Clamp(Math.Floor(width / narrowest), 1, Math.Min(MostInARow, count)), rows = Math.Ceiling(count / columns);
        double each = height / rows;
        if (each < least) (each, width) = (least, width - ScrollBar);
        CardWidth = Math.Floor(Math.Min(width / columns, Widest));
        CardHeight = Math.Floor(Math.Min(each, CardWidth * 1.15));
    }

    private void Card_Click(object sender, RoutedEventArgs e) { if ((sender as FrameworkElement)?.DataContext is Card card) Shown?.Choose(card); }
    private void Browser_Click(object sender, RoutedEventArgs e) { if (Shown is { Open: { } card } cards) cards.InBrowser(card); }
    private void Before_Click(object sender, RoutedEventArgs e) => Shown?.Choose(Shown.Neighbour(-1));
    private void After_Click(object sender, RoutedEventArgs e) => Shown?.Choose(Shown.Neighbour(1));
    private void Back_Click(object sender, RoutedEventArgs e) => Shown?.Back();
    private void Close_Click(object sender, RoutedEventArgs e) => Shown?.Close();
}
