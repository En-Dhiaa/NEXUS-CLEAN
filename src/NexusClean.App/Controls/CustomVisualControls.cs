using System.Globalization;
using System.Windows;
using System.Windows.Media;
using NexusClean.Domain.Models;
using NexusClean.Domain.Utilities;

namespace NexusClean.App.Controls;

public sealed class CircularHealthGauge : FrameworkElement
{
    public static readonly DependencyProperty ScoreProperty =
        DependencyProperty.Register(nameof(Score), typeof(int), typeof(CircularHealthGauge),
            new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SubtitleProperty =
        DependencyProperty.Register(nameof(Subtitle), typeof(string), typeof(CircularHealthGauge),
            new FrameworkPropertyMetadata("Health", FrameworkPropertyMetadataOptions.AffectsRender));

    public int Score { get => (int)GetValue(ScoreProperty); set => SetValue(ScoreProperty, value); }
    public string Subtitle { get => (string)GetValue(SubtitleProperty); set => SetValue(SubtitleProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        var size = Math.Min(ActualWidth, ActualHeight);
        if (size <= 20) return;

        var center = new Point(ActualWidth / 2, ActualHeight / 2);
        var radius = size * 0.42;
        var stroke = Math.Max(8, size * 0.085);

        // Background track ring
        var trackPen = new Pen(new SolidColorBrush(Color.FromArgb(48, 148, 166, 194)), stroke)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round
        };
        dc.DrawEllipse(null, trackPen, center, radius, radius);

        // Value arc
        var clamped = Math.Clamp(Score, 0, 100);
        if (clamped > 0)
        {
            var angle = Math.Min(359.8, clamped * 3.6);
            var startRad = -90.0 * Math.PI / 180.0;
            var endRad = (-90.0 + angle) * Math.PI / 180.0;

            var start = new Point(center.X + radius * Math.Cos(startRad), center.Y + radius * Math.Sin(startRad));
            var end = new Point(center.X + radius * Math.Cos(endRad), center.Y + radius * Math.Sin(endRad));

            var geom = new PathGeometry();
            var fig = new PathFigure { StartPoint = start };
            fig.Segments.Add(new ArcSegment(end, new Size(radius, radius), 0, angle > 180, SweepDirection.Clockwise, true));
            geom.Figures.Add(fig);

            var color = clamped >= 85 ? Color.FromRgb(0x36, 0xD6, 0x9A)
                      : clamped >= 70 ? Color.FromRgb(0x36, 0xCF, 0xFF)
                      : clamped >= 50 ? Color.FromRgb(0xFF, 0xB8, 0x4D)
                      : Color.FromRgb(0xFF, 0x52, 0x68);

            var glowPen = new Pen(new SolidColorBrush(Color.FromArgb(60, color.R, color.G, color.B)), stroke + 6)
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round
            };
            dc.DrawGeometry(null, glowPen, geom);

            var arcPen = new Pen(new SolidColorBrush(color), stroke)
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round
            };
            dc.DrawGeometry(null, arcPen, geom);
        }

        // Center Score text
        var textBrush = (Brush)(TryFindResource("TextPrimaryBrush") ?? Brushes.White);
        var mutedBrush = (Brush)(TryFindResource("TextSecondaryBrush") ?? Brushes.LightGray);
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        var scoreText = new FormattedText(clamped.ToString(), CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Segoe UI Variable Display, Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
            size * 0.25, textBrush, dpi);
        dc.DrawText(scoreText, new Point(center.X - scoreText.Width / 2, center.Y - scoreText.Height * 0.62));

        var subText = new FormattedText(Subtitle, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Medium, FontStretches.Normal),
            Math.Max(10, size * 0.085), mutedBrush, dpi);
        dc.DrawText(subText, new Point(center.X - subText.Width / 2, center.Y + scoreText.Height * 0.20));
    }
}

public sealed class RadarScannerControl : FrameworkElement
{
    private readonly System.Windows.Threading.DispatcherTimer _timer;
    private double _angle;

    public static readonly DependencyProperty IsActiveProperty =
        DependencyProperty.Register(nameof(IsActive), typeof(bool), typeof(RadarScannerControl),
            new PropertyMetadata(false, OnActiveChanged));

    public bool IsActive { get => (bool)GetValue(IsActiveProperty); set => SetValue(IsActiveProperty, value); }

    public RadarScannerControl()
    {
        _timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
        _timer.Tick += (_, _) => { _angle = (_angle + 4.5) % 360.0; InvalidateVisual(); };
    }

    private static void OnActiveChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is RadarScannerControl r)
        {
            if ((bool)e.NewValue) r._timer.Start();
            else r._timer.Stop();
            r.InvalidateVisual();
        }
    }

    protected override void OnRender(DrawingContext dc)
    {
        var size = Math.Min(ActualWidth, ActualHeight);
        if (size <= 20) return;
        var center = new Point(ActualWidth / 2, ActualHeight / 2);
        var maxR = size * 0.45;

        var ringPen = new Pen(new SolidColorBrush(Color.FromArgb(65, 54, 207, 255)), 1.2);
        dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(18, 54, 207, 255)), ringPen, center, maxR, maxR);
        dc.DrawEllipse(null, ringPen, center, maxR * 0.68, maxR * 0.68);
        dc.DrawEllipse(null, ringPen, center, maxR * 0.36, maxR * 0.36);

        // Crosshairs
        var crossPen = new Pen(new SolidColorBrush(Color.FromArgb(40, 118, 107, 255)), 1);
        dc.DrawLine(crossPen, new Point(center.X - maxR, center.Y), new Point(center.X + maxR, center.Y));
        dc.DrawLine(crossPen, new Point(center.X, center.Y - maxR), new Point(center.X, center.Y + maxR));

        // Rotating sweep wedge
        if (IsActive)
        {
            var r1 = _angle * Math.PI / 180.0;
            var r2 = (_angle - 48) * Math.PI / 180.0;
            var p1 = new Point(center.X + maxR * Math.Cos(r1), center.Y + maxR * Math.Sin(r1));
            var p2 = new Point(center.X + maxR * Math.Cos(r2), center.Y + maxR * Math.Sin(r2));

            var geom = new PathGeometry();
            var fig = new PathFigure { StartPoint = center, IsClosed = true };
            fig.Segments.Add(new LineSegment(p2, false));
            fig.Segments.Add(new ArcSegment(p1, new Size(maxR, maxR), 0, false, SweepDirection.Clockwise, false));
            geom.Figures.Add(fig);

            dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(75, 54, 207, 255)), null, geom);
            dc.DrawLine(new Pen(new SolidColorBrush(Color.FromRgb(0x36, 0xCF, 0xFF)), 2), center, p1);
        }

        // Core dot
        dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(0x36, 0xCF, 0xFF)), null, center, 4.5, 4.5);
    }
}

public sealed class SquarifiedTreeMapControl : FrameworkElement
{
    private readonly List<(Rect Bounds, DiskNode Node)> _hitBoxes = [];

    private static readonly Color[] Palette =
    [
        Color.FromRgb(0x1E, 0x6F, 0x9F),
        Color.FromRgb(0x4E, 0x45, 0xB8),
        Color.FromRgb(0x1C, 0x8A, 0x6B),
        Color.FromRgb(0xB3, 0x74, 0x22),
        Color.FromRgb(0xA6, 0x36, 0x52),
        Color.FromRgb(0x28, 0x5A, 0x8E),
        Color.FromRgb(0x63, 0x3E, 0x96),
        Color.FromRgb(0x22, 0x7B, 0x8A)
    ];

    public static readonly DependencyProperty NodesProperty =
        DependencyProperty.Register(nameof(Nodes), typeof(IEnumerable<DiskNode>), typeof(SquarifiedTreeMapControl),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public IEnumerable<DiskNode>? Nodes { get => (IEnumerable<DiskNode>?)GetValue(NodesProperty); set => SetValue(NodesProperty, value); }
    public event EventHandler<DiskNode>? NodeClicked;

    public SquarifiedTreeMapControl()
    {
        MouseLeftButtonUp += (_, e) =>
        {
            var pt = e.GetPosition(this);
            var hit = _hitBoxes.FirstOrDefault(h => h.Bounds.Contains(pt));
            if (hit.Node != null) NodeClicked?.Invoke(this, hit.Node);
        };
        MouseMove += (_, e) =>
        {
            var pt = e.GetPosition(this);
            var hit = _hitBoxes.FirstOrDefault(h => h.Bounds.Contains(pt));
            ToolTip = hit.Node != null
                ? $"{hit.Node.Name}\n{ByteFormatter.Format(hit.Node.SizeBytes)} ({hit.Node.PercentageOfParent:0.0}%)\n{hit.Node.FileCount:N0} files\n{hit.Node.FullPath}"
                : null;
            Cursor = hit.Node is { IsDirectory: true } ? System.Windows.Input.Cursors.Hand : System.Windows.Input.Cursors.Arrow;
        };
    }

    protected override void OnRender(DrawingContext dc)
    {
        _hitBoxes.Clear();
        var w = ActualWidth;
        var h = ActualHeight;
        if (w < 10 || h < 10) return;

        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(0x0E, 0x17, 0x26)), null, new Rect(0, 0, w, h), 8, 8);

        var items = Nodes?.Where(n => n.SizeBytes > 0).OrderByDescending(n => n.SizeBytes).Take(32).ToList();
        if (items == null || items.Count == 0) return;

        double total = items.Sum(n => (double)n.SizeBytes);
        if (total <= 0) return;

        LayoutStrip(dc, items, new Rect(4, 4, w - 8, h - 8), total, 0);
    }

    private void LayoutStrip(DrawingContext dc, List<DiskNode> nodes, Rect area, double total, int colorIdx)
    {
        if (nodes.Count == 0 || area.Width < 4 || area.Height < 4) return;
        if (nodes.Count == 1)
        {
            DrawCell(dc, nodes[0], area, colorIdx);
            return;
        }

        // Recursive binary split balanced by total size (clean visual aspect ratios)
        double half = total / 2.0;
        double acc = 0;
        int split = 1;
        for (int i = 0; i < nodes.Count - 1; i++)
        {
            acc += nodes[i].SizeBytes;
            split = i + 1;
            if (acc >= half) break;
        }

        double ratio = Math.Clamp(acc / total, 0.1, 0.9);
        Rect r1, r2;
        if (area.Width >= area.Height)
        {
            double w1 = area.Width * ratio;
            r1 = new Rect(area.X, area.Y, w1, area.Height);
            r2 = new Rect(area.X + w1, area.Y, area.Width - w1, area.Height);
        }
        else
        {
            double h1 = area.Height * ratio;
            r1 = new Rect(area.X, area.Y, area.Width, h1);
            r2 = new Rect(area.X, area.Y + h1, area.Width, area.Height - h1);
        }

        LayoutStrip(dc, nodes.Take(split).ToList(), r1, acc, colorIdx);
        LayoutStrip(dc, nodes.Skip(split).ToList(), r2, total - acc, colorIdx + split);
    }

    private void DrawCell(DrawingContext dc, DiskNode node, Rect rect, int colorIdx)
    {
        var padded = new Rect(rect.X + 1.5, rect.Y + 1.5, Math.Max(0, rect.Width - 3), Math.Max(0, rect.Height - 3));
        if (padded.Width < 2 || padded.Height < 2) return;

        var c = Palette[Math.Abs(colorIdx) % Palette.Length];
        dc.DrawRoundedRectangle(new SolidColorBrush(c), new Pen(new SolidColorBrush(Color.FromRgb(0x0B, 0x11, 0x1B)), 1), padded, 4, 4);
        _hitBoxes.Add((padded, node));

        if (padded.Width > 54 && padded.Height > 26)
        {
            var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            var label = $"{node.Name}\n{ByteFormatter.Format(node.SizeBytes)}";
            var ft = new FormattedText(label, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface("Segoe UI"), 11, Brushes.White, dpi)
            {
                MaxTextWidth = padded.Width - 10,
                MaxTextHeight = padded.Height - 8,
                Trimming = TextTrimming.CharacterEllipsis
            };
            dc.DrawText(ft, new Point(padded.X + 6, padded.Y + 5));
        }
    }
}
