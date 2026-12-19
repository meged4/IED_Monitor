using System.ComponentModel;
using System.Globalization;

namespace IEDMonitor;

internal enum LimitState { Disabled, Waiting, Normal, Low, High, Unavailable, PendingLow, PendingHigh }

internal sealed record LimitRange(float? Low, float? High, float Hysteresis = 0, double DelaySeconds = 0)
{
    public static LimitRange Parse(string? lower, string? upper, string? hysteresis = null, string? delay = null)
    {
        static float? Bound(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            if (float.TryParse(text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture,
                    out float value) && float.IsFinite(value)) return value;
            throw new FormatException("Введите число с точкой или запятой.");
        }

        double seconds = 0;
        if (!string.IsNullOrWhiteSpace(delay) &&
            !double.TryParse(delay.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out seconds))
            throw new FormatException("Укажите выдержку в секундах.");
        var range = new LimitRange(Bound(lower), Bound(upper), Bound(hysteresis) ?? 0, seconds);
        range.Validate();
        return range;
    }

    public void Validate()
    {
        if (!float.IsFinite(Low ?? 0) || !float.IsFinite(High ?? 0) || !float.IsFinite(Hysteresis))
            throw new FormatException("Параметр выходит за пределы числового диапазона.");
        if (Low == null && High == null) throw new FormatException("Укажите хотя бы один порог.");
        if (Low >= High) throw new FormatException("Нижний порог должен быть меньше верхнего.");
        if (Hysteresis < 0 || (Low.HasValue && High.HasValue && Hysteresis >= (double)High.Value - Low.Value))
            throw new FormatException("Гистерезис должен быть ≥ 0 и меньше ширины диапазона.");
        static bool InvalidRelease(float? limit, float offset) =>
            limit is float value && (value + offset == value || !float.IsFinite(value + offset));
        if (Hysteresis > 0 && (InvalidRelease(Low, Hysteresis) || InvalidRelease(High, -Hysteresis)))
            throw new FormatException("Гистерезис выходит за пределы точности измерений.");
        if (!double.IsFinite(DelaySeconds) || DelaySeconds < 0 || DelaySeconds > TimeSpan.MaxValue.TotalSeconds)
            throw new FormatException("Укажите неотрицательную выдержку в секундах.");
    }

    public LimitState Evaluate(MmsReading reading, LimitState previous = LimitState.Normal)
    {
        if ((reading.Quality & 3) != 0 || !float.IsFinite(reading.Number)) return LimitState.Unavailable;
        if (reading.Number < Low) return LimitState.Low;
        if (reading.Number > High) return LimitState.High;
        if (previous == LimitState.High && reading.Number > High - Hysteresis) return LimitState.High;
        if (previous == LimitState.Low && reading.Number < Low + Hysteresis) return LimitState.Low;
        return LimitState.Normal;
    }

    public string Details => $"{this}   •   Гистерезис {Hysteresis}   •   Выдержка {DelaySeconds} с";
    public override string ToString() => Low == null ? $"≤ {High}" :
        High == null ? $"≥ {Low}" : $"{Low} … {High}";
}

internal sealed class LimitEvent(int session, MmsReading reading, LimitRange range, LimitState state) : INotifyPropertyChanged
{
    public int Session { get; } = session;
    public MmsReading Reading { get; } = reading;
    public LimitRange Range { get; } = range;
    public LimitState State { get; } = state;
    public DateTimeOffset? AcknowledgedAt { get; private set; }
    public bool CanAcknowledge => State != LimitState.Normal && AcknowledgedAt == null;
    public string AckStatus => State == LimitState.Normal ? "—" :
        AcknowledgedAt is { } time ? $"✓ {time:HH:mm:ss}" : "Ожидает";
    public string? AckTip => AcknowledgedAt?.ToString("dd.MM.yyyy HH:mm:ss.fff 'UTC'");
    public event PropertyChangedEventHandler? PropertyChanged;

    public bool Acknowledge(DateTimeOffset now)
    {
        if (!CanAcknowledge) return false;
        AcknowledgedAt = now.ToUniversalTime();
        PropertyChanged?.Invoke(this, new(nameof(AckStatus)));
        PropertyChanged?.Invoke(this, new(nameof(AckTip)));
        PropertyChanged?.Invoke(this, new(nameof(CanAcknowledge)));
        return true;
    }

    public string Label => State == LimitState.Normal ? "Возврат в норму" : State.Title();
    public string Color => State.Ink();
    public string Message => $"{Reading.Timestamp} UTC   •   Сеанс {Session}   •   {Reading.Reference}   •   " +
        $"{Label}   •   {Reading.Number} ({Reading.Caption})   •   {Range.Details}   •   {Reading.QualityCode}";
}

internal static class LimitStatus
{
    public static string Title(this LimitState state) => state switch {
        LimitState.Normal => "В норме",
        LimitState.High => "Выше порога",
        LimitState.Low => "Ниже порога",
        LimitState.PendingHigh => "Выдержка ↑",
        LimitState.PendingLow => "Выдержка ↓",
        LimitState.Unavailable => "Нет достоверных данных",
        LimitState.Waiting => "Ожидание опроса",
        _ => "Отключено"
    };

    public static string Ink(this LimitState state) => state switch {
        LimitState.Normal => "#00736D",
        LimitState.High => "#B22933",
        LimitState.Low => "#A34D04",
        LimitState.Unavailable => "#83530B",
        LimitState.PendingHigh or LimitState.PendingLow => "#226695",
        _ => "#587188"
    };
}

// Draft fields are independent of the active range and survive polling.
internal sealed class LimitChannel : INotifyPropertyChanged
{
    public string Reference { get; }
    public string Caption { get; }
    public string Name { get; }
    public event Action? DraftChanged;
    public string? Lower { get; set { if (field != value) { field = value; DraftChanged?.Invoke(); } } }
    public string? Upper { get; set { if (field != value) { field = value; DraftChanged?.Invoke(); } } }
    public string? Hysteresis { get; set { if (field != value) { field = value; DraftChanged?.Invoke(); } } } = "0";
    public string? Delay { get; set { if (field != value) { field = value; DraftChanged?.Invoke(); } } } = "0";
    public bool Enabled { get; set { if (field != value) { field = value; DraftChanged?.Invoke(); } } }
    public LimitRange? Range { get; private set; }
    public LimitRange? LastRange { get; private set; }
    public LimitState State { get; private set; }
    public string Status => State.Title();
    public string Color => State.Ink();
    public string Value { get; private set; } = "—";
    public event PropertyChangedEventHandler? PropertyChanged;
    DateTimeOffset pendingSince, lastSample;
    bool needsRecovery;

    public LimitChannel(MmsReading reading)
    {
        Reference = reading.Reference;
        Caption = reading.Caption;
        Name = reading.Name;
        Range = Name switch {
            "Hz" => new(49.97f, 50.03f),
            "TotW" => new(336, 349),
            _ => null
        };
        LastRange = Range;
        Enabled = Range != null;
        Lower = Range?.Low?.ToString();
        Upper = Range?.High?.ToString();
        Reset();
    }

    public LimitRange? Draft() => Enabled ? LimitRange.Parse(Lower, Upper, Hysteresis, Delay) : null;

    public void Apply(LimitRange? range)
    {
        if (Range == range) return;
        Range = range;
        if (range != null) LastRange = range;
        Restart();
    }

    public void Restore(SavedLimit saved)
    {
        Apply(saved.Enabled ? saved.Range : null);
        LastRange = saved.Range;
        Enabled = saved.Enabled;
        Lower = LastRange?.Low?.ToString();
        Upper = LastRange?.High?.ToString();
        Hysteresis = (LastRange?.Hysteresis ?? 0).ToString();
        Delay = (LastRange?.DelaySeconds ?? 0).ToString();
        PropertyChanged?.Invoke(this, new(null));
    }

    public void Reset()
    {
        SetValue("—");
        Restart();
    }

    void Restart()
    {
        needsRecovery = false;
        SetState(Range == null ? LimitState.Disabled : LimitState.Waiting);
    }

    public LimitEvent? Observe(int session, MmsReading reading)
    {
        SetValue(reading.Number.ToString());
        if (Range == null) return null;
        var next = Range.Evaluate(reading, State);
        if (State == next) return null;
        // Confirm only on a second or later sample in the same direction.
        if (Range.DelaySeconds > 0 && next is LimitState.High or LimitState.Low)
        {
            var pending = next == LimitState.High ? LimitState.PendingHigh : LimitState.PendingLow;
            if (State != pending || reading.Time < lastSample) pendingSince = reading.Time;
            lastSample = reading.Time;
            if ((reading.Time - pendingSince).TotalSeconds < Range.DelaySeconds)
            {
                if (State != pending) SetState(pending);
                return null;
            }
        }
        SetState(next);
        if (next == LimitState.Normal && !needsRecovery) return null;
        needsRecovery = next != LimitState.Normal;
        return new(session, reading, Range, next);
    }

    void SetValue(string value)
    {
        Value = value;
        PropertyChanged?.Invoke(this, new(nameof(Value)));
    }

    void SetState(LimitState state)
    {
        State = state;
        PropertyChanged?.Invoke(this, new(nameof(Status)));
        PropertyChanged?.Invoke(this, new(nameof(Color)));
        PropertyChanged?.Invoke(this, new(nameof(Range)));
    }
}
