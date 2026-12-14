using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using Cursors = System.Windows.Input.Cursors;
using FlowDirection = System.Windows.FlowDirection;
using FontFamily = System.Windows.Media.FontFamily;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using Pen = System.Windows.Media.Pen;
using Point = System.Windows.Point;

namespace SoundSnip.Controls;

public class WaveformTrimmerControl : FrameworkElement
{
    private const double RulerHeight = 20;
    private const double HandleHitWidth = 14;
    private const double HorizontalPadding = 10;

    private enum DragMode { None, TrimStart, TrimEnd, Playhead }
    private DragMode _dragMode = DragMode.None;

    public static readonly DependencyProperty PeaksProperty =
        DependencyProperty.Register(nameof(Peaks), typeof(float[]), typeof(WaveformTrimmerControl),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty TotalDurationProperty =
        DependencyProperty.Register(nameof(TotalDuration), typeof(TimeSpan), typeof(WaveformTrimmerControl),
            new FrameworkPropertyMetadata(TimeSpan.Zero, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty TrimStartProperty =
        DependencyProperty.Register(nameof(TrimStart), typeof(TimeSpan), typeof(WaveformTrimmerControl),
            new FrameworkPropertyMetadata(TimeSpan.Zero, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    public static readonly DependencyProperty TrimEndProperty =
        DependencyProperty.Register(nameof(TrimEnd), typeof(TimeSpan), typeof(WaveformTrimmerControl),
            new FrameworkPropertyMetadata(TimeSpan.Zero, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    public static readonly DependencyProperty PlayheadPositionProperty =
        DependencyProperty.Register(nameof(PlayheadPosition), typeof(TimeSpan), typeof(WaveformTrimmerControl),
            new FrameworkPropertyMetadata(TimeSpan.Zero, FrameworkPropertyMetadataOptions.AffectsRender));

    public float[]? Peaks
    {
        get => (float[]?)GetValue(PeaksProperty);
        set => SetValue(PeaksProperty, value);
    }

    public TimeSpan TotalDuration
    {
        get => (TimeSpan)GetValue(TotalDurationProperty);
        set => SetValue(TotalDurationProperty, value);
    }

    public TimeSpan TrimStart
    {
        get => (TimeSpan)GetValue(TrimStartProperty);
        set => SetValue(TrimStartProperty, value);
    }

    public TimeSpan TrimEnd
    {
        get => (TimeSpan)GetValue(TrimEndProperty);
        set => SetValue(TrimEndProperty, value);
    }

    public TimeSpan PlayheadPosition
    {
        get => (TimeSpan)GetValue(PlayheadPositionProperty);
        set => SetValue(PlayheadPositionProperty, value);
    }

    public event Action<TimeSpan>? SeekRequested;
    public event Action<TimeSpan, TimeSpan>? TrimChanged;

    private static readonly SolidColorBrush BgBrush = Freeze(new SolidColorBrush(Color.FromRgb(22, 25, 34)));
    private static readonly SolidColorBrush RulerBgBrush = Freeze(new SolidColorBrush(Color.FromRgb(29, 33, 45)));
    private static readonly SolidColorBrush BorderBrush = Freeze(new SolidColorBrush(Color.FromRgb(54, 61, 82)));
    private static readonly SolidColorBrush CenterLineBrush = Freeze(new SolidColorBrush(Color.FromRgb(42, 48, 66)));
    private static readonly SolidColorBrush WaveActiveBrush = Freeze(new SolidColorBrush(Color.FromRgb(76, 175, 255)));
    private static readonly SolidColorBrush WaveInactiveBrush = Freeze(new SolidColorBrush(Color.FromRgb(64, 74, 96)));
    private static readonly SolidColorBrush DimOverlayBrush = Freeze(new SolidColorBrush(Color.FromArgb(145, 10, 12, 18)));
    private static readonly SolidColorBrush SelectionTintBrush = Freeze(new SolidColorBrush(Color.FromArgb(30, 76, 175, 255)));
    private static readonly SolidColorBrush StartHandleBrush = Freeze(new SolidColorBrush(Color.FromRgb(34, 197, 94)));
    private static readonly SolidColorBrush EndHandleBrush = Freeze(new SolidColorBrush(Color.FromRgb(239, 68, 68)));
    private static readonly SolidColorBrush StartHandleTextBrush = Freeze(new SolidColorBrush(Color.FromRgb(10, 26, 16)));
    private static readonly SolidColorBrush EndHandleTextBrush = Freeze(new SolidColorBrush(Color.FromRgb(255, 255, 255)));
    private static readonly SolidColorBrush PlayheadBrush = Freeze(new SolidColorBrush(Color.FromRgb(248, 250, 252)));
    private static readonly SolidColorBrush TickTextBrush = Freeze(new SolidColorBrush(Color.FromRgb(145, 155, 180)));

    private static readonly Pen BorderPen = Freeze(new Pen(BorderBrush, 1));
    private static readonly Pen CenterLinePen = Freeze(new Pen(CenterLineBrush, 1));
    private static readonly Pen StartHandleLinePen = Freeze(new Pen(StartHandleBrush, 2));
    private static readonly Pen EndHandleLinePen = Freeze(new Pen(EndHandleBrush, 2));
    private static readonly Pen PlayheadPen = Freeze(new Pen(PlayheadBrush, 1.5));
    private static readonly Pen TickPen = Freeze(new Pen(BorderBrush, 1));
    private static readonly Typeface UiTypeface = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    private static T Freeze<T>(T freezable) where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }

    public WaveformTrimmerControl()
    {
        ClipToBounds = true;
        Cursor = Cursors.Hand;
        SnapsToDevicePixels = true;
        Services.LocalizationService.Instance.LanguageChanged += () => Dispatcher.BeginInvoke(InvalidateVisual);
    }

    private double TrackLeft => HorizontalPadding;
    private double TrackWidth => Math.Max(1, ActualWidth - HorizontalPadding * 2);

    private double TimeToX(TimeSpan time)
    {
        if (TotalDuration.TotalSeconds <= 0) return TrackLeft;
        double ratio = Math.Clamp(time.TotalSeconds / TotalDuration.TotalSeconds, 0, 1);
        return TrackLeft + ratio * TrackWidth;
    }

    private TimeSpan XToTime(double x)
    {
        if (TotalDuration.TotalSeconds <= 0) return TimeSpan.Zero;
        double ratio = Math.Clamp((x - TrackLeft) / TrackWidth, 0, 1);
        return TimeSpan.FromSeconds(ratio * TotalDuration.TotalSeconds);
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth;
        double h = ActualHeight;
        if (w <= 0 || h <= 0) return;

        // Background
        dc.DrawRoundedRectangle(BgBrush, BorderPen, new Rect(0.5, 0.5, w - 1, h - 1), 6, 6);

        // Top ruler
        dc.DrawRectangle(RulerBgBrush, null, new Rect(1, 1, w - 2, RulerHeight));
        dc.DrawLine(BorderPen, new Point(1, RulerHeight), new Point(w - 1, RulerHeight));

        double waveTop = RulerHeight + 4;
        double waveHeight = Math.Max(10, h - waveTop - 6);
        double midY = waveTop + waveHeight / 2.0;

        // Center line
        dc.DrawLine(CenterLinePen, new Point(TrackLeft, midY), new Point(TrackLeft + TrackWidth, midY));

        if (TotalDuration.TotalSeconds <= 0)
        {
            var emptyText = MakeText(Services.LocalizationService.Instance.T("WaveformEmpty"), 12, TickTextBrush);
            dc.DrawText(emptyText, new Point((w - emptyText.Width) / 2, midY - emptyText.Height / 2));
            return;
        }

        // Ruler ticks
        DrawRulerTicks(dc, w);

        double startX = TimeToX(TrimStart);
        double endX = TimeToX(TrimEnd);

        // Active selection tint
        if (endX > startX)
        {
            dc.DrawRectangle(SelectionTintBrush, null, new Rect(startX, RulerHeight + 1, endX - startX, h - RulerHeight - 2));
        }

        // Waveform bars
        var peaks = Peaks;
        if (peaks != null && peaks.Length > 0)
        {
            double barStep = TrackWidth / peaks.Length;
            double barWidth = Math.Max(1.0, barStep - 0.5);

            for (int i = 0; i < peaks.Length; i++)
            {
                double x = TrackLeft + i * barStep;
                double amp = Math.Clamp(peaks[i], 0f, 1f);
                double barH = Math.Max(2.0, amp * (waveHeight - 6));
                var brush = (x >= startX && x <= endX) ? WaveActiveBrush : WaveInactiveBrush;
                dc.DrawRectangle(brush, null, new Rect(x, midY - barH / 2.0, barWidth, barH));
            }
        }

        // Dimmed excluded regions
        if (startX > TrackLeft)
        {
            dc.DrawRectangle(DimOverlayBrush, null, new Rect(TrackLeft, RulerHeight + 1, startX - TrackLeft, h - RulerHeight - 2));
        }
        if (endX < TrackLeft + TrackWidth)
        {
            dc.DrawRectangle(DimOverlayBrush, null, new Rect(endX, RulerHeight + 1, TrackLeft + TrackWidth - endX, h - RulerHeight - 2));
        }

        // Trim handles (Start = left bracket, End = right bracket)
        DrawTrimHandle(dc, startX, h, isStart: true);
        DrawTrimHandle(dc, endX, h, isStart: false);

        // Playhead
        double playX = TimeToX(PlayheadPosition);
        dc.DrawLine(PlayheadPen, new Point(playX, RulerHeight), new Point(playX, h - 1));

        var playHeadTri = new StreamGeometry();
        using (var ctx = playHeadTri.Open())
        {
            ctx.BeginFigure(new Point(playX - 5, RulerHeight - 7), true, true);
            ctx.LineTo(new Point(playX + 5, RulerHeight - 7), true, false);
            ctx.LineTo(new Point(playX, RulerHeight + 1), true, false);
        }
        playHeadTri.Freeze();
        dc.DrawGeometry(PlayheadBrush, null, playHeadTri);
    }

    private void DrawRulerTicks(DrawingContext dc, double width)
    {
        double totalSec = TotalDuration.TotalSeconds;
        int targetTicks = Math.Clamp((int)(TrackWidth / 90), 2, 12);
        double rawInterval = totalSec / targetTicks;
        double[] niceIntervals = [0.5, 1, 2, 5, 10, 15, 30, 60, 120, 300, 600];
        double interval = niceIntervals.FirstOrDefault(v => v >= rawInterval);
        if (interval <= 0) interval = Math.Ceiling(rawInterval / 60.0) * 60.0;

        for (double t = 0; t <= totalSec + 0.001; t += interval)
        {
            double x = TimeToX(TimeSpan.FromSeconds(Math.Min(t, totalSec)));
            dc.DrawLine(TickPen, new Point(x, RulerHeight - 5), new Point(x, RulerHeight));
            var label = MakeText(FormatShortTime(TimeSpan.FromSeconds(t)), 10, TickTextBrush);
            double tx = Math.Clamp(x + 3, 4, width - label.Width - 4);
            dc.DrawText(label, new Point(tx, 2));
        }
    }

    private void DrawTrimHandle(DrawingContext dc, double x, double height, bool isStart)
    {
        dc.DrawLine(isStart ? StartHandleLinePen : EndHandleLinePen, new Point(x, RulerHeight), new Point(x, height - 1));

        double tabW = 14;
        double tabH = 18;
        double tabX = isStart ? x : x - tabW;
        double tabY = RulerHeight + 1;

        dc.DrawRoundedRectangle(isStart ? StartHandleBrush : EndHandleBrush, null, new Rect(tabX, tabY, tabW, tabH), 2, 2);

        var glyph = MakeText(isStart ? "[" : "]", 11, isStart ? StartHandleTextBrush : EndHandleTextBrush);
        dc.DrawText(glyph, new Point(tabX + (tabW - glyph.Width) / 2, tabY + (tabH - glyph.Height) / 2 - 1));
    }

    private FormattedText MakeText(string text, double size, Brush brush)
    {
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        return new FormattedText(
            text,
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            UiTypeface,
            size,
            brush,
            dpi);
    }

    private static string FormatShortTime(TimeSpan ts)
        => ts.TotalHours >= 1 ? ts.ToString(@"h\:mm\:ss") : ts.ToString(@"mm\:ss");

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (TotalDuration.TotalSeconds <= 0) return;

        var pos = e.GetPosition(this);

        if (_dragMode == DragMode.None)
        {
            double startX = TimeToX(TrimStart);
            double endX = TimeToX(TrimEnd);
            if (Math.Abs(pos.X - startX) <= HandleHitWidth || Math.Abs(pos.X - endX) <= HandleHitWidth)
                Cursor = Cursors.SizeWE;
            else
                Cursor = Cursors.Hand;
            return;
        }

        var time = XToTime(pos.X);
        if (_dragMode == DragMode.TrimStart)
        {
            var maxStart = TrimEnd - TimeSpan.FromMilliseconds(50);
            var clamped = TimeSpan.FromSeconds(Math.Clamp(time.TotalSeconds, 0, Math.Max(0, maxStart.TotalSeconds)));
            TrimStart = clamped;
            TrimChanged?.Invoke(TrimStart, TrimEnd);
        }
        else if (_dragMode == DragMode.TrimEnd)
        {
            var minEnd = TrimStart + TimeSpan.FromMilliseconds(50);
            var clamped = TimeSpan.FromSeconds(Math.Clamp(time.TotalSeconds, Math.Min(TotalDuration.TotalSeconds, minEnd.TotalSeconds), TotalDuration.TotalSeconds));
            TrimEnd = clamped;
            TrimChanged?.Invoke(TrimStart, TrimEnd);
        }
        else if (_dragMode == DragMode.Playhead)
        {
            PlayheadPosition = time;
            SeekRequested?.Invoke(time);
        }
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (TotalDuration.TotalSeconds <= 0) return;

        var pos = e.GetPosition(this);
        double startX = TimeToX(TrimStart);
        double endX = TimeToX(TrimEnd);

        double distStart = Math.Abs(pos.X - startX);
        double distEnd = Math.Abs(pos.X - endX);

        if (distStart <= HandleHitWidth && distStart <= distEnd)
        {
            _dragMode = DragMode.TrimStart;
        }
        else if (distEnd <= HandleHitWidth)
        {
            _dragMode = DragMode.TrimEnd;
        }
        else
        {
            _dragMode = DragMode.Playhead;
            var time = XToTime(pos.X);
            PlayheadPosition = time;
            SeekRequested?.Invoke(time);
        }

        CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_dragMode != DragMode.None)
        {
            _dragMode = DragMode.None;
            ReleaseMouseCapture();
            e.Handled = true;
        }
    }
}
