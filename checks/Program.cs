using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using IEDMonitor;

static void Check(bool ok, string title)
{
    if (!ok) throw new Exception(title);
    Console.WriteLine("PASS " + title);
}

MmsChecks.History(Check);
MmsChecks.Limits(Check);
ProfileChecks.Run(Check);
if (args.Contains("--mms")) { MmsChecks.Transport(Check); return; }

AppBuilder.Configure<App>().UseSkia().UseHeadless(new() { UseHeadlessDrawing = false }).SetupWithoutStarting();
var window = new Explorer();
window.Show();
if (args.Contains("--mms-ui"))
{
    if (!MmsSession.Available) throw new InvalidOperationException("MMS module not built. Run dotnet msbuild tools/Mms.proj");
    MmsChecks.Viewer(window, args, Check, Click);
    window.Close();
    return;
}
var rows = window.FindControl<ListBox>("Rows")!;
var search = window.FindControl<TextBox>("Search")!;
var tree = window.FindControl<TreeView>("Tree")!;
Dispatcher.UIThread.RunJobs();
Check(rows.ItemCount == 12 && ((Row)rows.Items[0]!).Item.Value == "50.01", "template expansion and instance override");
if (args.Length > 0) window.CaptureRenderedFrame()!.Save(args[0]);
search.Text = "ЧАСТОТА";
Dispatcher.UIThread.RunJobs();
Check(rows.ItemCount == 3, "filter by object description");
search.Text = "hz.mag";
Dispatcher.UIThread.RunJobs();
Check(rows.ItemCount == 1, "attribute filter");
rows.SelectedIndex = 0;
Check(window.FindControl<StackPanel>("Details")!.Children.OfType<SelectableTextBlock>().Any(t => t.Text == "50.01"), "properties");
tree.SelectedItem = tree.Items[0];
Dispatcher.UIThread.RunJobs();
Check(rows.ItemCount == 15, "tree selection");
var mode = window.FindControl<ComboBox>("Mode")!;
void Switch(int index)
{
    mode.SelectedIndex = index;
    Dispatcher.UIThread.RunJobs();
}
Switch(1);
Check(rows.ItemCount == 2 && ((Row)rows.Items[0]!).Label.Contains("Measurements → LD0.MMXU1.Hz.mag"), "FCDA paths");
tree.SelectedItem = ((Node)tree.Items[0]!).Children.Single();
Dispatcher.UIThread.RunJobs();
Check(((Row)rows.Items[0]!).Label == "LD0.MMXU1.Hz.mag", "dataset member");
Switch(2);
Check(rows.ItemCount == 2 && ((Row)rows.Items[0]!).Item.Type == "BRCB" && ((Row)rows.Items[1]!).Item.Type == "URCB", "report types");
search.Text = "measurements";
Dispatcher.UIThread.RunJobs();
Check(rows.ItemCount == 2, "report dataset search");
rows.SelectedIndex = 0;
Dispatcher.UIThread.RunJobs();
Check(window.FindControl<StackPanel>("Details")!.Children.OfType<TextBlock>().Any(t => t.Text == "TrgOps.dchg"), "report triggers");
if (args.Length > 1) window.CaptureRenderedFrame()!.Save(args[1]);
Switch(3);
search.Text = "01-0C-CD-01-00-01";
Dispatcher.UIThread.RunJobs();
Check(rows.ItemCount == 1 && ((Row)rows.Items[0]!).Item.Fields["APPID"] == "1001", "GOOSE address search");
rows.SelectedIndex = 0;
Dispatcher.UIThread.RunJobs();
if (args.Length > 2) window.CaptureRenderedFrame()!.Save(args[2]);
var button = window.FindControl<StackPanel>("Details")!.Children.OfType<Button>().Single();
button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
Dispatcher.UIThread.RunJobs();
Check(mode.SelectedIndex == 1 && rows.ItemCount == 2 && ((Node)tree.SelectedItem!).Name == "Measurements", "navigate to GOOSE dataset");
Switch(0);
Check(rows.ItemCount == 15, "restore model selection");
Switch(2);
void Load(Stream s, string name = "Test.cid") => Wait(window.LoadModel(s, name));
void Wait(Task task)
{
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
    while (!task.IsCompleted) {
        timeout.Token.ThrowIfCancellationRequested();
        Dispatcher.UIThread.RunJobs();
        Thread.Sleep(5);
    }
    task.GetAwaiter().GetResult();
    Dispatcher.UIThread.RunJobs();
}
Load(new MemoryStream("<SCL><IED name='Test'/><IED name='Two'/></SCL>"u8.ToArray()));
Check(tree.ItemCount == 2 && ((Node)tree.Items[0]!).Name == "Test", "multiple IED");
Switch(2);
Check(rows.ItemCount == 0, "no reports");
Load(new MemoryStream("<!DOCTYPE SCL><SCL/>"u8.ToArray()));
Check(tree.ItemCount == 2 && window.FindControl<TextBlock>("Status")!.Text!.Contains("Ошибка"), "invalid import keeps model");
Load(new MemoryStream("""
<SCL>
  <Communication><SubNetwork name="Bus">
    <ConnectedAP iedName="B" apName="S"><GSE ldInst="LD" cbName="Pub"><Address><P type="APPID">0002</P></Address></GSE></ConnectedAP>
    <ConnectedAP iedName="A" apName="S"><GSE ldInst="LD" cbName="Pub"><Address><P type="APPID">0001</P></Address></GSE></ConnectedAP>
  </SubNetwork></Communication>
  <IED name="A"><AccessPoint name="S"><Server><LDevice inst="LD"><LN0>
    <GSEControl name="Pub" datSet="Missing"/><GSEControl name="Other" type="GSSE"/>
  </LN0></LDevice></Server></AccessPoint></IED>
  <IED name="B"><AccessPoint name="S"><Server><LDevice inst="LD"><LN0>
    <GSEControl name="Pub"/><GSEControl name="NoAddress"/>
  </LN0></LDevice></Server></AccessPoint></IED>
</SCL>
"""u8.ToArray()));
Switch(3);
var groups = tree.Items.Cast<Node>().ToArray();
Check(groups[0].Children.Single().Fields["APPID"] == "0001" && groups[1].Children[0].Fields["APPID"] == "0002", "isolate publishers by IED and exclude GSSE");
Check(groups[0].Children[0].Fields["Состав набора"] == "Набор не найден" && groups[1].Children[1].Fields.ContainsKey("Связь GSE"), "missing GOOSE references");
void Click(Button b)
{
    b.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
    Dispatcher.UIThread.RunJobs();
}
void Toggle(int index)
{
    rows.SelectedIndex = index;
    Dispatcher.UIThread.RunJobs();
    Click(window.FindControl<StackPanel>("Details")!.Children.OfType<Button>().Single(b => b.Name == "ToggleFavorite"));
}
void OpenFavorites() => Click(window.FindControl<Button>("FavoritesButton")!);
var folder = Directory.CreateTempSubdirectory();
var file = Path.Combine(folder.FullName, "Фидер.iedproj");
void Save(string path, bool success = true)
{
    var task = window.SaveProject(path);
    Wait(task);
    Check(task.Result == success, success ? "save portable project" : "reject non-project destination");
}
try
{
    Click(window.FindControl<Button>("DemoButton")!);
    OpenFavorites();
    Check(rows.ItemCount == 0, "empty favorites");
    Switch(0);
    Toggle(0);
    Toggle(3);
    Toggle(6);
    Check(window.Title!.Contains('*') && ((Row)rows.Items[0]!).IsFavorite, "mark favorite and changed document");
    OpenFavorites();
    Check(rows.ItemCount == 3 && ((Row)rows.Items[0]!).Label.EndsWith("Hz.mag"), "favorites across branches");
    search.Text = "TotW";
    Dispatcher.UIThread.RunJobs();
    Check(rows.ItemCount == 1, "filter favorites");
    search.Text = "";
    Dispatcher.UIThread.RunJobs();
    rows.SelectedIndex = 0;
    Dispatcher.UIThread.RunJobs();
    if (args.Length > 3) window.CaptureRenderedFrame()!.Save(args[3]);
    window.Close();
    Dispatcher.UIThread.RunJobs();
    var dialog = window.OwnedWindows.Single();
    dialog.Close(0);
    Dispatcher.UIThread.RunJobs();
    Check(window.IsVisible && window.Title.Contains('*') && rows.ItemCount == 3, "cancel close with unsaved favorites");
    Save(file);
    Check(!window.Title.Contains('*') && File.Exists(file), "clean title after save");
    Click(window.FindControl<Button>("DemoButton")!);
    OpenFavorites();
    Check(rows.ItemCount == 0, "new model resets favorites");
    using (var input = File.OpenRead(file)) Load(input, Path.GetFileName(file));
    Check(mode.SelectedIndex == 4 && rows.ItemCount == 3 && ((Row)rows.Items[0]!).Item.Value == "50.01",
        "restore favorites and embedded model");
    Toggle(0);
    Check(rows.ItemCount == 2 && window.Title.Contains('*'), "remove favorite");
    Load(new MemoryStream("broken"u8.ToArray()), "bad.iedproj");
    Check(rows.ItemCount == 2 && window.Title.Contains('*') &&
        window.FindControl<TextBlock>("Status")!.Text!.Contains("Ошибка"), "bad project preserves unsaved changes");
    var protectedFile = Path.Combine(folder.FullName, "source.icd");
    File.WriteAllText(protectedFile, "unchanged");
    Save(protectedFile, false);
    Check(window.Title.Contains('*') && File.ReadAllText(protectedFile) == "unchanged", "failed save preserves source and changes");
    Save(file);
    using (var input = File.OpenRead(file)) Load(input, "PROJECT.IEDPROJ");
    Check(rows.ItemCount == 2 && ((Row)rows.Items[0]!).Label.EndsWith("TotW.mag"), "replace project and persist removal");

    string Device(string name, int value) => $"""
        <IED name="{name}"><AccessPoint name="AP"><Server><LDevice inst="LD"><LN0>
        <DOI name="X"><DAI name="v"><Val>{value}</Val></DAI></DOI>
        </LN0></LDevice></Server></AccessPoint></IED>
        """;
    var scl = $"<SCL>{Device("First",1)}{Device("Second",2)}</SCL>";
    Load(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(scl)));
    Toggle(0);
    tree.SelectedItem = tree.Items[1];
    Dispatcher.UIThread.RunJobs();
    Toggle(0);
    Save(file);
    using (var input = File.OpenRead(file)) Load(input, "test.iedproj");
    using (var archive = System.IO.Compression.ZipFile.OpenRead(file))
    using (var original = archive.GetEntry("model.scl")!.Open())
    using (var copy = new MemoryStream())
    {
        original.CopyTo(copy);
        Check(copy.ToArray().SequenceEqual(System.Text.Encoding.UTF8.GetBytes(scl)), "preserve exact source bytes");
    }
    Check(rows.ItemCount == 2 && ((Row)rows.Items[1]!).Label == "Second.AP.LD.LLN0.X.v", "same attribute on two devices");
    tree.SelectedItem = ((Node)tree.Items[0]!).Children[1];
    Dispatcher.UIThread.RunJobs();
    Check(rows.ItemCount == 1 && ((Row)rows.Items[0]!).Item.Value == "2", "device scope in favorites");

    var logToggle = window.FindControl<Button>("JournalButton")!;
    var logPane = window.FindControl<Grid>("JournalPane")!;
    var logRows = window.FindControl<ListBox>("JournalRows")!;
    var logSearch = window.FindControl<TextBox>("JournalSearch")!;
    var level = window.FindControl<ComboBox>("JournalLevel")!;
    JournalEntry[] Log() => logRows.Items.Cast<JournalEntry>().ToArray();
    void FilterLog(int severity, string query)
    {
        level.SelectedIndex = severity;
        logSearch.Text = query;
        Dispatcher.UIThread.RunJobs();
    }
    Click(logToggle);
    Check(logPane.IsVisible && Log().Any(e => e.Message.Contains("Добавлен")) &&
          Log().Any(e => e.Message.Contains("Проект сохранён")), "session journal includes favorites and saves");
    Check(Log().All(e => e.Time != default && e.Timestamp.Length == 23) &&
          Log()[0].FileName == "test.iedproj", "timestamps and newest first");
    FilterLog(3, "BAD.IEDPROJ");
    Check(Log().Single().Level == Severity.Error && Log()[0].Message.Contains("Ошибка открытия"),
        "filter error by file");
    FilterLog(2, "noaddress");
    Check(Log().Length == 2 && Log().All(e => e.Level == Severity.Warning) &&
          Log().Any(e => e.Message.Contains("Communication")), "GOOSE diagnostic warnings");
    FilterLog(1, "NOADDRESS");
    Check(logRows.ItemCount == 0 && !window.FindControl<Button>("ExportButton")!.IsEnabled &&
        window.FindControl<TextBlock>("JournalEmpty")!.IsVisible, "no matches disables export");
    FilterLog(0, "");
    const string filename = "=Тип;\"А\".scd";
    Load(new MemoryStream("""
        <SCL><IED name="Bay01"><AccessPoint name="AP"><Server><LDevice inst="LD0">
        <LN0>
          <ReportControl name="EventLog" buffered="true" datSet="Events"/>
          <ReportControl name="Good" datSet="Analog"/>
          <DataSet name="Analog"/>
        </LN0>
        <LN lnClass="MMXU" inst="1"><DataSet name="Events"/></LN>
        </LDevice></Server></AccessPoint></IED></SCL>
        """u8.ToArray()), filename);
    FilterLog(2, "тип;");
    Check(Log().Length == 1 && Log()[0].Message.Contains("EventLog") && Log()[0].Message.Contains("Events"),
        "missing dataset checked in the report's own logical node");
    var csv = Path.Combine(folder.FullName, "journal.csv");
    Wait(window.ExportJournal(csv));
    var data = File.ReadAllBytes(csv);
    var lines = File.ReadAllLines(csv);
    Check(data.AsSpan().StartsWith(System.Text.Encoding.UTF8.Preamble) && lines.Length == 2 &&
          lines[0] == "Время;Уровень;Файл;Сообщение" && lines[1].Contains("EventLog") &&
          !lines[1].Contains("Good"), "export only filtered rows with UTF-8 BOM");
    Check(lines[1].Contains("\"'=Тип;\"\"А\"\".scd\""), "CSV quoting and spreadsheet formula protection");
    Wait(window.ExportJournal(protectedFile));
    FilterLog(3, "Ошибка экспорта");
    Check(Log().Single().FileName == "source.icd" && File.ReadAllText(protectedFile) == "unchanged",
        "failed export logged and source protected");
    Click(logToggle);
    Check(!logPane.IsVisible, "collapse journal");
    Click(window.FindControl<Button>("DemoButton")!);
    Load(new MemoryStream("<SCL/>"u8.ToArray()), "Empty.cid");
    Click(logToggle);
    FilterLog(0, "");
    Check(Log()[0].FileName == "Empty.cid" && Log()[0].Level == Severity.Error &&
          Log()[1].FileName == "Demo.icd" && rows.ItemCount == 12, "capture events while collapsed without replacing model");
    Load(new MemoryStream("""
        <SCL><IED name="Feeder01"><AccessPoint name="S1"><Server><LDevice inst="LD0">
        <LN0>
          <DataSet name="Signals"/>
          <GSEControl name="Trip" datSet="Signals"/>
          <ReportControl name="Events" buffered="true" datSet="Status"/>
        </LN0>
        </LDevice></Server></AccessPoint></IED></SCL>
        """u8.ToArray()), "Feeder01.cid");
    Check(Log().Take(2).All(e => e.Level == Severity.Warning) && Log()[2].Level == Severity.Info &&
        window.FindControl<TextBlock>("Status")!.Text!.Contains("Предупреждений: 2"), "import diagnostic count");
    Click(window.FindControl<Button>("DemoButton")!);
    if (args.Length > 4) window.CaptureRenderedFrame()!.Save(args[4]);
    var reports = string.Concat(Enumerable.Range(0, 105).Select(i => $"<ReportControl name='Rpt{i}' datSet='Missing'/>"));
    var bulk = $"<SCL><IED name='A'><AccessPoint name='S'><Server><LDevice inst='LD'><LN0>{reports}</LN0></LDevice></Server></AccessPoint></IED></SCL>";
    Load(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(bulk)), "bulk.cid");
    FilterLog(2, "bulk.cid");
    Check(Log().Length == 101 && Log()[0].Message.Contains("Пропущено предупреждений: 5") &&
        window.FindControl<TextBlock>("Status")!.Text!.Contains("Предупреждений: 105"), "bounded import diagnostics with actual total");

    Click(logToggle);
    Click(window.FindControl<Button>("DemoButton")!);
    Toggle(0);
    var selected = tree.SelectedItem;
    var diffPane = window.FindControl<Grid>("ComparisonPane")!;
    var diffRows = window.FindControl<ListBox>("DiffRows")!;
    var changes = window.FindControl<ComboBox>("ChangeFilter")!;
    var sections = window.FindControl<ComboBox>("SectionFilter")!;
    var diffSearch = window.FindControl<TextBox>("DiffSearch")!;
    var export = window.FindControl<Button>("DiffExport")!;
    Difference[] Results() => diffRows.Items.Cast<Difference>().ToArray();
    void Compare(Stream second, string name) => Wait(window.CompareModel(second, name));
    using (var sample = typeof(Program).Assembly.GetManifestResourceStream("Demo-Revised.cid")!)
        Compare(sample, "Demo-Revised.cid");
    var diff = Results();
    Check(diffPane.IsVisible && diff.Length == 10 && window.Title!.Contains('*'), "compare without replacing modified model");
    Check(diff.Any(d => d.Field == "Значение" && d.Path.EndsWith("Hz.mag") &&
        d.Before == "50.01" && d.After == "49.98"), "compare effective instance values");
    Check(diff.Single(d => d.Section == "DataSet") is { Change: Change.Added, After: "LD0.MMXU1.TotPF.mag [MX]" },
        "added dataset member");
    Check(diff.Any(d => d.Field == "TrgOps.period" && d.After == "false") &&
        diff.Any(d => d.Path.EndsWith(".Instant") && d.Change == Change.Removed) &&
        diff.Any(d => d.Path.EndsWith(".Power") && d.Change == Change.Added), "report options and block lifecycle");
    Check(diff.Count(d => d.Section == "GOOSE") == 3 && diff.Any(d =>
        d.Field == "VLAN-ID" && d.Before == "00A" && d.After == "00B"), "GOOSE addresses and revision");
    if (args.Length > 5) window.CaptureRenderedFrame()!.Save(args[5]);
    changes.SelectedIndex = 3;
    sections.SelectedIndex = 4;
    diffSearch.Text = "appid";
    Dispatcher.UIThread.RunJobs();
    Check(Results().Single().After == "1002", "combine filters and case-insensitive search");
    var diffFile = Path.Combine(folder.FullName, "comparison.csv");
    Wait(window.ExportComparison(diffFile));
    var exported = File.ReadAllLines(diffFile);
    Check(exported.Length == 2 && exported[1].StartsWith("\"Demo.icd\";\"Demo-Revised.cid\"") &&
        exported[1].EndsWith("\"APPID\";\"1001\";\"1002\""), "export filtered comparison with file names and values");
    Compare(new MemoryStream("<wrong/>"u8.ToArray()), "invalid.xml");
    Check(Results().Single().Field == "APPID" && window.FindControl<TextBlock>("Status")!.Text!.Contains("Ошибка сравнения"),
        "failed comparison preserves prior results");
    diffSearch.Text = "missing";
    Dispatcher.UIThread.RunJobs();
    Check(diffRows.ItemCount == 0 && !export.IsEnabled, "disable export on empty search");
    using (var original = typeof(App).Assembly.GetManifestResourceStream("IEDMonitor.Demo.icd")!)
        Compare(original,"original.icd");
    Check(diffRows.ItemCount == 0 && !export.IsEnabled && diffSearch.Text == "" &&
        window.FindControl<TextBlock>("DiffEmpty")!.Text!.Contains("различий нет"), "identical models clear previous results");
    Click(window.FindControl<Button>("BackButton")!);
    Check(!diffPane.IsVisible && ReferenceEquals(tree.SelectedItem, selected) && rows.ItemCount == 12 &&
        ((Row)rows.Items[0]!).IsFavorite && window.Title.Contains('*'), "return to unsaved selection");
    Toggle(0);
    using (var saved = File.OpenRead(file)) Compare(saved, "test.iedproj");
    Check(Results().Any(d => d.Path == "Second" && d.Change == Change.Added), "compare embedded project model");
    Click(window.FindControl<Button>("DemoButton")!);
    Check(!diffPane.IsVisible && diffRows.ItemCount == 0, "opening a model discards stale comparison");

    static List<Node> Parse(string xml) => Scl.Read(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(xml)));
    var reversed = $"<SCL>{Device("Second",2)}{Device("First",1)}</SCL>";
    Check(Comparison.Compare(Parse(scl),Parse(reversed)).Count == 0, "ignore IED order");
    var members = """
        <SCL><IED name="A"><AccessPoint name="S"><Server><LDevice inst="L"><LN0>
          <DataSet name="DS"><FCDA doName="X"/><FCDA doName="Y"/></DataSet>
        </LN0></LDevice></Server></AccessPoint></IED></SCL>
        """;
    var swapped = members.Replace("\"X\"","\"temp\"").Replace("\"Y\"","\"X\"").Replace("\"temp\"","\"Y\"");
    var reordered = Comparison.Compare(Parse(members),Parse(swapped));
    Check(reordered.Count == 2 && reordered[0].Path.EndsWith("FCDA[1]") &&
        reordered[0].Before == "X" && reordered[0].After == "Y", "preserve FCDA order");
    var extended = scl.Replace("name=\"First\"", "manufacturer=\"MT\" name=\"First\"").Replace("<Val>2</Val>", "<Val>3</Val>");
    var attributeDiff = Comparison.Compare(Parse(scl), Parse(extended));
    Check(attributeDiff.Count == 2 && attributeDiff.Any(d => d.Field == "manufacturer" && d.After == "MT") &&
        attributeDiff.Any(d => d.Path == "Second.AP.LD.LLN0.X.v" && d.After == "3"), "scope attribute changes to IED");
    OscillogramChecks.Run(window, folder.FullName, args, Check, Click, Wait);
    MmsChecks.Viewer(window, args, Check, Click);
}
finally { folder.Delete(recursive: true); }
window.Close();
