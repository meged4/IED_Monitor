using IEDMonitor;

internal static class ProfileChecks
{
    public static void Run(Action<bool,string> check)
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(folder.FullName,"prefs","mms-profiles.json");
            var channel = new LimitChannel(new("Meter/MMXU1", "Hz", "MX", 50, 0, DateTimeOffset.UtcNow));
            string[] signals = [channel.Reference, "Meter/GGIO1.Ind1"];
            var defaults = new MmsProfile(0, signals, new() { [channel.Reference] = new(true,channel.Range) });
            var empty = MmsProfiles.Read(path, defaults, signals);
            check(empty.Current == defaults && !File.Exists(path), "no settings created by a first read");
            var range = new LimitRange(null, 50.07f, 0.003f, 1.25);
            var custom = new MmsProfile(60, [], new() { [channel.Reference] = new(false,range) });
            var store = empty with { Current = custom, Named = new() { ["Линия 1"] = defaults } };
            store.Write(path);
            var reopened = MmsProfiles.Read(path, defaults, signals);
            check(reopened.Named["линия 1"].Signals.SequenceEqual(signals) &&
                reopened.Current.Signals.Length == 0 && reopened.Current.PeriodSeconds == 60,
                "named profile independent of automatic settings and empty selection");
            channel.Restore(reopened.Current.Limits[channel.Reference]);
            check(channel.Range == null && !channel.Enabled && channel.LastRange == range, "disabled rule retains last applied bounds");
            channel.Enabled = true;
            check(channel.Draft() == range, "re-enable saved rule without loss of precision");
            var original = File.ReadAllText(path);
            check(!original.Contains("Details") && !original.Contains("Reading") && !original.Contains("Session"),
                "profile contains settings only");
            bool Rejected(MmsProfiles invalid)
            {
                invalid.Write(path);
                try { MmsProfiles.Read(path, defaults, signals); return false; }
                catch (Exception ex) when (ex is InvalidDataException or FormatException) { return true; }
            }
            check(Rejected(store with { Version = 2 }) &&
                Rejected(store with { Current = custom with { PeriodSeconds = -1 } }) &&
                Rejected(store with { Current = custom with { Signals = ["missing"] } }) &&
                Rejected(store with { Current = custom with { Limits = new() } }),
                "reject unsupported version, interval and model mismatch");
            var bad = custom with { Limits = new() { [channel.Reference] = new(true, new(51, 49)) } };
            check(Rejected(store with { Named = new() { ["Ошибка"] = bad } }),
                "validate every saved profile before use");
            File.WriteAllText(path, original);
            var oversize = store with { Named = new() { [new string('x', 1024*1024)] = defaults } };
            try { oversize.Write(path); throw new Exception("Oversized write succeeded"); }
            catch (InvalidDataException) { }
            check(File.ReadAllText(path) == original && Directory.GetFiles(Path.GetDirectoryName(path)!).Length == 1,
                "failed profile write preserves previous file and cleans temporary data");
        }
        finally { folder.Delete(true); }
    }
}
