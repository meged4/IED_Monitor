using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace IEDMonitor;

public partial class Oscillogram : Window
{
    public event Action<string,string,Severity>? Log;
    public Oscillogram()
    {
        InitializeComponent();
        Plot.Changed += Update;
        Plot.SizeChanged += (_,_) => Update();
        Channels.ValueChanged += (_,_) => {
            Plot.Offset = Channels.Value;
            Plot.InvalidateVisual();
        };
        PanLeft.Click += (_,_) => Pan(-0.25);
        PanRight.Click += (_,_) => Pan(0.25);
        ZoomIn.Click += (_,_) => { Plot.View?.Zoom(0.5); Plot.Refresh(); };
        ZoomOut.Click += (_,_) => { Plot.View?.Zoom(2); Plot.Refresh(); };
        Fit.Click += (_,_) => { Plot.View?.Fit(); Plot.Refresh(); };
        WaveOpen.Click += async (_,_) => await Open();
        WaveDemo.Click += (_,_) => Demo();
        Demo();
    }

    void Demo()
    {
        using var cfg = typeof(App).Assembly.GetManifestResourceStream("Feeder.cfg")!;
        using var dat = typeof(App).Assembly.GetManifestResourceStream("Feeder.dat")!;
        Display(Comtrade.Read(cfg,dat), "Демо   /   Feeder.cfg");
    }

    async Task Open()
    {
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new() {
                Title = "Выберите CFG или пару CFG и DAT с одинаковым именем",
                AllowMultiple = true,
                FileTypeFilter = [new("COMTRADE") { Patterns = ["*.cfg","*.CFG","*.dat","*.DAT"] },FilePickerFileTypes.All]
            });
            if (files.Count == 0) return;
            try
            {
                var paths = files.Select(f => f.TryGetLocalPath() ??
                    throw new IOException("Выберите файлы в локальной папке.")).ToArray();
                var (cfg,dat) = FindPair(paths);
                await using var config = File.OpenRead(cfg);
                await using var samples = File.OpenRead(dat);
                await LoadRecording(config,samples,Path.GetFileName(cfg));
            }
            finally { foreach (var file in files) file.Dispose(); }
        }
        catch (Exception ex) { Error("", ex); }
    }

    public static (string Config,string Data) FindPair(string[] paths)
    {
        static bool Has(string path, string ext) => Path.GetExtension(path).Equals(ext,StringComparison.OrdinalIgnoreCase);
        if (paths.Length == 1 && (Has(paths[0],".cfg") || Has(paths[0],".dat")))
        {
            var input = paths[0];
            var other = Has(input,".cfg") ? ".dat" : ".cfg";
            var matches = Directory.EnumerateFiles(Path.GetDirectoryName(Path.GetFullPath(input))!)
                .Where(p => Has(p,other) && Path.GetFileNameWithoutExtension(p)
                    .Equals(Path.GetFileNameWithoutExtension(input),StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
            if (matches.Length != 1) throw new IOException("Выберите оба файла CFG и DAT с одинаковым именем.");
            paths = [input, matches[0]];
        }
        if (paths.Length != 2 || !paths.Any(p => Has(p,".cfg")) || !paths.Any(p => Has(p,".dat")) ||
            !Path.GetFileNameWithoutExtension(paths[0]).Equals(Path.GetFileNameWithoutExtension(paths[1]), StringComparison.OrdinalIgnoreCase))
            throw new IOException("Нужна одна пара CFG и DAT с одинаковым именем.");
        return Has(paths[0],".cfg") ? (paths[0],paths[1]) : (paths[1],paths[0]);
    }

    public async Task LoadRecording(Stream cfg, Stream dat, string name)
    {
        WaveDemo.IsEnabled = WaveOpen.IsEnabled = false;
        Hint.Text = "Загрузка осциллограммы…";
        try
        {
            var record = await Task.Run(() => Comtrade.Read(cfg,dat));
            Display(record,name);
            Log?.Invoke(name, $"COMTRADE загружен. Отсчётов: {record.TimeMs.Length}", Severity.Info);
        }
        catch (Exception ex) { Error(name,ex); }
        finally { WaveDemo.IsEnabled = WaveOpen.IsEnabled = true; }
    }

    void Error(string file, Exception ex)
    {
        Hint.Text = "Ошибка COMTRADE: " + ex.Message;
        Hint.Foreground = Brushes.Firebrick;
        ToolTip.SetTip(Hint,Hint.Text);
        Log?.Invoke(file,Hint.Text,Severity.Error);
    }

    void Display(Comtrade record,string file)
    {
        FileTitle.Text = $"{file}   /   {record.Station}   /   {record.Start}";
        ToolTip.SetTip(FileTitle,FileTitle.Text);
        int analog = record.Signals.Count(c => !c.Digital);
        Metadata.Text = $"{record.Format}    •    {record.Frequency} Гц    •    {record.TimeMs.Length} отсч.    •    Аналоговых: {analog}    •    Дискретных: {record.Signals.Length-analog}";
        Hint.Text = (record.HasSkew ? "Сдвиг каналов не учтён.   " : "") +
            "ЛКМ — курсор A     •     ПКМ — курсор B     •     Колесо — масштаб     •     Перетаскивание — сдвиг     •     Δ = B − A";
        Hint.Foreground = record.HasSkew ? Brushes.SaddleBrown : Brush.Parse("#415D72");
        ToolTip.SetTip(Hint,Hint.Text);
        Channels.Value = 0;
        Plot.Load(record);
    }

    void Pan(double step)
    {
        var view = Plot.View!;
        view.PanTo(view.Left + step * view.Width);
        Plot.Refresh();
    }

    void Update()
    {
        if (Plot.View is not { } view) return;
        var times = view.Record.TimeMs;
        CursorA.Text = $"A    {times[view.A]:0.######} мс";
        CursorB.Text = $"B    {times[view.B]:0.######} мс";
        Interval.Text = $"Δt    {view.DeltaMs:0.######} мс";
        Scale.Text = $"Окно   {view.Left:0.###} — {view.Left+view.Width:0.###} мс     ·     ×{view.Duration/view.Width:0.##}";
        Channels.ViewportSize = Plot.Available;
        Channels.Maximum = Math.Max(0, Plot.Lane * view.Record.Signals.Length - Plot.Available);
        Channels.IsVisible = Channels.Maximum > 0.1;
        PanLeft.IsEnabled = view.Left > 0;
        PanRight.IsEnabled = view.Left + view.Width < view.Duration;
    }
}
