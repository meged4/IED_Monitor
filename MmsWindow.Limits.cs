using System.Collections.ObjectModel;
using Avalonia.Media;

namespace IEDMonitor;

public partial class MmsWindow
{
    readonly Dictionary<string, LimitChannel> channels = new();
    readonly ObservableCollection<LimitEvent> deviations = new();

    void InitializeLimits()
    {
        DeviationRows.ItemsSource = deviations;
        ApplyLimits.Click += (_, _) => ApplySettings();
        DeviationRows.SelectionChanged += (_, _) => UpdateAcknowledgments();
        AckSelected.Click += (_, _) => {
            if (DeviationRows.SelectedItem is LimitEvent entry) Acknowledge([entry]);
        };
        AckAll.Click += (_, _) => Acknowledge(deviations.Where(e => e.CanAcknowledge).ToArray());
        UpdateAcknowledgments();
    }

    void Acknowledge(LimitEvent[] entries)
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var entry in entries)
        {
            if (entry.Acknowledge(now))
                Log?.Invoke($"Квитировано {entry.AckTip}   •   {entry.Message}", Severity.Info);
        }
        UpdateAcknowledgments();
    }

    void UpdateAcknowledgments()
    {
        int pending = deviations.Count(e => e.CanAcknowledge);
        AckSelected.IsEnabled = DeviationRows.SelectedItem is LimitEvent { CanAcknowledge: true };
        AckAll.IsEnabled = pending > 0;
        DeviationCount.Text = $"Событий: {deviations.Count}    •    Не квитировано: {pending}";
        EmptyDeviations.IsVisible = deviations.Count == 0;
    }

    void MarkDraft()
    {
        if (restoring) return;
        ApplyLimits.IsEnabled = true;
        LimitHint.Foreground = Brush.Parse("#995400");
        LimitHint.Text = "Есть изменения. До применения действуют прежние пороги.";
    }

    void ApplySettings()
    {
        var changes = new Dictionary<LimitChannel, LimitRange?>();
        foreach (var channel in channels.Values)
        {
            try
            {
                var range = channel.Draft();
                if (range != channel.Range) changes.Add(channel, range);
            }
            catch (FormatException error)
            {
                LimitHint.Foreground = Brushes.Firebrick;
                LimitHint.Text = $"{channel.Name} — {error.Message}";
                return;
            }
        }

        foreach (var (channel, range) in changes)
        {
            channel.Apply(range);
            Log?.Invoke($"{channel.Reference}   •   Пороги   •   {range?.Details ?? "Контроль отключён"}", Severity.Info);
        }
        LimitHint.Foreground = Brush.Parse("#116968");
        LimitHint.Text = changes.Count == 0 ? "Пороги не изменились." : "Новые пороги действуют со следующего опроса.";
        ApplyLimits.IsEnabled = false;
        SettingsChanged();
        RefreshLimitTab();
    }

    void CreateLimitChannels(MmsReading[] batch)
    {
        foreach (var reading in batch.Where(r => r.Fc == "MX").OrderBy(r => r.Name))
            channels.Add(reading.Reference, new(reading));
        foreach (var channel in channels.Values) channel.DraftChanged += MarkDraft;
        LimitEditors.ItemsSource = channels.Values.ToArray();
        LimitHint.Text = "Учебные пороги. Можно оставить одну границу пустой.";
    }

    void ObserveLimits(MmsReading[] batch)
    {
        foreach (var reading in batch)
        {
            if (!channels.TryGetValue(reading.Reference, out var channel)) continue;
            var entry = channel.Observe(history.Session, reading);
            if (entry == null) continue;
            if (deviations.Count == 2000) deviations.RemoveAt(deviations.Count - 1);
            deviations.Insert(0, entry);
            Log?.Invoke(entry.Message, entry.State == LimitState.Normal ? Severity.Info : Severity.Warning);
        }

        UpdateAcknowledgments();
        RefreshLimitTab();
    }

    void RefreshLimitTab()
    {
        var count = channels.Values.Count(c => c.State is LimitState.High or LimitState.Low or LimitState.Unavailable);
        LimitsTab.Content = count > 0 ? $"Отклонения  ·  {count}" : "Отклонения";
        LimitsTab.Background = count > 0 ? Brush.Parse("#B22933") :
            LimitsPane.IsVisible ? Brush.Parse("#21607A") : Brushes.White;
        LimitsTab.Foreground = count > 0 || LimitsPane.IsVisible ? Brushes.White : Brush.Parse("#173650");
    }
}
