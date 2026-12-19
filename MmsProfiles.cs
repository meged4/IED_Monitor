using System.Text.Json;

namespace IEDMonitor;

internal sealed record SavedLimit(bool Enabled, LimitRange? Range);

internal sealed record MmsProfile(int PeriodSeconds, string[] Signals, Dictionary<string, SavedLimit> Limits)
{
    internal static readonly int[] Periods = [0, 10, 30, 60, 300];

    public void Validate(IEnumerable<string> signals, IEnumerable<string> analog)
    {
        if (!Periods.Contains(PeriodSeconds) || Signals == null || Signals.Distinct().Count() != Signals.Length ||
            Signals.Except(signals).Any() || Limits == null || !Limits.Keys.ToHashSet().SetEquals(analog))
            throw new InvalidDataException("Состав сигналов или период не подходит для этой модели.");
        foreach (var limit in Limits.Values)
        {
            if (limit == null || (limit.Enabled && limit.Range == null))
                throw new InvalidDataException("В профиле отсутствует порог.");
            limit.Range?.Validate();
        }
    }
}

internal sealed record MmsProfiles(int Version, MmsProfile Current, Dictionary<string, MmsProfile> Named)
{
    public const string DefaultName = "Учебный";
    public const string CurrentName = "Текущие настройки";
    const int MaxBytes = 1024 * 1024;
    static readonly JsonSerializerOptions Options = new() {
        WriteIndented = true, IgnoreReadOnlyProperties = true, RespectRequiredConstructorParameters = true,
        AllowDuplicateProperties = false
    };

    public static string DefaultPath()
    {
        var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData,
            Environment.SpecialFolderOption.DoNotVerify);
        if (string.IsNullOrEmpty(root)) throw new IOException("Не найдена папка данных пользователя.");
        return Path.Combine(root, "IEDMonitor", "mms-profiles.json");
    }

    public static void ValidateName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 60 || name != name.Trim() || name.Any(char.IsControl))
            throw new InvalidDataException("Введите имя профиля длиной от 1 до 60 символов.");
        if (name.Equals(DefaultName, StringComparison.OrdinalIgnoreCase) || name.Equals(CurrentName, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Имя «{name}» зарезервировано.");
    }

    public static MmsProfiles Read(string path, MmsProfile defaults, IEnumerable<string> signals)
    {
        FileStream input;
        try { input = File.OpenRead(path); }
        catch (IOException ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return new(1, defaults, new(StringComparer.OrdinalIgnoreCase));
        }
        using (input)
        {
            if (input.Length > MaxBytes) throw new InvalidDataException("Файл профилей больше 1 МБ.");
            var saved = JsonSerializer.Deserialize<MmsProfiles>(input, Options);
            if (saved is not { Version: 1, Named: not null, Current: not null })
                throw new InvalidDataException("Неизвестный формат профилей.");
            saved.Current.Validate(signals, defaults.Limits.Keys);
            var named = new Dictionary<string, MmsProfile>(StringComparer.OrdinalIgnoreCase);
            foreach (var (name, profile) in saved.Named)
            {
                ValidateName(name);
                if (profile == null || !named.TryAdd(name, profile))
                    throw new InvalidDataException("Пустой профиль или повторяющееся имя.");
                profile.Validate(signals, defaults.Limits.Keys);
            }
            return saved with { Named = named };
        }
    }

    public void Write(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        AtomicFile.Write(path, output => {
            JsonSerializer.Serialize(output, this, Options);
            if (output.Length > MaxBytes) throw new InvalidDataException("Файл профилей больше 1 МБ.");
        });
    }
}
