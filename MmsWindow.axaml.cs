using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace IEDMonitor;

public partial class MmsWindow : Window
{
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };
    MmsSession? session;
    MmsReading[] readings = [];
    bool closed, busy;
    int cycles;
    internal bool IsStopped => !busy && session == null && !timer.IsEnabled;
    public event Action<string,Severity>? Log;

    public MmsWindow()
    {
        InitializeComponent();
        InitializeLimits();
        InitializeMonitor();
        InitializeProfiles();
        ConnectButton.Click += async (_,_) => {
            if (session == null) await RefreshAsync();
            else await DisconnectAsync();
        };
        ReadButton.Click += async (_,_) => await RefreshAsync();
        timer.Tick += async (_,_) => await RefreshAsync();
        AutoRead.IsCheckedChanged += (_,_) => RestartTimer();
        Query.TextChanged += (_,_) => Filter();
        NodeFilter.SelectionChanged += (_,_) => Filter();
        Closed += (_,_) => {
            closed = true;
            timer.Stop();
            // A running native request owns the session until its finally block.
            if (!busy) Release();
        };
        Reset();
        State.Text = MmsSession.Available ? "Симулятор остановлен" : "Модуль MMS не собран. См. README.";
    }

    void RestartTimer()
    {
        timer.Stop();
        if (!closed && !busy && session != null && AutoRead.IsChecked == true) timer.Start();
    }

    void Busy(bool value)
    {
        busy = value;
        ConnectButton.IsEnabled = !value && MmsSession.Available;
        ReadButton.IsEnabled = !value && session != null;
        AutoRead.IsEnabled = session != null;
        RestartTimer();
    }

    void Reset()
    {
        AutoRead.IsChecked = false;
        Endpoint.Text = "Локальное подключение   •   127.0.0.1";
        ConnectButton.Content = "Подключить";
        readings = [];
        foreach (var channel in channels.Values) channel.Reset();
        RefreshLimitTab();
        cycles = 0;
        Query.Text = "";
        NodeFilter.ItemsSource = new[] { "Все узлы" };
        NodeFilter.SelectedIndex = 0;
        Filter();
        Busy(false);
    }

    void Release()
    {
        session?.Dispose();
        session = null;
    }

    async Task DisconnectAsync()
    {
        if (busy || session == null) return;
        Busy(true);
        State.Text = "Отключение…";
        var old = session;
        session = null;
        await Task.Run(old.Dispose);
        if (closed) { busy = false; return; }
        Reset();
        Report("Соединение закрыто. Симулятор остановлен.",Severity.Info);
    }

    void Report(string message, Severity level)
    {
        State.Text = message;
        State.Foreground = level == Severity.Error ? Brushes.Firebrick : Brush.Parse("#116968");
        ToolTip.SetTip(State,message);
        Log?.Invoke(message,level);
    }

    async Task RefreshAsync()
    {
        if (busy || closed) return;
        Busy(true);
        bool first = session == null;
        if (first) State.Text = "Запуск локального симулятора и чтение модели…";
        try
        {
            session ??= await Task.Run(MmsSession.Connect);
            if (closed) return;
            var result = await Task.Run(session.Read);
            if (closed) return;
            readings = result;
            RecordCycle(result, first);
            cycles++;
            if (first)
            {
                var nodes = readings.Select(r => r.Node).Distinct().Order().ToArray();
                NodeFilter.ItemsSource = new[] { "Все узлы" }.Concat(nodes).ToArray();
                NodeFilter.SelectedIndex = 0;
                Endpoint.Text = $"●   Подключено   •   127.0.0.1:{session.Port}";
                ConnectButton.Content = "Отключить";
                Report($"MMS   •   Узлов: {nodes.Length}   •   Объектов: {readings.Length}   •   Ind2 имитирует сомнительное качество",Severity.Info);
            }
            Filter();
        }
        catch (Exception ex)
        {
            Release();
            if (closed) return;
            Reset();
            Report("Ошибка MMS: " + ex.Message,Severity.Error);
        }
        finally
        {
            if (closed) { Release(); busy = false; }
            else Busy(false);
        }
    }

    void Filter()
    {
        var query = Query.Text?.Trim() ?? "";
        var selected = (Readings.SelectedItem as MmsReading)?.Reference;
        bool Match(string text) => text.Contains(query,StringComparison.OrdinalIgnoreCase);
        var visible = readings.Where(r => (NodeFilter.SelectedIndex <= 0 || r.Node == NodeFilter.SelectedItem as string)
            && (Match(r.Reference) || Match(r.Caption) || Match(r.Fc))).ToArray();
        Readings.ItemsSource = visible;
        if (selected != null) Readings.SelectedItem = visible.FirstOrDefault(r => r.Reference == selected);
        Count.Text = $"Показано: {visible.Length} из {readings.Length}    •    Циклов чтения: {cycles}";
        Empty.Text = !MmsSession.Available ? "Для сборки выполните dotnet msbuild tools/Mms.proj и пересоберите приложение." :
            readings.Length == 0 ? "Нажмите «Подключить», чтобы запустить локальный симулятор и прочитать его модель." :
            visible.Length == 0 ? "Совпадений нет" : "";
    }
}
