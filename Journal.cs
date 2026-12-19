using System.Globalization;
using Avalonia.Media;

namespace IEDMonitor;

public enum Severity { Info, Warning, Error }

public sealed record JournalEntry(DateTimeOffset Time, Severity Level, string FileName, string Message)
{
    public string Timestamp => Time.ToString("dd.MM.yyyy HH:mm:ss.fff", CultureInfo.InvariantCulture);
    public string LevelName => Level switch {
        Severity.Warning => "Предупреждение",
        Severity.Error => "Ошибка",
        _ => "Информация"
    };
    public IBrush Color => Level switch {
        Severity.Warning => Brushes.SaddleBrown,
        Severity.Error => Brushes.Firebrick,
        _ => Brushes.Teal
    };
}

internal sealed class Journal
{
    const int Capacity = 2000;
    readonly Queue<JournalEntry> events = new();
    public int Count => events.Count;

    public void Add(Severity level, string file, string message)
    {
        if (events.Count == Capacity) events.Dequeue();
        events.Enqueue(new(DateTimeOffset.Now, level, file, message));
    }

    public JournalEntry[] Filter(Severity? level, string query)
    {
        query = query.Trim();
        bool Match(string value) => value.Contains(query, StringComparison.OrdinalIgnoreCase);
        return events.Reverse().Where(e => (level == null || e.Level == level) &&
            (Match(e.Message) || Match(e.FileName) || Match(e.Timestamp))).ToArray();
    }

    public static void Export(string path, IEnumerable<JournalEntry> rows)
    {
        Csv.Write(path, writer => {
            writer.WriteLine("Время;Уровень;Файл;Сообщение");
            foreach (var row in rows)
            {
                var stamp = row.Time.ToString("yyyy-MM-dd HH:mm:ss.fff zzz", CultureInfo.InvariantCulture);
                writer.WriteLine(Csv.Line(stamp, row.LevelName, row.FileName, row.Message));
            }
        });
    }

}
