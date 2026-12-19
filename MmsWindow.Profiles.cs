using Avalonia.Controls;
using Avalonia.Media;

namespace IEDMonitor;

public partial class MmsWindow
{
    internal string? ProfilePath { get; set; }
    MmsProfiles? profiles;
    MmsProfile? defaults;
    Button? confirmAction;
    bool restoring;

    void InitializeProfiles()
    {
        ProfilesTab.Click += (_, _) => ShowPage(ProfilesTab);
        ProfileList.SelectionChanged += (_, _) => PreviewProfile();
        SaveProfile.Click += (_, _) => SaveNamedProfile();
        LoadProfile.Click += (_, _) => LoadSelectedProfile();
        DeleteProfile.Click += (_, _) => DeleteSelectedProfile();
        ProfileName.TextChanging += (_, _) => CancelConfirmation();
    }

    MmsProfile CaptureProfile() => new(
        MmsProfile.Periods[Period.SelectedIndex],
        choices.Where(c => c.Value.IsChecked == true).Select(c => c.Key).ToArray(),
        channels.ToDictionary(c => c.Key, c => new SavedLimit(c.Value.Range != null, c.Value.LastRange)));

    void ReadProfiles()
    {
        defaults = CaptureProfile() with { PeriodSeconds = 0 };
        try
        {
            ProfilePath ??= MmsProfiles.DefaultPath();
            profiles = MmsProfiles.Read(ProfilePath, defaults, choices.Keys);
            RestoreProfile(profiles.Current);
            SaveProfile.IsEnabled = ProfileName.IsEnabled = true;
            RefreshProfiles(MmsProfiles.CurrentName);
            ProfileMessage("Текущие настройки сохраняются автоматически.");
        }
        catch (Exception ex)
        {
            profiles = null;
            var reason = ex is System.Text.Json.JsonException ? "Проверьте формат файла профилей." : ex.Message;
            ProfileMessage($"Автосохранение отключено. {reason} Файл: {ProfilePath}", true);
            Log?.Invoke(ProfileHint.Text!, Severity.Warning);
            ProfilesTab.Content = "Профили !";
        }
    }

    void RestoreProfile(MmsProfile profile)
    {
        restoring = true;
        try
        {
            foreach (var (reference, box) in choices)
                box.IsChecked = profile.Signals.Contains(reference);
            foreach (var (reference, channel) in channels)
                channel.Restore(profile.Limits[reference]);
            Period.SelectedIndex = Array.IndexOf(MmsProfile.Periods, profile.PeriodSeconds);
            history.Move(0);
            ApplyLimits.IsEnabled = false;
            LimitHint.Foreground = Brush.Parse("#587188");
            LimitHint.Text = "Можно оставить одну границу пустой.";
        }
        finally { restoring = false; }
        RefreshLimitTab();
        UpdateMonitor();
    }

    void SettingsChanged()
    {
        if (restoring || profiles == null) return;
        Persist(profiles with { Current = CaptureProfile() });
        if (ProfileList.SelectedItem as string == MmsProfiles.CurrentName) PreviewProfile();
    }

    bool Persist(MmsProfiles next)
    {
        try
        {
            next.Write(ProfilePath!);
            profiles = next;
            ProfilesTab.Content = "Профили";
            ProfileMessage("Текущие настройки сохраняются автоматически.");
            return true;
        }
        catch (Exception ex)
        {
            ProfilesTab.Content = "Профили !";
            ProfileMessage("Ошибка сохранения. " + ex.Message, true);
            Log?.Invoke(ProfileHint.Text!, Severity.Warning);
            return false;
        }
    }

    void RefreshProfiles(string selected)
    {
        ProfileList.ItemsSource = profiles!.Named.Keys.Order(StringComparer.CurrentCultureIgnoreCase)
            .Prepend(MmsProfiles.DefaultName).Prepend(MmsProfiles.CurrentName).ToArray();
        ProfileList.SelectedItem = selected;
        ProfileList.ScrollIntoView(selected);
        PreviewProfile();
    }

    MmsProfile SelectedProfile(string name) => name switch {
        MmsProfiles.CurrentName => CaptureProfile(),
        MmsProfiles.DefaultName => defaults!,
        _ => profiles!.Named[name]
    };

    void PreviewProfile()
    {
        CancelConfirmation();
        if (ProfileList.SelectedItem is not string name) return;
        var profile = SelectedProfile(name);
        ProfileTitle.Text = name;
        LoadProfile.IsEnabled = name != MmsProfiles.CurrentName;
        DeleteProfile.IsEnabled = profiles!.Named.ContainsKey(name);
        ProfilePeriod.Text = profile.PeriodSeconds == 0 ? "Вся история" : $"{profile.PeriodSeconds} с";
        ProfileSignals.Text = profile.Signals.Length == 0 ? "Ничего не выбрано" :
            string.Join("   ·   ", profile.Signals.Select(reference => reference.Split('.')[^1]));
        ProfileRules.ItemsSource = profile.Limits.Select(pair => new {
            Name = channels[pair.Key].Name,
            Caption = channels[pair.Key].Caption,
            Limits = pair.Value.Enabled ? pair.Value.Range!.ToString() : "Отключено",
            Hysteresis = pair.Value.Enabled ? pair.Value.Range!.Hysteresis.ToString() : "—",
            Delay = pair.Value.Enabled ? pair.Value.Range!.DelaySeconds.ToString() : "—"
        }).ToArray();
    }

    void SaveNamedProfile()
    {
        if (profiles == null) return;
        if (ApplyLimits.IsEnabled)
        {
            ProfileMessage("Сначала примените изменения на вкладке «Отклонения».", true);
            return;
        }
        string name = ProfileName.Text?.Trim() ?? "";
        try { MmsProfiles.ValidateName(name); }
        catch (InvalidDataException ex) { ProfileMessage(ex.Message, true); return; }
        if (profiles.Named.ContainsKey(name) && !Confirm(SaveProfile, $"Заменить профиль «{name}»?")) return;
        var snapshot = CaptureProfile();
        var named = new Dictionary<string, MmsProfile>(profiles.Named, profiles.Named.Comparer);
        named.Remove(name);
        named.Add(name, snapshot);
        if (!Persist(profiles with { Current = snapshot, Named = named })) return;
        ProfileName.Text = "";
        RefreshProfiles(name);
        ProfileMessage($"Сохранён профиль «{name}».");
    }

    void LoadSelectedProfile()
    {
        if (profiles == null || ProfileList.SelectedItem is not string name) return;
        if (ApplyLimits.IsEnabled && !Confirm(LoadProfile, "Сбросить неприменённые пороги?")) return;
        var selected = SelectedProfile(name);
        if (!Persist(profiles with { Current = selected })) return;
        RestoreProfile(selected);
        ProfileMessage($"Применён профиль «{name}». Пороги проверяются при следующем опросе.");
        Log?.Invoke($"Применён профиль «{name}».", Severity.Info);
    }

    void DeleteSelectedProfile()
    {
        if (profiles == null || ProfileList.SelectedItem is not string name || !profiles.Named.ContainsKey(name)) return;
        if (!Confirm(DeleteProfile, $"Удалить профиль «{name}»?")) return;
        var named = new Dictionary<string, MmsProfile>(profiles.Named, profiles.Named.Comparer);
        named.Remove(name);
        if (!Persist(profiles with { Current = CaptureProfile(), Named = named })) return;
        RefreshProfiles(MmsProfiles.CurrentName);
        ProfileMessage($"Удалён профиль «{name}». Текущие настройки сохранены.");
    }

    bool Confirm(Button button, string prompt)
    {
        if (confirmAction == button) return true;
        ProfileMessage(prompt + " Нажмите ещё раз для подтверждения.", true);
        confirmAction = button;
        return false;
    }

    void CancelConfirmation()
    {
        if (confirmAction == null) return;
        confirmAction = null;
        ProfileHint.Text = "";
        ToolTip.SetTip(ProfileHint, null);
    }

    void ProfileMessage(string message, bool warning = false)
    {
        confirmAction = null;
        ProfileHint.Text = message;
        ToolTip.SetTip(ProfileHint, message);
        ProfileHint.Foreground = Brush.Parse(warning ? "#A34D04" : "#116968");
    }
}
