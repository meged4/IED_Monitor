using System.Text;

namespace IEDMonitor;

internal static class Csv
{
    public static void Write(string path, Action<StreamWriter> write)
    {
        if (!path.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Укажите расширение .csv.");
        AtomicFile.Write(path, output => {
            using var writer = new StreamWriter(output, new UTF8Encoding(true)) { NewLine = "\r\n" };
            write(writer);
        });
    }

    public static string Line(params string[] cells) => string.Join(';', cells.Select(Cell));

    static string Cell(string value)
    {
        // Keep file names and XML content as text when opened in spreadsheets.
        if (value.TrimStart() is [ '=' or '+' or '-' or '@', .. ]) value = "'" + value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }
}
