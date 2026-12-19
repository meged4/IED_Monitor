namespace IEDMonitor;

public sealed class WaveRange(Comtrade record)
{
    public Comtrade Record { get; } = record;
    public int A { get; private set; } = (record.TimeMs.Length-1) / 4;
    public int B { get; private set; } = (record.TimeMs.Length-1) * 3 / 4;
    public double Left { get; private set; }
    public double Width { get; private set; } = record.TimeMs[^1];
    public double Duration => Record.TimeMs[^1];
    public double DeltaMs => Record.TimeMs[B] - Record.TimeMs[A];
    public double Delta(Signal signal) => signal.Values[B] - signal.Values[A];

    public int Nearest(double time)
    {
        var times = Record.TimeMs;
        var index = Array.BinarySearch(times, time);
        if (index >= 0) return index;
        index = ~index;
        if (index == 0) return 0;
        if (index == times.Length) return index - 1;
        return time - times[index-1] <= times[index] - time ? index - 1 : index;
    }

    public void CursorAt(bool second, double fraction)
    {
        var index = Nearest(Left + Width * Math.Clamp(fraction,0,1));
        if (second) B = index;
        else A = index;
    }

    public void PanTo(double start) => Left = Math.Clamp(start, 0, Duration - Width);

    public void Zoom(double factor, double anchor = 0.5)
    {
        var position = Left + anchor * Width;
        Width = Math.Clamp(Width * factor, Duration / Record.TimeMs.Length, Duration);
        PanTo(position - anchor * Width);
    }

    public void Fit()
    {
        Left = 0;
        Width = Duration;
    }
}
