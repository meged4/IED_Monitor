namespace IEDMonitor;

internal record DiagnosticsResult(int Count, IReadOnlyList<string> Messages);

internal static class Diagnostics
{
    // datSet names are local to the logical node that owns the control block.
    public static DiagnosticsResult Inspect(List<Node> roots)
    {
        var warnings = new List<string>();
        int count = 0;
        void Warn(string message)
        {
            count++;
            if (warnings.Count < 100) warnings.Add(message);
        }

        void Visit(Node node)
        {
            if (node.Controls.Count > 0)
            {
                var sets = node.Controls.Where(c => c.Kind == "DataSet").ToLookup(c => c.Name);
                foreach (var control in node.Controls)
                {
                    if (control.Kind is not ("ReportControl" or "GSEControl")) continue;
                    var label = $"{control.Type} {control.Path}";
                    if (control.MissingGse)
                        Warn($"{label} — в Communication нет соответствующей записи GSE.");
                    if (control.Value.Length == 0)
                    {
                        if (control.Kind == "GSEControl") Warn($"{label} — набор данных не указан.");
                        continue;
                    }
                    var matches = sets[control.Value].Count();
                    if (matches == 0) Warn($"{label} — набор данных «{control.Value}» не найден.");
                    if (matches > 1) Warn($"{label} — несколько наборов с именем «{control.Value}».");
                }
            }
            foreach (var child in node.Children) Visit(child);
        }
        foreach (var root in roots) Visit(root);
        if (count > warnings.Count) warnings.Add($"Пропущено предупреждений: {count - warnings.Count}.");
        return new(count, warnings);
    }
}
