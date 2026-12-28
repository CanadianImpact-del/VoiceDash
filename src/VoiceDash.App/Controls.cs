using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace VoiceDash.App;

/// <summary>
/// The voice wave: bars that follow the microphone level, mirrored around the middle line. It scrolls only while
/// there's sound, so an idle VoiceDash doesn't redraw it.
/// </summary>
public sealed class VoiceWave : FrameworkElement
{
    public static readonly DependencyProperty LevelProperty =
        DependencyProperty.Register(nameof(Level), typeof(int), typeof(VoiceWave), new PropertyMetadata(0));
    public static readonly DependencyProperty BarBrushProperty =
        DependencyProperty.Register(nameof(BarBrush), typeof(Brush), typeof(VoiceWave),
            new FrameworkPropertyMetadata(Brushes.Lime, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty BarsProperty =
        DependencyProperty.Register(nameof(Bars), typeof(int), typeof(VoiceWave), new PropertyMetadata(64));

    private readonly DispatcherTimer _timer = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(50) };
    private double[] _history = new double[64];
    private int _quietTicks;
    private int _tick;

    public VoiceWave()
    {
        _timer.Tick += (_, _) => Step();
        Loaded += (_, _) => _timer.Start();
        Unloaded += (_, _) => _timer.Stop();
        IsVisibleChanged += (_, _) => { if (IsVisible) _timer.Start(); else _timer.Stop(); };
    }

    public int Level { get => (int)GetValue(LevelProperty); set => SetValue(LevelProperty, value); }
    public Brush BarBrush { get => (Brush)GetValue(BarBrushProperty); set => SetValue(BarBrushProperty, value); }
    public int Bars { get => (int)GetValue(BarsProperty); set => SetValue(BarsProperty, value); }

    private void Step()
    {
        if (_history.Length != Bars) _history = new double[Math.Max(8, Bars)];
        double level = Math.Clamp(Level / 100.0, 0, 1);
        _quietTicks = level < 0.02 ? _quietTicks + 1 : 0;
        if (_quietTicks > _history.Length) return; // flat already: nothing to redraw

        _tick++;
        Array.Copy(_history, 1, _history, 0, _history.Length - 1);
        // A little shimmer so a steady sound still looks alive.
        _history[^1] = Math.Min(1, level * (0.75 + 0.25 * Math.Abs(Math.Sin(_tick * 0.9))));
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 0 || h <= 0) return;
        int n = _history.Length;
        double slot = w / n, bar = Math.Max(1.5, slot * 0.55), mid = h / 2;
        for (int i = 0; i < n; i++)
        {
            // Taller toward the middle of the panel, like a voice print.
            double shape = 0.35 + 0.65 * Math.Sin(Math.PI * (i + 0.5) / n);
            double half = Math.Max(1, _history[i] * shape * (mid - 2));
            dc.DrawRoundedRectangle(BarBrush, null, new Rect(i * slot + (slot - bar) / 2, mid - half, bar, half * 2), bar / 2, bar / 2);
        }
    }
}

/// <summary>An arc of a circle from 12 o'clock, clockwise: a progress ring. Angle is 0 to 360.</summary>
public sealed class Arc : FrameworkElement
{
    public static readonly DependencyProperty AngleProperty =
        DependencyProperty.Register(nameof(Angle), typeof(double), typeof(Arc), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty StrokeProperty =
        DependencyProperty.Register(nameof(Stroke), typeof(Brush), typeof(Arc), new FrameworkPropertyMetadata(Brushes.Lime, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ThicknessProperty =
        DependencyProperty.Register(nameof(Thickness), typeof(double), typeof(Arc), new FrameworkPropertyMetadata(6.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public double Angle { get => (double)GetValue(AngleProperty); set => SetValue(AngleProperty, value); }
    public Brush Stroke { get => (Brush)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }
    public double Thickness { get => (double)GetValue(ThicknessProperty); set => SetValue(ThicknessProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        double r = Math.Min(ActualWidth, ActualHeight) / 2 - Thickness / 2;
        if (r <= 0) return;
        var center = new Point(ActualWidth / 2, ActualHeight / 2);
        var pen = new Pen(Stroke, Thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        double angle = Math.Clamp(Angle, 0, 359.99);
        if (angle <= 0) return;
        double rad = (angle - 90) * Math.PI / 180;
        var start = new Point(center.X, center.Y - r);
        var end = new Point(center.X + r * Math.Cos(rad), center.Y + r * Math.Sin(rad));
        var figure = new PathFigure { StartPoint = start, IsClosed = false };
        figure.Segments.Add(new ArcSegment(end, new Size(r, r), 0, angle > 180, SweepDirection.Clockwise, true));
        dc.DrawGeometry(null, pen, new PathGeometry([figure]));
    }
}
