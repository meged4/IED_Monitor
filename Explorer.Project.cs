using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace IEDMonitor;

public partial class Explorer
{
    const int FavoritesMode = 4;
    private Project project = null!;
    private string documentName = "";
    private bool busy;
    private bool confirmingClose;
    static readonly FilePickerFileType ProjectFilter = new("Проект IED Monitor") { Patterns = ["*.iedproj"] };

    void UpdateTitle()
    {
        Title = $"{documentName}{(project.Modified ? " *" : "")} — IED Monitor";
        FavoritesButton.Content = $"★  {project.Count}";
        SourceFile.Text = project.SourceName;
        ToolTip.SetTip(SourceFile, project.SourceName);
    }

    void SetBusy(bool value)
    {
        busy = value;
        IsEnabled = !value;
    }

    async Task<bool> SaveAs()
    {
        try
        {
            var suggested = Path.ChangeExtension(documentName, Project.Extension);
            using var file = await StorageProvider.SaveFilePickerAsync(new() {
                Title = "Сохранить проект с копией SCL",
                SuggestedFileName = suggested, DefaultExtension = "iedproj",
                FileTypeChoices = [ProjectFilter], ShowOverwritePrompt = true
            });
            if (file == null) return false;
            var path = file.TryGetLocalPath() ?? throw new IOException("Выберите локальную папку.");
            return await SaveProject(path);
        }
        catch (Exception ex) { Error(ex, "сохранения"); return false; }
    }

    public async Task<bool> SaveProject(string path)
    {
        SetBusy(true);
        try
        {
            await Task.Run(() => project.Save(path));
            project.MarkSaved();
            documentName = Path.GetFileName(path);
            UpdateTitle();
            Message($"Проект сохранён: {documentName}   •   Избранных сигналов: {project.Count}");
            return true;
        }
        catch (Exception ex) { Error(ex, "сохранения", Path.GetFileName(path)); return false; }
        finally { SetBusy(false); }
    }

    async Task<bool> CanReplace()
    {
        if (!project.Modified) return true;
        var dialog = new Window {
            Title = "IED Monitor", Width = 460, Height = 158, CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        Button Choice(string text, int result)
        {
            var button = new Button { Content = text };
            button.Click += (_, _) => dialog.Close(result);
            return button;
        }
        dialog.Content = new StackPanel {
            Margin = new Thickness(20), Spacing = 24,
            Children = {
                new TextBlock { Text = "Список избранного изменён. Сохранить проект?" },
                new StackPanel {
                    Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                    Spacing = 8, Children = { Choice("Отмена",0), Choice("Не сохранять",1), Choice("Сохранить…",2) }
                }
            }
        };
        var choice = await dialog.ShowDialog<int>(this);
        return choice == 1 || (choice == 2 && await SaveAs());
    }

    void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (busy || confirmingClose) { e.Cancel = true; return; }
        if (!project.Modified) return;
        e.Cancel = true;
        confirmingClose = true;
        Dispatcher.UIThread.Post(async () => {
            var close = await CanReplace();
            confirmingClose = false;
            if (close)
            {
                Closing -= OnClosing;
                Close();
            }
        });
    }

    void ShowFavorites()
    {
        var devices = new List<Node>();
        foreach (var root in project.Roots)
        {
            var signals = root.Leaves().Where(project.IsFavorite).ToList();
            if (signals.Count > 0)
                devices.Add(new(root.Name, "IED", root.Description, "", "", "", signals) { Path = root.Path });
        }
        var all = new Node("Все устройства", "★", "", "", "", "", devices) { Path = "Избранные сигналы" };
        Tree.ItemsSource = new[] { all };
        Tree.SelectedItem = all;
        if (Tree.ContainerFromItem(all) is TreeViewItem container) container.IsExpanded = true;
        SelectBranch(all);
    }

    void AddFavoriteButton(Node node)
    {
        var toggle = new Button {
            Name = "ToggleFavorite", Margin = new Thickness(0,0,0,12),
            Content = project.IsFavorite(node) ? "★  Из избранного" : "☆  В избранное"
        };
        toggle.Click += (_, _) => {
            project.Toggle(node);
            UpdateTitle();
            var verb = project.IsFavorite(node) ? "Добавлен" : "Удалён";
            Message($"{verb}: {node.Path}   •   Избранных сигналов: {project.Count}");
            if (Mode.SelectedIndex == FavoritesMode)
            {
                var query = Search.Text;
                ShowFavorites();
                Search.Text = query;
            }
            else
            {
                foreach (var row in entries.Where(r => ReferenceEquals(r.Item, node)))
                    row.IsFavorite = project.IsFavorite(node);
                ShowDetails(node);
            }
        };
        Details.Children.Add(toggle);
    }
}
