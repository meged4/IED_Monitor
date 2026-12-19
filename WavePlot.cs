using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using System.Globalization;

namespace IEDMonitor;

public sealed class WavePlot : Control
{
    const double Left = 300, Header = 36, Right = 28;
    static readonly IBrush Ink = Brush.Parse("#173650"), Muted = Brush.Parse("#587188"),
        Teal = Brush.Parse("#007D78"), Purple = Brush.Parse("#8445B6"), GridLine = Brush.Parse("#DFE9F1");
    static readonly IBrush[] Palette = [Brush.Parse("#1175C0"), Brush.Parse("#E88222"),
        Brush.Parse("#D24C64"), Brush.Parse("#485DB8"), Brush.Parse("#268454")];
    static readonly Pen Thin = new(GridLine), Zero = new(Brush.Parse("#A7BACA"));
    static readonly Typeface Bold = new(FontFamily.Default, FontStyle.Normal, FontWeight.SemiBold);

    public WaveRange? View { get; private set; }
    public event Action? Changed;
    public double Offset { get; set; }
    public double Available => Math.Max(0, Bounds.Height - Header);
    public double Lane => Math.Max(78, Available / (View?.Record.Signals.Length ?? 1));
    public double PlotWidth => Math.Max(1, Bounds.Width - Left - Right);
    private double Fraction(double x) => (x - Left) / PlotWidth;
    private double X(double time) => Left + (time - View!.Left) / View.Width * PlotWidth;

    public void Load(Comtrade record)
    {
        View = new WaveRange(record);
        Offset = 0;
        Refresh();
    }

    public void Refresh()
    {
        InvalidateVisual();
        Changed?.Invoke();
    }

    enum Drag { None, Pending, Pan, A, B }
    Drag drag;
    double originX, originTime;

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (View == null) return;
        var point = e.GetCurrentPoint(this);
        originX = point.Position.X;
        if (Fraction(originX) is < 0 or > 1) return;
        originTime = View.Left;
        var times = View.Record.TimeMs;
        drag = point.Properties.IsRightButtonPressed ? Drag.B :
            Math.Abs(originX - X(times[View.A])) < 6 ? Drag.A :
            Math.Abs(originX - X(times[View.B])) < 6 ? Drag.B : Drag.Pending;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (drag == Drag.None || View == null) return;
        var x = e.GetPosition(this).X;
        if (drag == Drag.Pending && Math.Abs(x - originX) > 3) drag = Drag.Pan;
        if (drag == Drag.Pan) View.PanTo(originTime - (x - originX) * View.Width / PlotWidth);
        if (drag is Drag.A or Drag.B) View.CursorAt(drag == Drag.B, Fraction(x));
        Refresh();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (drag == Drag.None || View == null) return;
        if (drag != Drag.Pan) View.CursorAt(drag == Drag.B, Fraction(e.GetPosition(this).X));
        drag = Drag.None;
        e.Pointer.Capture(null);
        Refresh();
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e) => drag = Drag.None;

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        var anchor = Fraction(e.GetPosition(this).X);
        if (View == null || anchor is < 0 or > 1 || e.Delta.Y == 0) return;
        View.Zoom(e.Delta.Y > 0 ? 0.75 : 1 / 0.75, anchor);
        Refresh();
        e.Handled = true;
    }

    public override void Render(DrawingContext dc)
    {
        if (View is not { } view) return;
        var times = view.Record.TimeMs;
        var signals = view.Record.Signals;
        var width = Bounds.Width;
        var height = Bounds.Height;
        if (height <= Header || width <= Left + Right) return;
        dc.FillRectangle(Brushes.White, new Rect(Bounds.Size));
        dc.FillRectangle(Brush.Parse("#F3F7FA"), new Rect(0,0,Left,height));
        dc.FillRectangle(Brush.Parse("#DFEAF2"), new Rect(0,0,width,Header));

        void Text(string text, double x, double y, IBrush color, double size = 12,
            bool bold = false, bool center = false, double max = 280, bool rightAlign = false)
        {
            var label = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                bold ? Bold : Typeface.Default, size, color) { MaxTextWidth = max, MaxLineCount = 1 };
            dc.DrawText(label, new Point(rightAlign ? x - label.Width : center ? x - label.Width/2 : x, y - label.Height/2));
        }
        Text("Канал и измерения", 16, Header/2, Ink, 13, true);
        Text("мс", Left-40, Header/2, Muted);
        int ticks = Math.Max(2, (int)(PlotWidth / 90));
        for (int i = 0; i <= ticks; i++)
        {
            var x = Left + PlotWidth * i / ticks;
            dc.DrawLine(Thin, new Point(x,Header), new Point(x,height));
            var time = view.Left + view.Width * i / ticks;
            Text(time.ToString(view.Width < 0.1 ? "0.######" : "0.###"),
                Math.Min(x, width - 42), Header/2, Ink, center:true);
        }
        var start = Math.Max(0, view.Nearest(view.Left)-1);
        var end = Math.Min(times.Length-1, view.Nearest(view.Left+view.Width)+1);
        var a = X(times[view.A]);
        var b = X(times[view.B]);
        var first = (int)(Offset / Lane);
        using (dc.PushClip(new Rect(0,Header,width,height-Header)))
        {
            for (int i = first; i < signals.Length; i++)
            {
                var top = Header + i * Lane - Offset;
                if (top >= height) break;
                var signal = signals[i];
                var color = signal.Digital ? Teal : Palette[i % Palette.Length];
                var mid = top + Lane / 2;
                dc.DrawLine(Thin, new Point(0,top), new Point(width,top));
                dc.FillRectangle(color, new Rect(13,mid-23,4,17));
                var name = signal.Name + (signal.Unit.Length > 0 ? $"   ·   {signal.Unit}" : "");
                Text(name, 24, mid-15, Ink, 14, true, max: 244);
                void Reading(string tag, double value, double x, IBrush brush)
                {
                    Text(tag, x, mid+15, brush, 12, true);
                    Text(double.IsFinite(value) ? value.ToString("G6") : "—", x+16, mid+15, Ink, max:77);
                }
                Reading("A", signal.Values[view.A], 14, Teal);
                Reading("B", signal.Values[view.B], 109, Purple);
                Reading("Δ", view.Delta(signal), 204, Ink);
                var peak = signal.Peak == 0 ? 1 : signal.Peak;
                Text(signal.Digital ? "1" : peak.ToString("G3"), Left-8, top+12, Muted, 10, rightAlign:true);
                Text(signal.Digital ? "0" : (-peak).ToString("G3"), Left-8, top+Lane-12, Muted, 10, rightAlign:true);
                using (dc.PushClip(new Rect(Left, top, PlotWidth, Lane)))
                {
                    if (!signal.Digital) dc.DrawLine(Zero, new Point(Left,mid), new Point(width-Right,mid));
                    DrawSignal(dc, signal, start, end, mid, Lane/2-12, peak, color);
                }
            }
            using (dc.PushClip(new Rect(Left-1, Header, PlotWidth+2, Available)))
            {
                dc.FillRectangle(Brush.Parse("#086560A5"), new Rect(Math.Min(a,b), Header, Math.Abs(b-a), Available));
                dc.DrawLine(new Pen(Teal,1.7), new Point(a,Header), new Point(a,height));
                dc.DrawLine(new Pen(Purple,1.7), new Point(b,Header), new Point(b,height));
            }
            void Marker(double x, string label, IBrush brush)
            {
                if (x < Left || x > Left+PlotWidth) return;
                dc.FillRectangle(brush, new Rect(x-9,Header,18,18));
                Text(label,x,Header+9,Brushes.White,11,true,true);
            }
            Marker(a,"A",Teal);
            Marker(b,"B",Purple);
        }
    }

    void DrawSignal(DrawingContext dc, Signal signal, int first, int last, double mid, double amplitude,
        double peak, IBrush brush)
    {
        var times = View!.Record.TimeMs;
        var values = signal.Values;
        var path = new StreamGeometry();
        using (var pen = path.Open())
        {
            bool connected = false;
            double prev = 0;
            void PointAt(int i)
            {
                var x = X(times[i]);
                var y = mid - amplitude * (signal.Digital ? 2 * values[i] - 1 : values[i] / peak);
                if (!connected) pen.BeginFigure(new Point(x,y), false);
                else
                {
                    if (signal.Digital) pen.LineTo(new Point(x,prev));
                    pen.LineTo(new Point(x,y));
                }
                connected = true;
                prev = y;
            }

            // Retain extrema in time order within each pixel, including short digital pulses.
            for (int i = first; i <= last;)
            {
                if (!double.IsFinite(values[i]))
                {
                    if (connected) pen.EndFigure(false);
                    connected = false;
                    i++;
                    continue;
                }
                int lo = i, hi = i, begin = i;
                var edge = Math.Floor(X(times[i])) + 1;
                while (++i <= last && double.IsFinite(values[i]) && X(times[i]) < edge)
                {
                    if (values[i] < values[lo]) lo = i;
                    if (values[i] > values[hi]) hi = i;
                }
                PointAt(begin);
                if (Math.Min(lo,hi) != begin) PointAt(Math.Min(lo,hi));
                if (Math.Max(lo,hi) != begin) PointAt(Math.Max(lo,hi));
                if (i-1 > Math.Max(lo,hi)) PointAt(i-1);
            }
            if (connected) pen.EndFigure(false);
        }
        dc.DrawGeometry(null, new Pen(brush, 1.7), path);
    }
}
