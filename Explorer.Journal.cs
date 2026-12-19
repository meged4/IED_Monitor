using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace IEDMonitor;

public partial class Explorer
{
    readonly Journal journal = new();
    JournalEntry[] visibleEvents = [];

    void InitializeJournal()
    {
        JournalButton.Click += (_, _) => {
            JournalPane.IsVisible = !JournalPane.IsVisible;
            RefreshJournal();
        };
        JournalLevel.SelectionChanged += (_, _) => RefreshJournal();
        JournalSearch.TextChanged += (_, _) => RefreshJournal();
        ExportButton.Click += async (_, _) => await ChooseCsv(false);
    }

    void RefreshJournal()
    {
        JournalButton.Content = $"{(JournalPane.IsVisible ? "▼" : "▲")}  Журнал  ·  {journal.Count}";
        if (!JournalPane.IsVisible) return;
        var level = JournalLevel.SelectedIndex switch {
            1 => Severity.Info, 2 => Severity.Warning, 3 => Severity.Error, _ => (Severity?)null
        };
        visibleEvents = journal.Filter(level, JournalSearch.Text ?? "");
        JournalRows.ItemsSource = visibleEvents;
        JournalCount.Text = $"{visibleEvents.Length} из {journal.Count}";
        JournalEmpty.IsVisible = visibleEvents.Length == 0;
        ExportButton.IsEnabled = visibleEvents.Length > 0;
        if (visibleEvents.Length > 0) JournalRows.ScrollIntoView(0);
    }

    void SetStatus(string text)
    {
        Status.Foreground = Foreground;
        Status.Text = text;
        Avalonia.Controls.ToolTip.SetTip(Status, text);
    }

    void Message(string text, Severity level = Severity.Info, string? file = null)
    {
        SetStatus(text);
        journal.Add(level, file ?? documentName, text);
        RefreshJournal();
        if (level == Severity.Error) Status.Foreground = Brushes.Firebrick;
    }

    void Error(Exception ex, string operation = "открытия", string? file = null) =>
        Message($"Ошибка {operation}: {ex.Message}", Severity.Error, file ?? "");

    void LogImport(string summary)
    {
        journal.Add(Severity.Info, documentName, summary);
        foreach (var warning in project.Warnings.Messages)
            journal.Add(Severity.Warning, documentName, warning);
        SetStatus(project.Warnings.Count == 0 ? summary : $"{summary}   •   Предупреждений: {project.Warnings.Count}");
        if (project.Warnings.Count > 0) Status.Foreground = Brushes.SaddleBrown;
        RefreshJournal();
    }

    async Task ChooseCsv(bool differences)
    {
        try
        {
            using var file = await StorageProvider.SaveFilePickerAsync(new() {
                Title = differences ? "Экспорт видимых различий" : "Экспорт видимых событий",
                SuggestedFileName = differences ? $"SCL-Diff-{DateTime.Now:yyyyMMdd-HHmmss}.csv" : $"IEDMonitor-{DateTime.Now:yyyyMMdd-HHmmss}.csv",
                DefaultExtension = "csv", ShowOverwritePrompt = true,
                FileTypeChoices = [new("CSV") { Patterns = ["*.csv"] }]
            });
            if (file == null) return;
            var path = file.TryGetLocalPath() ?? throw new IOException("Выберите локальную папку.");
            if (differences) await ExportComparison(path);
            else await ExportJournal(path);
        }
        catch (Exception ex) { Error(ex, "экспорта"); }
    }

    public async Task ExportJournal(string path)
    {
        var snapshot = visibleEvents;
        SetBusy(true);
        try
        {
            if (snapshot.Length == 0) throw new InvalidOperationException("Нет событий для экспорта.");
            await Task.Run(() => Journal.Export(path, snapshot));
            Message($"Экспортировано событий: {snapshot.Length}", Severity.Info, Path.GetFileName(path));
        }
        catch (Exception ex) { Error(ex, "экспорта", Path.GetFileName(path)); }
        finally { SetBusy(false); }
    }
}
