using Avalonia.VisualTree;
using IEDMonitor;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;

internal static class MmsChecks
{
    static void TimedLimits(Action<bool,string> check)
    {
        var time = DateTimeOffset.Parse("2026-03-01T23:59:59Z");
        MmsReading Hz(float value, int ms, uint q = 0) =>
            new("Meter/MMXU1", "Hz", "MX", value, q, time.AddMilliseconds(ms));
        var channel = new LimitChannel(Hz(50, 0));
        LimitEvent Poll(float value, int ms, uint q = 0) => channel.Observe(1, Hz(value, ms, q));
        var range = LimitRange.Parse("48", "52", "0,5", "1.25");
        check(range == new LimitRange(48,52,0.5f,1.25), "hysteresis and fractional delay parsed in signal units and seconds");
        bool Invalid(string h, string delay)
        {
            try { LimitRange.Parse("48", "52", h, delay); return false; }
            catch (FormatException) { return true; }
        }
        check(Invalid("-1","0") && Invalid("4","1") && Invalid("NaN","0") &&
            Invalid("0","-1") && Invalid("0","Infinity") && Invalid("0","abc"), "reject invalid hysteresis and delay");
        channel.Apply(range);
        check(Poll(53,0) == null && channel.State == LimitState.PendingHigh &&
            Poll(53,1249) == null && Poll(52,1250) == null && channel.State == LimitState.Normal,
            "short excursion and exact threshold cancel pending alarm without recovery");
        check(Poll(53,1300) == null && Poll(47,2400) == null && channel.State == LimitState.PendingLow &&
            Poll(47,2550) == null && Poll(47,3650)?.State == LimitState.Low, "direction change restarts delay");
        check(Poll(48.49f,3800) == null && channel.State == LimitState.Low &&
            Poll(48.5f,3900)?.State == LimitState.Normal, "inclusive low hysteresis release");
        check(Poll(53,4000) == null && Poll(53,4900,3)?.State == LimitState.Unavailable &&
            Poll(53,5250) == null && channel.State == LimitState.PendingHigh, "invalid quality aborts timing immediately");
        check(Poll(53,6100) == null && Poll(53,6000) == null && Poll(53,6500) == null,
            "backwards clock restarts delay");
        var alarm = Poll(53,7250)!;
        check(alarm.State == LimitState.High && alarm.Reading.Time == time.AddMilliseconds(7250) && alarm.CanAcknowledge,
            "alarm recorded at confirming measurement");
        var ack = time.AddSeconds(8).ToOffset(TimeSpan.FromHours(3));
        check(alarm.Acknowledge(ack) && !alarm.Acknowledge(ack.AddHours(1)) && !alarm.CanAcknowledge &&
            alarm.AcknowledgedAt == ack && alarm.AcknowledgedAt.Value.Offset == TimeSpan.Zero &&
            Poll(51.51f,8100) == null && channel.State == LimitState.High, "one UTC acknowledgment leaves alarm active");
        var recovery = Poll(51.5f,8200)!;
        check(recovery.State == LimitState.Normal && !recovery.Acknowledge(ack), "high hysteresis release requires no acknowledgment");
        check(Poll(53,8300) == null && Poll(53,9550)!.CanAcknowledge, "new excursion needs new acknowledgment");
        channel.Reset();
        Poll(53,10000);
        channel.Reset();
        check(Poll(53,12000) == null && channel.State == LimitState.PendingHigh, "disconnect cancels pending timer");
        channel.Apply(new(null, 52, 1, 0.5));
        check(Poll(54,13000) == null && Poll(54,13500)?.State == LimitState.High &&
            Poll(52,13600) == null && Poll(51,13700)?.State == LimitState.Normal, "edited one-sided rule starts fresh");
    }

    public static void Limits(Action<bool,string> check)
    {
        TimedLimits(check);
        var time = DateTimeOffset.UtcNow;
        MmsReading Hz(float value, uint quality = 0) => new("Meter/MMXU1", "Hz", "MX", value, quality, time);
        var channel = new LimitChannel(Hz(50));
        var range = LimitRange.Parse("49,97", "50.03");
        check(range == channel.Range && range.Evaluate(Hz(49.97f)) == LimitState.Normal &&
            range.Evaluate(Hz(50.03f)) == LimitState.Normal, "limits include both endpoints and accept decimal comma");
        check(LimitRange.Parse("", "51").Evaluate(Hz(-20)) == LimitState.Normal &&
            LimitRange.Parse("49", null).Evaluate(Hz(100)) == LimitState.Normal, "single sided limits");
        foreach (var (a,b) in new[] { ("",""), ("NaN",""), ("","Infinity"), ("50","49"), ("50","50"), ("1,2.3","") })
        {
            try { LimitRange.Parse(a,b); throw new Exception("Invalid range accepted"); }
            catch (FormatException) { }
        }
        check(channel.Observe(1, Hz(50)) == null && channel.State == LimitState.Normal, "no initial recovery");
        var alarm = channel.Observe(1, Hz(50.0301f));
        check(alarm?.State == LimitState.High && alarm.Reading.Time == time && channel.Observe(1, Hz(51)) == null,
            "compare full precision and report a sustained excursion once");
        check(channel.Observe(1, Hz(49))?.State == LimitState.Low &&
            channel.Observe(1, Hz(50))?.State == LimitState.Normal &&
            channel.Observe(1, Hz(50)) == null, "direct high to low transition and single recovery");
        check(channel.Observe(1, Hz(55,3))?.State == LimitState.Unavailable &&
            channel.Observe(1, Hz(float.NaN)) == null && channel.Observe(1, Hz(55))?.State == LimitState.High,
            "untrusted readings do not trigger numerical limits");
        channel.Apply(null);
        check(channel.Observe(1, Hz(55)) == null && channel.State == LimitState.Disabled, "disabled limit stays silent");
        channel.Apply(new(45, 54));
        check(channel.Observe(1, Hz(55))?.State == LimitState.High && alarm!.Range == range,
            "new configuration preserves previous event range");
        channel.Reset();
        check(channel.Value == "—" && channel.Observe(2, Hz(55))?.Session == 2, "fresh evaluation on reconnect");
    }
    public static void History(Action<bool,string> check)
    {
        var h = new MmsHistory(4);
        var origin = DateTimeOffset.Parse("2026-01-01T23:59:50Z");
        void Add(int seconds, bool first = false) => h.Append([
            new("Meter/MMXU1", "Hz", "MX", 50.123456f, 0, origin.AddSeconds(seconds)),
            new("Meter/GGIO1", "Ind2", "ST", 1, 3, origin.AddSeconds(seconds))
        ],first);
        var names = new HashSet<string> { "Meter/MMXU1.Hz" };
        Add(0,true);
        Add(5);
        Add(10);
        Add(15);
        h.Zoom(TimeSpan.FromSeconds(10));
        check(h.Start == origin.AddSeconds(5) && h.Select(names).Length == 3, "history UTC span includes endpoints across midnight");
        h.Move(-1);
        check(!h.Following && h.End == origin.AddSeconds(10), "browse earlier measurements");
        Add(20,true);
        check(h.Count == 4 && h.Start == origin.AddSeconds(5) && h.End == origin.AddSeconds(15),
            "history rolls off oldest cycle and clamps interval");
        h.Move(1);
        check(h.Following && h.End == origin.AddSeconds(20), "forward navigation resumes polling view at last sample");
        h.Move(-1);
        h.Move(0);
        check(h.Following && h.End == origin.AddSeconds(20) && h.Select(names)[^1].Session == 2, "resume latest readings after reconnect");
        h.Zoom(null);
        check(h.Select(names).Length == 4 && h.Select(names)[0].Reading.Number == 50.123456f, "history keeps unrounded values");
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var file = Path.Combine(folder.FullName, "history.csv");
            MmsHistory.Export(file,h.Select(names));
            var lines = File.ReadAllLines(file);
            check(lines.Length == 5 && lines[^1].Contains("2026-01-02 00:00:10.000Z") &&
                lines[^1].Contains(50.123456f.ToString("R",System.Globalization.CultureInfo.InvariantCulture)) && !lines[^1].Contains("Ind2"), "CSV numeric precision, timestamps and signal scope");
            bool rejected = false;
            try { MmsHistory.Export(file,[]); }
            catch (InvalidOperationException) { rejected = true; }
            check(rejected && File.ReadAllLines(file).Length == 5, "empty CSV export cannot erase history");
        }
        finally { folder.Delete(true); }
    }

    public static void Transport(Action<bool,string> check)
    {
        using var session = MmsSession.Connect();
        var first = session.Read();
        check(first.Length == 7 && first.Select(r => r.Node).Distinct().Count() == 3,
            "MMS server directory, three logical nodes, seven objects");
        var hz = first.Single(r => r.Reference == "DemoLD0/MMXU1.Hz");
        check(hz.Fc == "MX" && hz.Value == "50" && hz.Quality == 0, "MMS float and good quality");
        check(first.Any(r => r.Name == "Ind2" && r.Fc == "ST" && r.Value == "0" && r.Quality == 3),
            "MMS Boolean and questionable quality");
        Thread.Sleep(20);
        var next = session.Read().Single(r => r.Name == "Hz");
        check(next.Time > hz.Time && next.Value != hz.Value &&
            (DateTimeOffset.UtcNow - next.Time).Duration() < TimeSpan.FromSeconds(5),
            "MMS changed value and UTC timestamp");
    }
    public static void Viewer(Explorer main, string[] args, Action<bool,string> check, Action<Button> click)
    {
        if (!MmsSession.Available)
        {
            Console.WriteLine("SKIP MMS module not built (dotnet msbuild tools/Mms.proj)");
            return;
        }
        var directory = Directory.CreateTempSubdirectory();
        main.MmsProfilePath = Path.Combine(directory.FullName, "mms-profiles.json");
        try { CheckWindow(main, args, check, click); }
        finally
        {
            main.MmsProfilePath = null;
            directory.Delete(true);
        }
    }

    static void CheckWindow(Explorer main, string[] args, Action<bool,string> check, Action<Button> click)
    {
        Transport(check);
        var tree = main.FindControl<TreeView>("Tree")!;
        var selected = tree.SelectedItem;
        click(main.FindControl<Button>("MmsButton")!);
        var window = main.OwnedWindows.OfType<MmsWindow>().Single();
        var connect = window.FindControl<Button>("ConnectButton")!;
        var refresh = window.FindControl<Button>("ReadButton")!;
        var rows = window.FindControl<ListBox>("Readings")!;
        var filter = window.FindControl<ComboBox>("NodeFilter")!;
        var search = window.FindControl<TextBox>("Query")!;
        var auto = window.FindControl<CheckBox>("AutoRead")!;
        var state = window.FindControl<TextBlock>("State")!;
        void Until(Func<bool> done)
        {
            if (done()) return;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
            // Run the actual event loop: RunJobs alone does not service DispatcherTimer.
            var probe = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(25) };
            probe.Tick += (_,_) => { if (done()) timeout.Cancel(); };
            probe.Start();
            try { Dispatcher.UIThread.MainLoop(timeout.Token); }
            finally { probe.Stop(); }
            if (!done()) throw new TimeoutException(state.Text);
            Dispatcher.UIThread.RunJobs();
        }
        check(!refresh.IsEnabled && rows.ItemCount == 0, "MMS idle before explicit connection");
        click(connect);
        Until(() => connect.IsEnabled);
        check(rows.ItemCount == 7 && refresh.IsEnabled && filter.ItemCount == 4, "MMS connected with node list");
        check(auto.Bounds.Width > 0 && auto.Bounds.Right <= refresh.Bounds.Left, "polling checkbox and refresh button do not overlap");
        if (args.Length > 7) window.CaptureRenderedFrame()!.Save(args[7]);
        filter.SelectedItem = "DemoLD0/MMXU1";
        Dispatcher.UIThread.RunJobs();
        check(rows.ItemCount == 4, "MMS logical node filter");
        search.Text = "частота";
        Dispatcher.UIThread.RunJobs();
        MmsReading Hz() => rows.Items.Cast<MmsReading>().Single();
        var before = Hz();
        click(refresh);
        Until(() => refresh.IsEnabled);
        check(Hz().Value != before.Value && Hz().Time > before.Time, "MMS manual refresh keeps search");
        var stamp = Hz().Time;
        auto.IsChecked = true;
        Until(() => Hz().Time > stamp);
        check(Hz().Quality == 0, "MMS periodic polling");
        var charts = window.FindControl<Button>("ChartsTab")!;
        var historyTab = window.FindControl<Button>("HistoryTab")!;
        var table = window.FindControl<ListBox>("HistoryRows")!;
        var export = window.FindControl<Button>("ExportHistory")!;
        click(charts);
        var signals = window.FindControl<StackPanel>("ChannelChoices")!.Children.Cast<CheckBox>().ToArray();
        check(signals.Length == 7 && signals.Count(s => s.IsChecked == true) == 3, "independent MMS chart selection");
        if (args.Length > 8)
        {
            // Capture an actual periodic trace for the README.
            for (var i = 0; i < 22; i++)
            {
                var last = Hz().Time;
                Until(() => Hz().Time > last);
            }
            window.CaptureRenderedFrame()!.Save(args[8]);
        }
        click(historyTab);
        var total = table.ItemCount;
        check(total >= 9 && total % 3 == 0, "record all cycles even with current table filtered");
        Until(() => table.ItemCount > total);
        auto.IsChecked = false;
        var cycles = table.ItemCount / 3;
        var limitsTab = window.FindControl<Button>("LimitsTab")!;
        var events = window.FindControl<ListBox>("DeviationRows")!;
        var editors = window.FindControl<ItemsControl>("LimitEditors")!;
        var apply = window.FindControl<Button>("ApplyLimits")!;
        click(limitsTab);
        var channels = editors.Items.Cast<LimitChannel>().ToArray();
        var frequency = channels.Single(c => c.Name == "Hz");
        check(channels.Length == 4 && channels.Count(c => c.Enabled) == 2 && events.ItemCount > 0,
            "monitor all MX regardless of node, search or chart selection");
        var activeCount = channels.Count(c => c.State is LimitState.High or LimitState.Low);
        check(activeCount > 0 && limitsTab.Content!.ToString()!.EndsWith(activeCount.ToString()) && !apply.IsEnabled,
            "active deviation count before settings edits");
        var ack = window.FindControl<Button>("AckSelected")!;
        var ackAll = window.FindControl<Button>("AckAll")!;
        var alarms = events.Items.Cast<LimitEvent>().Where(e => e.CanAcknowledge).ToArray();
        check(!ack.IsEnabled && ackAll.IsEnabled && alarms.Length > 0, "unacknowledged alarm available");
        var log = new List<string>();
        window.Log += (message, _) => log.Add(message);
        events.SelectedItem = alarms[0];
        Dispatcher.UIThread.RunJobs();
        check(ack.IsEnabled, "selected alarm enables acknowledgment");
        click(ack);
        check(!ack.IsEnabled && alarms[0].AcknowledgedAt != null && alarms.Skip(1).All(e => e.CanAcknowledge) &&
            log.Count == 1 && log[0].Contains("Квитировано") && log[0].Contains(alarms[0].Reading.Reference) &&
            channels.Count(c => c.State is LimitState.High or LimitState.Low) == activeCount,
            "individual acknowledgment updates log without clearing active alarms");
        Until(() => events.GetVisualDescendants().OfType<TextBlock>().Any(t =>
            t.DataContext == alarms[0] && t.Text == alarms[0].AckStatus));
        if (args.Length > 10)
        {
            bool rendered = false;
            window.RequestAnimationFrame(_ => rendered = true);
            Until(() => rendered);
            window.CaptureRenderedFrame()!.Save(args[10]);
        }
        if (alarms.Length > 1) click(ackAll);
        check(!ackAll.IsEnabled && alarms.All(e => !e.CanAcknowledge) && log.Count == alarms.Length,
            "acknowledge remaining alarms once");
        var bounds = editors.GetVisualDescendants().OfType<TextBox>().Where(t => t.Name == "UpperLimit").ToArray();
        var hzUpper = bounds.Single(t => t.DataContext == frequency);
        var wattsUpper = bounds.Single(t => ((LimitChannel)t.DataContext!).Name == "TotW");
        hzUpper.Text = "50,5";
        Dispatcher.UIThread.RunJobs();
        check(apply.IsEnabled && frequency.Range!.High == 50.03f, "draft leaves active thresholds unchanged");
        auto.IsChecked = true;
        var oldTime = Hz().Time;
        Until(() => Hz().Time > oldTime);
        auto.IsChecked = false;
        cycles++;
        check(hzUpper.Text == "50,5" && frequency.Range!.High == 50.03f, "automatic poll preserves edited field");
        wattsUpper.Text = "330";
        Dispatcher.UIThread.RunJobs();
        click(apply);
        check(frequency.Range!.High == 50.03f && window.FindControl<TextBlock>("LimitHint")!.Text!.Contains("TotW"),
            "invalid drafts block the entire settings update");
        wattsUpper.Text = "349";
        Dispatcher.UIThread.RunJobs();
        click(apply);
        check(!apply.IsEnabled && frequency.Range!.High == 50.5f && frequency.State == LimitState.Waiting,
            "valid limit is applied on the next poll");
        var pf = channels.Single(c => c.Name == "TotPF");
        var usePf = editors.GetVisualDescendants().OfType<CheckBox>().Single(c => c.DataContext == pf);
        var pfUpper = bounds.Single(t => t.DataContext == pf);
        usePf.IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        check(pfUpper.IsEnabled && apply.IsEnabled, "enable limits for optional MX signal");
        TextBox Field(string name) => editors.GetVisualDescendants().OfType<TextBox>()
            .Single(t => t.DataContext == pf && t.Name == name);
        Field("LimitHysteresis").Text = "0,001";
        Field("LimitDelay").Text = "1.5";
        pfUpper.Text = "1";
        Dispatcher.UIThread.RunJobs();
        click(apply);
        check(pf.Range == new LimitRange(null, 1, 0.001f, 1.5), "one-sided threshold with hysteresis and delay through UI");
        var eventCount = events.ItemCount;
        click(historyTab);
        click(window.FindControl<Button>("NoSignals")!);
        check(table.ItemCount == 0 && !export.IsEnabled, "disable export without selected channels");
        click(window.FindControl<Button>("AllSignals")!);
        check(table.ItemCount == cycles * 7 && table.Items.Cast<MmsSample>().Any(p => p.Reading.Quality == 3),
            "history includes quality of all channels");
        if (args.Length > 9)
        {
            Dispatcher.UIThread.RunJobs();
            window.CaptureRenderedFrame()!.Save(args[9]);
        }
        click(window.FindControl<Button>("NoSignals")!);
        signals.Single(c => ToolTip.GetTip(c)?.ToString()?.EndsWith(".Hz") == true).IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        check(table.ItemCount == cycles && export.IsEnabled, "MMS history single selection");
        var period = window.FindControl<ComboBox>("Period")!;
        period.SelectedIndex = 1;
        Dispatcher.UIThread.RunJobs();
        check(table.ItemCount > 0 && table.ItemCount <= cycles, "MMS change time scale");
        period.SelectedIndex = 0;
        auto.IsChecked = true;

        click(connect);
        Until(() => connect.IsEnabled);
        check(rows.ItemCount == 0 && !refresh.IsEnabled && auto.IsChecked == false, "MMS disconnect and clear readings");
        check(table.ItemCount == cycles && export.IsEnabled, "disconnected history stays available");
        check(events.ItemCount == eventCount && frequency.State == LimitState.Waiting && limitsTab.Content!.ToString() == "Отклонения",
            "disconnect clears active states without adding a recovery");
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var file = Path.Combine(folder.FullName, "MMS.csv");
            var save = window.ExportAsync(file);
            Until(() => save.IsCompleted);
            save.GetAwaiter().GetResult();
            var lines = File.ReadAllLines(file);
            check(lines.Length == cycles+1 && lines.Skip(1).All(line => line.Contains("MMXU1.Hz")), "export after disconnect");
        }
        finally { folder.Delete(true); }

        click(connect);
        Until(() => connect.IsEnabled);
        check(rows.ItemCount == 7, "MMS reconnect");
        check(frequency.Range!.High == 50.5f && frequency.State == LimitState.Normal, "reconnect retains thresholds");
        check(table.ItemCount == cycles+1 && ((MmsSample)table.Items[0]!).Session == 2, "separate sessions on reconnect");
        var profilesTab = window.FindControl<Button>("ProfilesTab")!;
        var list = window.FindControl<ListBox>("ProfileList")!;
        var name = window.FindControl<TextBox>("ProfileName")!;
        var saveProfile = window.FindControl<Button>("SaveProfile")!;
        var loadProfile = window.FindControl<Button>("LoadProfile")!;
        var deleteProfile = window.FindControl<Button>("DeleteProfile")!;
        period.SelectedIndex = 2;
        click(profilesTab);
        check(list.ItemCount == 2 && !deleteProfile.IsEnabled && !loadProfile.IsEnabled, "automatic and built-in profiles are protected");
        name.Text = "Контроль частоты";
        click(saveProfile);
        check(list.ItemCount == 3 && deleteProfile.IsEnabled && File.Exists(main.MmsProfilePath),
            "save a named profile for this model");
        if (args.Length > 11)
        {
            bool rendered = false;
            window.RequestAnimationFrame(_ => rendered = true);
            Until(() => rendered);
            window.CaptureRenderedFrame()!.Save(args[11]);
        }
        list.SelectedItem = MmsProfiles.DefaultName;
        Dispatcher.UIThread.RunJobs();
        check(!deleteProfile.IsEnabled && period.SelectedIndex == 2 && frequency.Range!.High == 50.5f,
            "preview leaves monitoring unchanged");
        click(loadProfile);
        check(period.SelectedIndex == 0 && frequency.Range!.High == 50.03f && pf.Range == null &&
            signals.Count(s => s.IsChecked == true) == 3 && events.ItemCount == eventCount,
            "apply demo profile without clearing events");
        name.Text = "контроль частоты";
        click(saveProfile);
        check(list.ItemCount == 3 && window.FindControl<TextBlock>("ProfileHint")!.Text!.Contains("Заменить"),
            "case-insensitive profile replacement requires confirmation");
        list.SelectedItem = "Контроль частоты";
        Dispatcher.UIThread.RunJobs();
        click(loadProfile);
        check(period.SelectedIndex == 2 && signals.Count(s => s.IsChecked == true) == 1 &&
            frequency.Range!.High == 50.5f && pf.Range == new LimitRange(null, 1, 0.001f, 1.5) &&
            pf.Enabled && pf.Hysteresis == 0.001f.ToString() && !apply.IsEnabled,
            "named profile restores channels, timescale, enabled rules and editor values");
        name.Text = "Контроль частоты";
        click(saveProfile);
        click(saveProfile);
        check(list.ItemCount == 3 && name.Text == "" && list.SelectedItem as string == "Контроль частоты",
            "confirmed replacement updates the existing profile");
        click(limitsTab);
        hzUpper.Text = "55";
        Dispatcher.UIThread.RunJobs();
        click(profilesTab);
        name.Text = "Черновик";
        click(saveProfile);
        check(list.ItemCount == 3 && apply.IsEnabled, "unsaved draft cannot be captured as a profile");
        click(deleteProfile);
        check(list.ItemCount == 3, "deleting profile requires confirmation");
        click(deleteProfile);
        check(list.ItemCount == 2 && period.SelectedIndex == 2, "deleting named profile preserves current settings");
        name.Text = "Резерв";
        click(saveProfile);
        check(list.ItemCount == 2, "delete leaves unapplied edits in place");
        list.SelectedItem = MmsProfiles.DefaultName;
        Dispatcher.UIThread.RunJobs();
        click(loadProfile);
        check(apply.IsEnabled && hzUpper.Text == "55", "profile switch protects pending edits");
        click(refresh);
        window.Close();
        Until(() => window.IsStopped);
        check(!main.OwnedWindows.Contains(window), "MMS close during read releases simulator");
        click(main.FindControl<Button>("MmsButton")!);
        var reopened = main.OwnedWindows.OfType<MmsWindow>().Single();
        var again = reopened.FindControl<Button>("ConnectButton")!;
        check(!reopened.FindControl<Button>("ReadButton")!.IsEnabled, "no automatic MMS connection on reopen");
        click(again);
        Until(() => again.IsEnabled);
        var restored = reopened.FindControl<ItemsControl>("LimitEditors")!.Items.Cast<LimitChannel>().ToArray();
        check(restored.Single(c => c.Name == "Hz").Range!.High == 50.5f &&
            restored.Single(c => c.Name == "TotPF").Range == new LimitRange(null, 1, 0.001f, 1.5) &&
            reopened.FindControl<ComboBox>("Period")!.SelectedIndex == 2 &&
            reopened.FindControl<StackPanel>("ChannelChoices")!.Children.Cast<CheckBox>().Count(c => c.IsChecked == true) == 1,
            "window restart recovers applied settings, ignoring the draft");
        check(reopened.FindControl<ListBox>("DeviationRows")!.ItemCount == 0 &&
            reopened.FindControl<CheckBox>("AutoRead")!.IsChecked == false,
            "restart excludes events and polling");
        reopened.Close();
        Until(() => reopened.IsStopped);
        const string broken = "{broken";
        File.WriteAllText(main.MmsProfilePath, broken);
        click(main.FindControl<Button>("MmsButton")!);
        var fallback = main.OwnedWindows.OfType<MmsWindow>().Single();
        var connectFallback = fallback.FindControl<Button>("ConnectButton")!;
        click(connectFallback);
        Until(() => connectFallback.IsEnabled);
        click(fallback.FindControl<Button>("NoSignals")!);
        check(fallback.FindControl<ListBox>("Readings")!.ItemCount == 7 &&
            !fallback.FindControl<Button>("SaveProfile")!.IsEnabled &&
            fallback.FindControl<TextBlock>("ProfileHint")!.Text!.Contains("отключено") &&
            File.ReadAllText(main.MmsProfilePath) == broken, "corrupt file is preserved and does not block MMS");
        fallback.Close();
        Until(() => fallback.IsStopped);
        check(ReferenceEquals(selected,tree.SelectedItem), "MMS separate from SCL selection");
    }
}
