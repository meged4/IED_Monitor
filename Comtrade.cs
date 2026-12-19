using System.Globalization;
using System.Text;

namespace IEDMonitor;

public sealed record Signal(string Name, string Unit, bool Digital, double[] Values)
{
    public double Peak { get; } = Values.Where(double.IsFinite).Select(Math.Abs).DefaultIfEmpty().Max();
}

public sealed record Comtrade(string Station, string Start, string Format, double Frequency,
    double[] TimeMs, Signal[] Signals, bool HasSkew)
{
    private record Rate(double Hertz, int End);
    private record Descriptor(string Name, string Unit, double Gain, double Offset);

    public static Comtrade Read(Stream cfg, Stream dat)
    {
        try { return Decode(cfg, dat); }
        catch (EndOfStreamException) { throw new InvalidDataException("Запись DAT обрывается раньше указанного в CFG отсчёта."); }
        catch (FormatException) { throw new InvalidDataException("Некорректное число в CFG или DAT."); }
        catch (OverflowException) { throw new InvalidDataException("Число в CFG или DAT вне допустимого диапазона."); }
    }

    static double Number(string text)
    {
        var value = double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);
        return double.IsFinite(value) ? value : throw new FormatException();
    }

    static int Integer(string text) => int.Parse(text, CultureInfo.InvariantCulture);

    static string DataLine(StreamReader reader, int total)
    {
        // A binary file paired with an ASCII configuration may have no line breaks.
        var line = new StringBuilder();
        int limit = 128 + 64 * total;
        while (true)
        {
            int c = reader.Read();
            if (c < 0 && line.Length == 0) throw new EndOfStreamException();
            if (c == '\r' && reader.Peek() == '\n') reader.Read();
            if (c is -1 or '\r' or '\n') return line.ToString();
            if (line.Length >= limit) throw new InvalidDataException("Слишком длинная строка DAT.");
            line.Append((char)c);
        }
    }

    static Comtrade Decode(Stream cfg, Stream dat)
    {
        // Local recorders also produce legacy Cyrillic channel names.
        using var buffer = new MemoryStream();
        var block = new byte[8192];
        int length;
        while ((length = cfg.Read(block)) > 0)
        {
            if (buffer.Length + length > 4_194_304) throw new InvalidDataException("CFG превышает 4 МиБ.");
            buffer.Write(block, 0, length);
        }
        string text;
        try { text = new UTF8Encoding(false,true).GetString(buffer.ToArray()); }
        catch (DecoderFallbackException)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            text = Encoding.GetEncoding(1251).GetString(buffer.ToArray());
        }
        using var reader = new StringReader(text.TrimStart('\uFEFF'));
        string Line() => reader.ReadLine()?.Trim() ?? throw new InvalidDataException("Неполный файл CFG.");
        string[] Fields(int min)
        {
            var fields = Line().Split(',', StringSplitOptions.TrimEntries);
            return fields.Length >= min ? fields : throw new InvalidDataException("Недостаточно полей в CFG.");
        }

        var header = Fields(2);
        var counts = Fields(3);
        int ChannelCount(string field, char suffix) =>
            field.ToUpperInvariant().EndsWith(suffix) ? Integer(field[..^1]) : throw new InvalidDataException("Неверный тип канала CFG.");
        var analog = ChannelCount(counts[1], 'A');
        var digital = ChannelCount(counts[2], 'D');
        var total = Integer(counts[0]);
        if (analog < 0 || digital < 0 || total is < 1 or > 4096 || (long)analog + digital != total)
            throw new InvalidDataException("Некорректное количество каналов CFG.");

        var channels = new Descriptor[total];
        bool hasSkew = false;
        for (int i = 0; i < total; i++)
        {
            var fields = Fields(i < analog ? 10 : 3);
            if (i < analog)
            {
                hasSkew |= fields[7] != "" && Number(fields[7]) != 0;
                channels[i] = new(fields[1], fields[4], Number(fields[5]), Number(fields[6]));
            }
            else channels[i] = new(fields[1], "", 1, 0);
        }

        var frequency = Number(Line());
        var rateCount = Integer(Line());
        if (rateCount is < 0 or > 10000) throw new InvalidDataException("Неверное количество частот дискретизации.");
        var rates = new List<Rate>();
        int samples = 0;
        for (int i = 0; i < Math.Max(rateCount,1); i++)
        {
            var pair = Fields(2);
            var rate = new Rate(Number(pair[0]), Integer(pair[1]));
            if (rate.End <= samples || (rateCount > 0 && rate.Hertz <= 0))
                throw new InvalidDataException("Неверная частота или граница блока отсчётов.");
            samples = rate.End;
            rates.Add(rate);
        }
        if (samples < 2 || (long)samples * (total + 1) > 16_000_000)
            throw new InvalidDataException("Нужно от двух отсчётов и не более 16 млн значений с учётом времени.");
        var start = Line();
        _ = Line(); // trigger timestamp
        var format = Line().ToUpperInvariant();
        if (format is not ("ASCII" or "BINARY" or "BINARY32" or "FLOAT32"))
            throw new InvalidDataException($"Формат DAT {format} не поддерживается.");
        var factor = reader.ReadLine()?.Trim();
        var multiplier = string.IsNullOrEmpty(factor) ? 1 : Number(factor);
        if (multiplier <= 0) throw new InvalidDataException("Некорректный множитель времени.");

        var time = new double[samples];
        var data = channels.Select(_ => new double[samples]).ToArray();
        using var ascii = format == "ASCII" ? new StreamReader(dat, Encoding.UTF8, true, 8192, true) : null;
        using var binary = new BinaryReader(dat, Encoding.UTF8, leaveOpen:true);
        bool anyTime = false;
        int first = 0;
        for (int i = 0; i < samples; i++)
        {
            string[]? row = null;
            if (ascii != null)
            {
                row = DataLine(ascii, total).Split(',', StringSplitOptions.TrimEntries);
                if (row.Length != total + 2) throw new InvalidDataException($"DAT, строка {i+1}: неверное количество каналов.");
            }
            var sequence = row == null ? binary.ReadInt32() : Integer(row[0]);
            if (i == 0) first = sequence;
            if (first is not (0 or 1) || sequence != first + i)
                throw new InvalidDataException($"Нарушен порядок отсчётов DAT в строке {i+1}.");
            double stamp = row == null ? binary.ReadUInt32() : row[1] == "" ? 0 : Number(row[1]);
            if (stamp < 0) throw new InvalidDataException($"Отрицательная метка времени DAT у отсчёта {i+1}.");
            if (stamp == uint.MaxValue) stamp = 0;
            time[i] = stamp * multiplier / 1000;
            anyTime |= stamp != 0;
            for (int j = 0; j < analog; j++)
            {
                double raw = format switch {
                    "BINARY" => binary.ReadInt16(),
                    "BINARY32" => binary.ReadInt32(),
                    "FLOAT32" => binary.ReadSingle(),
                    _ => row![j+2] == "" ? double.NaN : Number(row[j+2])
                };
                if ((format == "BINARY" && raw == short.MinValue) || (format == "BINARY32" && raw == int.MinValue))
                    raw = double.NaN;
                var value = raw * channels[j].Gain + channels[j].Offset;
                if (double.IsInfinity(value)) throw new InvalidDataException("Переполнение значения аналогового канала.");
                data[j][i] = value;
            }
            int word = 0;
            for (int j = 0; j < digital; j++)
            {
                if (row == null && j % 16 == 0) word = binary.ReadUInt16();
                int bit = row == null ? (word >> (j % 16)) & 1 : Integer(row[analog+j+2]);
                if (bit is not (0 or 1)) throw new InvalidDataException($"DAT, строка {i+1}: ожидается дискретное значение 0 или 1.");
                data[analog+j][i] = bit;
            }
        }
        if (ascii != null)
        {
            while (ascii.Peek() >= 0 && char.IsWhiteSpace((char)ascii.Peek())) ascii.Read();
        }
        if ((ascii?.Read() ?? dat.ReadByte()) != -1)
            throw new InvalidDataException("В DAT больше отсчётов, чем указано в CFG.");

        // Prefer recorded timestamps. When absent, integrate each sample-rate segment.
        if (!anyTime && rateCount == 0)
            throw new InvalidDataException("Нет меток времени и частоты дискретизации.");
        int segment = 0;
        var origin = time[0];
        for (int i = 0; i < samples; i++)
        {
            if (i >= rates[segment].End) segment++;
            time[i] = anyTime ? time[i] - origin : i == 0 ? 0 : time[i-1] + 1000 / rates[segment].Hertz;
            if (!double.IsFinite(time[i]) || (i > 0 && time[i] <= time[i-1]))
                throw new InvalidDataException($"Метки времени DAT не возрастают у отсчёта {i+1}.");
        }
        var signals = channels.Select((c,i) => new Signal(c.Name, c.Unit, i >= analog, data[i])).ToArray();
        return new(header[0], start, format, frequency, time, signals, hasSkew);
    }
}
