using System.Globalization;

namespace IEDMonitor;

internal sealed record MmsSample(int Session, MmsReading Reading);

internal sealed class MmsHistory(int capacity = 3600)
{
    readonly Queue<MmsSample[]> batches = new();
    public int Session { get; private set; }
    DateTimeOffset? pinnedEnd;

    public TimeSpan? Span { get; private set; }
    public DateTimeOffset Start { get; private set; }
    public DateTimeOffset End { get; private set; }
    public bool Following => pinnedEnd == null;
    public bool CanMoveBack => Start > earliest;
    public int Count => batches.Count;
    DateTimeOffset earliest, latest;

    public void Append(MmsReading[] readings, bool newSession)
    {
        if (readings.Length == 0) return;
        if (newSession) Session++;
        if (batches.Count == capacity) batches.Dequeue();
        batches.Enqueue(readings.Select(r => new MmsSample(Session,r)).ToArray());
        // One timestamp per simulation cycle. Keep the device clock for the time axis.
        earliest = batches.Min(batch => batch[0].Reading.Time);
        latest = batches.Max(batch => batch[0].Reading.Time);
        SetEnd(pinnedEnd);
    }

    public void Zoom(TimeSpan? span)
    {
        Span = span;
        SetEnd(span == null ? null : pinnedEnd);
    }

    public void Move(int direction)
    {
        if (Span is not { } span) return;
        SetEnd(direction == 0 ? null : End + direction * span / 2);
    }

    void SetEnd(DateTimeOffset? end)
    {
        if (Count == 0) return;
        var duration = Span ?? latest - earliest;
        if (duration < TimeSpan.FromMilliseconds(1)) duration = TimeSpan.FromMilliseconds(1);
        if (end != null && end < earliest + duration) end = earliest + duration;
        pinnedEnd = end >= latest ? null : end;
        End = pinnedEnd ?? latest;
        Start = End - duration;
    }

    public MmsSample[] Select(ISet<string> names) =>
        batches.SelectMany(b => b)
            .Where(s => names.Contains(s.Reading.Reference) && s.Reading.Time >= Start && s.Reading.Time <= End)
            .OrderBy(s => s.Reading.Time).ToArray();

    public static void Export(string path, MmsSample[] samples)
    {
        if (samples.Length == 0) throw new InvalidOperationException("Нет измерений для экспорта.");
        Csv.Write(path, writer => {
            writer.WriteLine("Сеанс;Время UTC;Объект;Описание;FC;Значение;Качество;Код q");
            foreach (var sample in samples)
            {
                var r = sample.Reading;
                writer.WriteLine(Csv.Line(sample.Session.ToString(CultureInfo.InvariantCulture),
                    r.Time.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss.fff'Z'",CultureInfo.InvariantCulture),
                    r.Reference,r.Caption,r.Fc,r.Number.ToString("R",CultureInfo.InvariantCulture),
                    r.Validity,r.Quality.ToString(CultureInfo.InvariantCulture)));
            }
        });
    }
}
