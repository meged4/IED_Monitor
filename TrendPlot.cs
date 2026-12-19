using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using System.Globalization;

namespace IEDMonitor;

public sealed class TrendPlot : Control
{
    static readonly IBrush Ink = Brush.Parse("#183955"), Muted = Brush.Parse("#567087");
    static readonly Pen GridPen = new(Brush.Parse("#DBE6ED"));
    static readonly Typeface Bold = new(FontFamily.Default, FontStyle.Normal, FontWeight.SemiBold);
    static readonly IBrush[] Palette = new[] { "#0B78BB","#008575","#C45B29","#794EAE","#245A95","#B03864","#635940" }
        .Select(color => Brush.Parse(color)).ToArray();
    const double Left = 162, Right = 46, Header = 36;
    record Track(MmsSample[] Samples, IBrush Brush);
    Track[] tracks = [];
    DateTimeOffset start, end;
    double? pointer;

    internal void Show(MmsSample[] samples, IReadOnlyDictionary<string,int> colors, DateTimeOffset from, DateTimeOffset to)
    {
        start = from;
        end = to;
        tracks = samples.GroupBy(s => s.Reading.Reference).OrderBy(g => colors[g.Key])
            .Select(g => new Track(g.ToArray(),Palette[colors[g.Key] % Palette.Length])).ToArray();
        MinHeight = Header + tracks.Length * 108;
        InvalidateVisual();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        var x = e.GetPosition(this).X;
        pointer = x >= Left && x <= Bounds.Width - Right ? x : null;
        InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        pointer = null;
        InvalidateVisual();
    }

    public override void Render(DrawingContext dc)
    {
        var width = Bounds.Width - Left - Right;
        if (width <= 0 || tracks.Length == 0 || end <= start) return;
        var lane = (Bounds.Height - Header) / tracks.Length;
        var duration = (end-start).TotalMilliseconds;
        double X(MmsSample s) => Left + (s.Reading.Time - start).TotalMilliseconds / duration * width;
        void Text(string value, double x, double y, IBrush color, double size = 12, bool bold = false, double align = 0)
        {
            var label = new FormattedText(value, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                bold ? Bold : Typeface.Default, size, color);
            dc.DrawText(label,new Point(x-label.Width*align,y-label.Height/2));
        }
        dc.FillRectangle(Brushes.White, new Rect(Bounds.Size));
        dc.FillRectangle(Brush.Parse("#F3F7FA"), new Rect(0,0,Left,Bounds.Height));
        dc.FillRectangle(Brush.Parse("#DEEBF2"), new Rect(0,0,Bounds.Width,Header));
        Text("Время UTC",14,Header/2,Ink,12,true);
        var ticks = Math.Max(2, (int)(width / 110));
        for (int i = 0; i <= ticks; i++)
        {
            var x = Left + width * i / ticks;
            dc.DrawLine(GridPen,new Point(x,Header),new Point(x,Bounds.Height));
            var time = start.UtcDateTime.AddMilliseconds(duration * i / ticks);
            Text(time.ToString(duration < 10000 ? "HH:mm:ss.fff" : "HH:mm:ss"),x,Header/2,Muted,11,align:0.5);
        }

        // The simulator timestamps all channels in a cycle together. Snap both
        // the cursor and its label to that measurement, including across gaps.
        var anchor = pointer is double px ? tracks[0].Samples.MinBy(s => Math.Abs(X(s) - px)) : null;
        for (int i = 0; i < tracks.Length; i++)
        {
            var (points,brush) = tracks[i];
            var y = Header + i * lane;
            dc.DrawLine(GridPen,new Point(0,y),new Point(Bounds.Width,y));
            var active = anchor == null ? points[^1] :
                points.MinBy(s => Math.Abs((s.Reading.Time - anchor.Reading.Time).Ticks))!;
            var reading = active.Reading;
            var digital = reading.Fc == "ST";
            var min = digital ? 0 : points.Min(s => (double)s.Reading.Number);
            var max = digital ? 1 : points.Max(s => (double)s.Reading.Number);
            if (min == max)
            {
                var margin = Math.Max(0.001,Math.Abs(max) * 0.001);
                min -= margin;
                max += margin;
            }
            double Y(MmsSample s) => y+16+(max-s.Reading.Number)/(max-min)*(lane-32);
            Text(reading.Name,14,y+lane/2-25,brush,14,true);
            Text(reading.Value,14,y+lane/2,Ink,17,true);
            Text(reading.Validity,14,y+lane/2+24,Brush.Parse(reading.Color),11);
            Text(max.ToString("G6"),Left-8,y+16,Muted,11,align:1);
            Text(min.ToString("G6"),Left-8,y+lane-16,Muted,11,align:1);

            var path = new StreamGeometry();
            using (var line = path.Open())
            {
                MmsSample? previous = null;
                foreach (var sample in points)
                {
                    var point = new Point(X(sample),Y(sample));
                    if (previous == null || previous.Session != sample.Session)
                    {
                        if (previous != null) line.EndFigure(false);
                        line.BeginFigure(point,false);
                        dc.DrawEllipse(brush,null,point,2.5,2.5);
                    }
                    else
                    {
                        if (digital) line.LineTo(new Point(point.X,Y(previous)));
                        line.LineTo(point);
                    }
                    if (points.Length <= 100) dc.DrawEllipse(brush,null,point,2,2);
                    previous = sample;
                }
                line.EndFigure(false);
            }
            dc.DrawGeometry(null,new Pen(brush,1.9),path);
            dc.DrawEllipse(brush,new Pen(Brushes.White,1.3),new Point(X(active),Y(active)),4.5,4.5);
        }
        if (anchor != null)
        {
            var cursor = X(anchor);
            dc.DrawLine(new Pen(Muted,1),new Point(cursor,Header),new Point(cursor,Bounds.Height));
            var cx = Math.Clamp(cursor,Left,Bounds.Width-52);
            dc.FillRectangle(Ink,new Rect(cx-50,3,100,30));
            Text(anchor.Reading.Time.UtcDateTime.ToString("HH:mm:ss.fff"),cx,18,Brushes.White,12,align:0.5);
        }
    }
}
