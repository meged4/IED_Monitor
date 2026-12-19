using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace IEDMonitor;

public partial class MmsWindow
{
    private readonly MmsHistory history = new();
    private readonly Dictionary<string,int> colors = new();
    private readonly Dictionary<string,CheckBox> choices = new();
    private MmsSample[] visible = [];
    private bool selecting, exporting;

    void InitializeMonitor()
    {
        CurrentTab.Click += (_,_) => ShowPage(CurrentTab);
        ChartsTab.Click += (_,_) => ShowPage(ChartsTab);
        HistoryTab.Click += (_,_) => ShowPage(HistoryTab);
        LimitsTab.Click += (_,_) => ShowPage(LimitsTab);
        Period.SelectionChanged += (_,_) => {
            if (Period.SelectedIndex < 0) return;
            int seconds = MmsProfile.Periods[Period.SelectedIndex];
            history.Zoom(seconds == 0 ? null : TimeSpan.FromSeconds(seconds));
            SettingsChanged();
            UpdateMonitor();
        };
        Earlier.Click += (_,_) => Move(-1);
        Later.Click += (_,_) => Move(1);
        Latest.Click += (_,_) => Move(0);
        AllSignals.Click += (_,_) => SelectAll(true);
        NoSignals.Click += (_,_) => SelectAll(false);
        ExportHistory.Click += async (_,_) => await ChooseHistoryFile();
        ShowPage(CurrentTab);
    }

    void ShowPage(Button page)
    {
        CancelConfirmation();
        ProfilesPane.IsVisible = page == ProfilesTab;
        foreach (var button in new[] { CurrentTab, ChartsTab, HistoryTab, ProfilesTab })
        {
            button.Background = button == page ? Brush.Parse("#21607A") : Brushes.White;
            button.Foreground = button == page ? Brushes.White : Brush.Parse("#173650");
        }
        CurrentPane.IsVisible = page == CurrentTab;
        LimitsPane.IsVisible = page == LimitsTab;
        RefreshLimitTab();
        MonitorPane.IsVisible = page == HistoryTab || page == ChartsTab;
        HistoryPane.IsVisible = page == HistoryTab;
        TrendScroll.IsVisible = page == ChartsTab;
        UpdateMonitor();
    }

    void Move(int direction)
    {
        history.Move(direction);
        UpdateMonitor();
    }

    void SelectAll(bool selected)
    {
        selecting = true;
        foreach (var choice in choices.Values) choice.IsChecked = selected;
        selecting = false;
        SettingsChanged();
        UpdateMonitor();
    }

    void RecordCycle(MmsReading[] batch, bool first)
    {
        history.Append(batch,first);
        if (first && choices.Count == 0)
        {
            foreach (var r in batch.OrderBy(r => r.Fc).ThenBy(r => r.Reference))
            {
                colors.Add(r.Reference,colors.Count);
                var choice = new CheckBox {
                    Content = new StackPanel { Children = {
                        new TextBlock { Text = r.Name, FontWeight = FontWeight.SemiBold },
                        new TextBlock { Text = r.Caption, FontSize = 12, Foreground = Brush.Parse("#587188") }
                    }},
                    IsChecked = r.Name is "Hz" or "TotW" or "Ind1",
                    MinHeight = 46
                };
                ToolTip.SetTip(choice, r.Reference);
                choice.IsCheckedChanged += (_,_) => {
                    if (selecting || restoring) return;
                    SettingsChanged();
                    UpdateMonitor();
                };
                choices.Add(r.Reference,choice);
                ChannelChoices.Children.Add(choice);
            }
            CreateLimitChannels(batch);
            ReadProfiles();
        }
        ObserveLimits(batch);
        UpdateMonitor();
    }

    void UpdateMonitor()
    {
        if (restoring || !MonitorPane.IsVisible) return;
        var names = choices.Where(c => c.Value.IsChecked == true).Select(c => c.Key).ToHashSet();
        visible = history.Select(names);
        if (TrendScroll.IsVisible) Trends.Show(visible,colors,history.Start,history.End);
        if (HistoryPane.IsVisible) HistoryRows.ItemsSource = visible.Reverse().ToArray();
        ExportHistory.IsEnabled = !exporting && visible.Length > 0;
        Earlier.IsEnabled = history.Span != null && history.CanMoveBack;
        Later.IsEnabled = Latest.IsEnabled = !history.Following;
        MonitorEmpty.Text = history.Count == 0 ? "Подключите симулятор, чтобы начать запись." :
            names.Count == 0 ? "Выберите сигналы слева." :
            visible.Length == 0 ? "В этом интервале нет измерений." : "";
        PeriodLabel.Text = history.Count == 0 ? "" :
            $"{history.Start.UtcDateTime:dd.MM.yyyy HH:mm:ss.fff} — {history.End.UtcDateTime:dd.MM.yyyy HH:mm:ss.fff} UTC";
        HistoryCount.Text = $"Сигналов: {names.Count}    •    Измерений: {visible.Length}";
    }

    async Task ChooseHistoryFile()
    {
        // Capture the interval at the click, even if polling continues in the save dialog.
        var snapshot = visible;
        try
        {
            using var file = await StorageProvider.SaveFilePickerAsync(new() {
                Title = "Экспорт выбранных измерений",
                SuggestedFileName = $"MMS-{DateTime.UtcNow:yyyyMMdd-HHmmss}.csv",
                DefaultExtension = "csv", ShowOverwritePrompt = true,
                FileTypeChoices = [new("CSV") { Patterns = ["*.csv"] }]
            });
            if (file == null) return;
            await ExportAsync(file.TryGetLocalPath() ?? throw new IOException("Выберите локальную папку."),snapshot);
        }
        catch (Exception ex) { Report("Ошибка экспорта: " + ex.Message, Severity.Error); }
    }

    internal async Task ExportAsync(string path, MmsSample[]? snapshot = null)
    {
        var rows = snapshot ?? visible;
        exporting = true;
        ExportHistory.IsEnabled = false;
        try
        {
            await Task.Run(() => MmsHistory.Export(path,rows));
            if (!closed) Report($"Сохранено измерений: {rows.Length}   •   {Path.GetFileName(path)}",Severity.Info);
        }
        catch (Exception ex) { if (!closed) Report("Ошибка экспорта: " + ex.Message,Severity.Error); }
        finally
        {
            exporting = false;
            if (!closed) ExportHistory.IsEnabled = visible.Length > 0;
        }
    }
}
