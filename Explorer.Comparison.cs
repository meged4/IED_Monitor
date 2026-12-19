using Avalonia.Controls;

namespace IEDMonitor;

public partial class Explorer
{
    private List<Difference> differences = [];
    private List<Difference> filteredDifferences = [];

    void InitializeComparison()
    {
        CompareButton.Click += async (_, _) => await Open(compare: true);
        BackButton.Click += (_, _) => CloseComparison();
        ChangeFilter.SelectionChanged += (_, _) => FilterDifferences();
        SectionFilter.SelectionChanged += (_, _) => FilterDifferences();
        DiffSearch.TextChanged += (_, _) => FilterDifferences();
        DiffExport.Click += async (_, _) => await ChooseCsv(true);
    }

    void CloseComparison()
    {
        ComparisonPane.IsVisible = false;
        ModelPane.IsVisible = true;
        DiffRows.ItemsSource = null;
        differences = [];
        filteredDifferences = [];
    }

    public async Task CompareModel(Stream input, string name)
    {
        SetBusy(true);
        SetStatus("Сравнение моделей…");
        try
        {
            // Complete parsing and comparison before replacing an existing result.
            var result = await Task.Run(() => Comparison.Compare(modelRoots, Project.Read(input, name).Roots));
            BeforeName.Text = documentName;
            AfterName.Text = name;
            ToolTip.SetTip(BeforeName, documentName);
            ToolTip.SetTip(AfterName, name);
            ChangeFilter.SelectedIndex = SectionFilter.SelectedIndex = 0;
            DiffSearch.Text = "";
            differences = result;
            ModelPane.IsVisible = false;
            ComparisonPane.IsVisible = true;
            FilterDifferences();
            Message($"Сравнение {documentName} → {name}   •   Различий: {differences.Count}", file: name);
        }
        catch (Exception ex) { Error(ex, "сравнения", name); }
        finally { SetBusy(false); }
    }

    void FilterDifferences()
    {
        if (!ComparisonPane.IsVisible) return;
        var query = DiffSearch.Text?.Trim() ?? "";
        var section = (SectionFilter.SelectedItem as ComboBoxItem)?.Content as string;
        var change = ChangeFilter.SelectedIndex - 1;
        bool Match(string? value) => value?.Contains(query, StringComparison.OrdinalIgnoreCase) == true;
        filteredDifferences = differences.Where(d =>
            (change < 0 || (int)d.Change == change) &&
            (SectionFilter.SelectedIndex <= 0 || d.Section == section) &&
            (query.Length == 0 || Match(d.Path) || Match(d.Field) || Match(d.Before) || Match(d.After))).ToList();
        DiffRows.ItemsSource = filteredDifferences;
        DiffExport.IsEnabled = filteredDifferences.Count > 0;
        DiffEmpty.Text = differences.Count == 0 ? "В сравниваемых элементах различий нет" :
            filteredDifferences.Count == 0 ? "По фильтру различий нет" : "";
        DiffCount.Text = $"Показано: {filteredDifferences.Count} из {differences.Count}";
        AddedCount.Text = $"Добавлено: {filteredDifferences.Count(d => d.Change == Change.Added)}";
        RemovedCount.Text = $"Удалено: {filteredDifferences.Count(d => d.Change == Change.Removed)}";
        ModifiedCount.Text = $"Изменено: {filteredDifferences.Count(d => d.Change == Change.Modified)}";
    }

    public async Task ExportComparison(string path)
    {
        var rows = filteredDifferences;
        var first = BeforeName.Text!;
        var second = AfterName.Text!;
        SetBusy(true);
        try
        {
            if (rows.Count == 0) throw new InvalidOperationException("Нет различий для экспорта.");
            await Task.Run(() => Csv.Write(path, writer => {
                writer.WriteLine("Исходный файл;Второй файл;Изменение;Раздел;Путь;Поле;Было;Стало");
                foreach (var row in rows)
                    writer.WriteLine(Csv.Line(first, second, row.Label, row.Section, row.Path, row.Field, row.Left, row.Right));
            }));
            Message($"Экспортировано различий: {rows.Count}", file: Path.GetFileName(path));
        }
        catch (Exception ex) { Error(ex, "экспорта", Path.GetFileName(path)); }
        finally { SetBusy(false); }
    }
}
