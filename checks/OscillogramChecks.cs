using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using IEDMonitor;
using System.Text;

internal static class OscillogramChecks
{
    static MemoryStream Text(string s) => new(Encoding.UTF8.GetBytes(s));

    static string Config(string format, int digital = 1) =>
        $"Station,Recorder,1999\n{1+digital},1A,{digital}D\n1,Ia,A,,A,2.5,-1,0,-32767,32767,1,1,S\n" +
        string.Concat(Enumerable.Range(1,digital).Select(n => $"{n},DI{n},,,0\n")) +
        $"50\n1\n1000,3\n01/01/2026,00:00:00.000000\n01/01/2026,00:00:00.001000\n{format}\n2\n";

    static MemoryStream Binary(string format)
    {
        var bytes = new MemoryStream();
        using var writer = new BinaryWriter(bytes, Encoding.UTF8, true);
        for (int i = 0; i < 3; i++)
        {
            writer.Write(i+1);
            writer.Write(500*i);
            switch (format)
            {
                case "BINARY": writer.Write((short)(i-1)); break;
                case "BINARY32": writer.Write(70000*(i-1)); break;
                case "FLOAT32": writer.Write(0.5f*(i-1)); break;
            }
            writer.Write((ushort)(i == 1 ? 0x8001 : 0));
            writer.Write((ushort)(i == 2 ? 1 : 0));
        }
        bytes.Position = 0;
        return bytes;
    }

    public static void Run(Explorer window, string folder, string[] args,
        Action<bool,string> check, Action<Button> click, Action<Task> wait)
    {
        const string dat = "1,0,-1,0\n2,500,0,1\n3,1000,1,1\n";
        var cfg = Config("ASCII");
        var ascii = Comtrade.Read(Text(cfg), Text(dat));
        check(ascii.TimeMs.SequenceEqual(new double[] {0,1,2}) &&
            ascii.Signals[0].Values.SequenceEqual(new double[] {-3.5,-1,1.5}), "ASCII gain, offset, time multiplier");
        var variable = Comtrade.Read(Text(cfg.Replace("1\n1000,3","2\n1000,2\n2000,3")),
            Text("1,0,10,0\n2,0,,1\n3,0,20,0"));
        check(variable.TimeMs[2] == 1.5 && double.IsNaN(variable.Signals[0].Values[1]), "multiple rates and absent analogue");
        foreach (var (format, expected) in new[] { ("BINARY", -3.5), ("BINARY32", -175001.0), ("FLOAT32", -2.25) })
        {
            var record = Comtrade.Read(Text(Config(format,17)), Binary(format));
            check(record.Signals[0].Values[0] == expected && record.TimeMs[2] == 2 &&
                record.Signals[1].Values[1] == 1 && record.Signals[16].Values[1] == 1 &&
                record.Signals[17].Values[1] == 0 && record.Signals[17].Values[2] == 1,
                $"{format} little-endian values and 17 digital channels");
        }
        var cfgPath = Path.Combine(folder, "Test.CFG");
        var datPath = Path.Combine(folder, "Test.dat");
        File.WriteAllText(cfgPath, cfg);
        File.WriteAllText(datPath, dat);
        check(Oscillogram.FindPair([datPath]) == (cfgPath,datPath) &&
            Oscillogram.FindPair([datPath,cfgPath]) == (cfgPath,datPath), "pair association independent of extension case and order");
        bool mismatch = false;
        try { Oscillogram.FindPair(["One.cfg","Two.dat"]); }
        catch (IOException) { mismatch = true; }
        check(mismatch, "reject mismatched pair");

        var before = window.FindControl<TreeView>("Tree")!.SelectedItem;
        click(window.FindControl<Button>("WaveButton")!);
        var scope = window.OwnedWindows.OfType<Oscillogram>().Single();
        var plot = scope.FindControl<WavePlot>("Plot")!;
        var view = plot.View!;
        check(view.Record.Signals.Length == 5 && view.Duration == 180 && view.DeltaMs == 90 &&
              Math.Abs(view.Delta(view.Record.Signals[0]) + 21.59) < 1e-9 && view.Delta(view.Record.Signals[4]) == 1,
              "demo analogue and digital B minus A readings");
        if (args.Length > 6) scope.CaptureRenderedFrame()!.Save(args[6]);

        var origin = plot.TranslatePoint(new Point(300,110), scope)!.Value;
        Point At(double part) => new(origin.X + part * plot.PlotWidth, origin.Y);
        void Cursor(double part, MouseButton button)
        {
            scope.MouseDown(At(part), button);
            scope.MouseUp(At(part), button);
            Dispatcher.UIThread.RunJobs();
        }
        Cursor(0.4, MouseButton.Left);
        Cursor(0.1, MouseButton.Right);
        check(Math.Abs(view.DeltaMs + 54) < 0.5, "mouse measurement with reversed cursors");
        scope.MouseWheel(At(0.5), new Vector(0,1));
        Dispatcher.UIThread.RunJobs();
        check(view.Width == 135 && Math.Abs(view.Left-22.5) < 0.2, "wheel zoom at pointer");
        var left = view.Left;
        scope.MouseDown(At(0.5), MouseButton.Left);
        scope.MouseMove(At(0.45), RawInputModifiers.LeftMouseButton);
        scope.MouseUp(At(0.45), MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        check(view.Left > left && view.DeltaMs < 0, "drag pans without moving cursors");
        click(scope.FindControl<Button>("Fit")!);
        check(view.Left == 0 && view.Width == 180, "fit full trace");
        wait(scope.LoadRecording(Text(cfg),Text(dat),"Test.CFG"));
        check(plot.View!.Record.Station == "Station" && plot.View.Duration == 2, "replace recording in viewer");
        var previous = plot.View;
        wait(scope.LoadRecording(Text(cfg),Text("1,0,1,0\n"),"partial.cfg"));
        check(ReferenceEquals(previous, plot.View) && scope.FindControl<TextBlock>("Hint")!.Text!.Contains("Ошибка"),
              "reject truncated data and retain current trace");
        wait(scope.LoadRecording(Text(cfg), Text(dat.Replace("3,1000", "3,500")), "repeated.cfg"));
        check(ReferenceEquals(previous, plot.View) && scope.FindControl<TextBlock>("Hint")!.Text!.Contains("не возрастают"),
            "reject non-increasing timestamps");
        wait(scope.LoadRecording(Text(cfg), Text(dat + "\n4,1500,2,0"), "extra.cfg"));
        check(ReferenceEquals(previous, plot.View) && scope.FindControl<TextBlock>("Hint")!.Text!.Contains("больше отсчётов"),
            "reject unexpected extra sample after blank line");
        wait(scope.LoadRecording(Text(Config("BINARY",17)), Binary("BINARY"), "many.cfg"));
        var scroll = scope.FindControl<Avalonia.Controls.Primitives.ScrollBar>("Channels")!;
        scroll.Value = scroll.Maximum;
        Dispatcher.UIThread.RunJobs();
        check(scroll.IsVisible && plot.Offset > 0 && plot.Offset + plot.Available >= 18 * plot.Lane - 0.1,
            "scroll to last of 18 channels");
        click(scope.FindControl<Button>("WaveDemo")!);
        check(!scroll.IsVisible && plot.Offset == 0, "reset channel viewport on new record");
        scope.Close();
        check(ReferenceEquals(before,window.FindControl<TreeView>("Tree")!.SelectedItem), "preserve SCL tree");
    }
}
