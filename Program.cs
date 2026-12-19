namespace IEDMonitor;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;
using Avalonia.Media;
using Avalonia.Themes.Fluent;

public class App : Application
{
    [STAThread]
    public static void Main(string[] args) =>
        AppBuilder.Configure<App>().UsePlatformDetect().StartWithClassicDesktopLifetime(args);

    public override void Initialize()
    {
        Styles.Add(new FluentTheme());
        RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Light;
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = new Explorer();
        base.OnFrameworkInitializationCompleted();
    }
}

public record Row(Node Item, string Label) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    public bool IsFavorite
    {
        get;
        set { field = value; PropertyChanged?.Invoke(this, new(nameof(Caption))); }
    }
    public string Caption => IsFavorite ? "★  " + Label : Label;
    public string Display => Item.Kind == "FCDA" ? "" : Item.Value.Length == 0 ? "—" : Item.Value;
}

public partial class Explorer : Window
{
    private List<Node> modelRoots => project.Roots;
    private Node? lastData;
    private Node? branch;
    private List<Row> entries = [];

    private Oscillogram? scope;
    private MmsWindow? mms;
    internal string? MmsProfilePath { get; set; }

    public Explorer()
    {
        InitializeComponent();
        InitializeJournal();
        InitializeComparison();
        MmsButton.Click += (_, _) => {
            if (mms != null)
            {
                if (mms.WindowState == WindowState.Minimized) mms.WindowState = WindowState.Normal;
                mms.Activate();
                return;
            }
            mms = new MmsWindow { ProfilePath = MmsProfilePath };
            mms.Log += (text,level) => Message(text,level,"MMS");
            mms.Closed += (_, _) => mms = null;
            mms.Show(this);
        };
        WaveButton.Click += (_, _) => {
            if (scope != null)
            {
                if (scope.WindowState == WindowState.Minimized) scope.WindowState = WindowState.Normal;
                scope.Activate();
                return;
            }
            scope = new Oscillogram();
            scope.Log += (file, text, level) => Message(text, level, file);
            scope.Closed += (_, _) => scope = null;
            scope.Show(this);
        };
        Tree.SelectionChanged += (_, _) => {
            if (Tree.SelectedItem is Node node) SelectBranch(node);
        };
        Mode.SelectionChanged += (_, _) => SwitchMode();
        Search.TextChanged += (_, _) => Filter();
        Rows.SelectionChanged += (_, _) => ShowDetails((Rows.SelectedItem as Row)?.Item ?? branch);
        DemoButton.Click += async (_, _) => { if (await CanReplace()) Demo(); };
        SaveButton.Click += async (_, _) => await SaveAs();
        FavoritesButton.Click += (_, _) => Mode.SelectedIndex = FavoritesMode;
        Closing += OnClosing;
        OpenButton.Click += async (_, _) => await Open();
        Demo();
    }

    void Demo()
    {
        var demo = Scl.Demo();
        Bind(demo, "Demo.icd", demo.Roots[0].Children[0].Children[0].Children[1]);
        LogImport("Демонстрационная модель БМРЗ   •   Условные значения");
    }

    async Task Open(bool compare = false)
    {
        if (!compare && !await CanReplace()) return;
        string? selectedName = null;
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new() {
                Title = compare ? "Выберите второй файл для сравнения" : "Открыть SCL или проект IED Monitor",
                FileTypeFilter = [new("Модели и проекты") { Patterns = ["*.iedproj","*.icd","*.cid","*.scd","*.iid","*.scl","*.xml"] }, ProjectFilter, FilePickerFileTypes.All]
            });
            if (files.Count == 0) return;
            using var file = files[0];
            selectedName = file.Name;
            await using var stream = await file.OpenReadAsync();
            if (compare) await CompareModel(stream, file.Name);
            else await LoadModel(stream, file.Name);
        }
        catch (Exception ex) { Error(ex, compare ? "сравнения" : "открытия", selectedName); }
    }

    public async Task LoadModel(Stream input, string name)
    {
        SetBusy(true);
        SetStatus("Чтение файла…");
        try
        {
            var loaded = await Task.Run(() => Project.Read(input, name));
            Bind(loaded, name, loaded.Roots[0]);
            if (loaded.Count > 0) Mode.SelectedIndex = FavoritesMode;
            LogImport($"Устройств IED: {modelRoots.Count}   •   Избранных сигналов: {loaded.Count}   •   Значения из SCL");
        }
        catch (Exception ex) { Error(ex, file: name); }
        finally { SetBusy(false); }
    }

    void Bind(Project loaded, string name, Node initial)
    {
        CloseComparison();
        project = loaded;
        documentName = name;
        UpdateTitle();
        lastData = initial;
        if (Mode.SelectedIndex == 0) SwitchMode();
        else Mode.SelectedIndex = 0;
    }

    void SwitchMode()
    {
        var mode = Mode.SelectedIndex;
        FirstColumn.Text = mode switch { 1 => "Ссылка FCDA", 2 => "Отчёт", 3 => "Блок GOOSE", _ => "Атрибут" };
        LastColumn.Text = mode is 2 or 3 ? "Набор" : mode == 1 ? "" : "Значение";
        FcColumn.Text = mode is 2 or 3 ? "" : "FC";
        if (mode == FavoritesMode) { ShowFavorites(); return; }
        if (mode != 0)
        {
            var kind = mode switch { 1 => "DataSet", 2 => "ReportControl", _ => "GSEControl" };
            var groups = modelRoots.Select(root => new Node(root.Name, "IED", root.Description, "", "", "",
                root.Configurations().Where(c => c.Kind == kind).ToList()) { Path = root.Name }).ToList();
            Tree.ItemsSource = groups;
            Tree.SelectedItem = groups.FirstOrDefault(g => g.Children.Count > 0) ?? groups[0];
            foreach (var group in groups)
                if (Tree.ContainerFromItem(group) is TreeViewItem item) item.IsExpanded = true;
            SelectBranch((Node)Tree.SelectedItem!);
            return;
        }
        var model = modelRoots;
        var initial = lastData!;
        Tree.ItemsSource = model;
        Avalonia.Threading.Dispatcher.UIThread.Post(() => {
            ItemsControl parent = Tree;
            var current = model[0];
            while (parent.ContainerFromItem(current) is TreeViewItem container)
            {
                container.IsExpanded = true;
                container.UpdateLayout();
                if (current.Kind == "LDevice" || current.Children.Count == 0) break;
                current = current.Children[0];
                parent = container;
            }
        }, Avalonia.Threading.DispatcherPriority.Loaded);
        Tree.SelectedItem = initial;
        SelectBranch(initial);
    }

    void SelectBranch(Node node)
    {
        branch = node;
        if (Mode.SelectedIndex == 0) lastData = node;
        Location.Text = node.Path;
        ToolTip.SetTip(Location, node.Path);
        Search.Text = "";
        IEnumerable<Node> visible = Mode.SelectedIndex switch {
            1 => node.Kind == "IED" ? node.Children.SelectMany(set => set.Children) :
                 node.Kind == "DataSet" ? node.Children : [node],
            2 or 3 => node.Kind == "IED" ? node.Children : [node],
            FavoritesMode when node.Kind == "★" => node.Children.SelectMany(device => device.Children),
            _ => node.Leaves()
        };
        entries = visible.Select(n => new Row(n, node.Kind == "★" ? n.Path :
            ReferenceEquals(n,node) || node.Kind == "DataSet" ? n.Name :
            n.Path[(node.Path.Length+1)..]) { IsFavorite = project.IsFavorite(n) }).ToList();
        Filter();
    }

    void Filter()
    {
        var query = Search.Text?.Trim() ?? "";
        bool Matches(string text) => text.Contains(query, StringComparison.OrdinalIgnoreCase);
        var result = entries.Where(r => Matches(r.Item.Value) || Matches(r.Item.Fc) || Matches(r.Item.Context) || Matches(r.Label) || Matches(r.Item.Description) || Matches(r.Item.Type) || r.Item.Fields.Values.Any(Matches)).ToList();
        Rows.ItemsSource = result;
        Empty.Text = result.Count > 0 ? "" : query.Length > 0 ? "Совпадений нет" :
            Mode.SelectedIndex == FavoritesMode ? "Добавьте сигнал в свойствах атрибута модели" : "В этой ветви нет записей";
        Total.Text = $"Показано: {result.Count} из {entries.Count}" +
            (Mode.SelectedIndex == 0 ? "     •     —   значение отсутствует" : "");
        ShowDetails(branch);
    }

    void ShowDetails(Node? node)
    {
        Details.Children.Clear();
        if (node == null) return;
        void Add(string title, string value)
        {
            Details.Children.Add(new TextBlock { Text = title, Classes = { "label" } });
            Details.Children.Add(new SelectableTextBlock {
                Text = string.IsNullOrEmpty(value) ? "—" : value, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.None,
                Margin = new Thickness(0,4,0,17)
            });
        }
        if (project.IsSignal(node)) AddFavoriteButton(node);
        if (node.Kind == "★")
        {
            Add("Избранных сигналов",project.Count.ToString());
            Add("Файл модели",project.SourceName);
            return;
        }
        Add("Имя",node.Name);
        if (node.Context != "" && node.Context != node.Description) Add("Объект", node.Context);
        if (node.LinkedSet is Node set)
        {
            var open = new Button { Content = $"Открыть набор ({set.Children.Count})", Margin = new Thickness(0,0,0,12) };
            open.Click += (_, _) => {
                Mode.SelectedIndex = 1;
                var owner = Tree.Items.Cast<Node>().First(g => g.Children.Any(c => ReferenceEquals(c,set)));
                if (Tree.ContainerFromItem(owner) is TreeViewItem container) container.IsExpanded = true;
                Tree.SelectedItem = set;
            };
            Details.Children.Add(open);
        }
        if (node.Description != "") Add("Описание",node.Description);
        Add("Путь в модели",node.Path);
        Add("Элемент SCL",node.Kind);
        Add("Тип",node.Type);
        if (Mode.SelectedIndex is 0 or FavoritesMode)
        {
            Add("Функциональное ограничение",node.Fc);
            Add("Значение в файле",node.Value);
        }
        if (node.Kind == "DataSet") Add("Элементов FCDA",node.Value);
        foreach (var field in node.Fields)
        {
            if (field.Key is "name" or "desc") continue;
            Add(field.Key switch {
                "appID" => "GoID (appID)",
                "datSet" => "Набор данных",
                "confRev" => "Ревизия конфигурации",
                "bufTime" => "Время буферизации, мс",
                "intgPd" => "Период целостности, мс",
                "rptID" => "Идентификатор отчёта",
                _ => field.Key
            }, field.Value);
        }
    }
}
