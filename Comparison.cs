using Avalonia.Media;

namespace IEDMonitor;

public enum Change { Added, Removed, Modified }

public sealed record Difference(Change Change, string Section, string Path, string Field, string? Before, string? After)
{
    public string Label => Change switch {
        Change.Added => "Добавлено", Change.Removed => "Удалено", _ => "Изменено"
    };
    public IBrush Color => Change switch {
        Change.Added => Brushes.DarkGreen, Change.Removed => Brushes.Firebrick, _ => Brushes.SaddleBrown
    };
    public IBrush Tint => Change switch {
        Change.Added => Brushes.Honeydew, Change.Removed => Brushes.MistyRose, _ => Brushes.Cornsilk
    };
    public string Left => Display(Before);
    public string Right => Display(After);
    static string Display(string? value) => value switch { null => "—", "" => "«»", _ => value };
}

public static class Comparison
{
    // Identity is local to the parent. FCDA position determines the order of the transmitted values.
    readonly record struct Key(string Kind, string Name, int Occurrence);
    static Dictionary<Key,Node> Index(IEnumerable<Node> siblings)
    {
        var result = new Dictionary<Key,Node>();
        var counts = new Dictionary<(string,string),int>();
        foreach (var node in siblings)
        {
            var name = node.Kind == "FCDA" ? "" : node.Name;
            var pair = (node.Kind, name);
            var number = counts.GetValueOrDefault(pair) + 1;
            counts[pair] = number;
            result.Add(new(node.Kind, name, number), node);
        }
        return result;
    }

    static string Section(Node n) => n.Kind switch {
        "DataSet" or "FCDA" => "DataSet", "ReportControl" => "Отчёты",
        "GSEControl" => "GOOSE", _ => "Модель"
    };

    static string Summary(Node n) => n.Kind switch {
        "FCDA" => $"{n.Name} [{n.Fc}]",
        "DataSet" => $"Элементов: {n.Children.Count}",
        _ => string.Join(" · ", new[] { n.Type, n.Fc, n.Value, n.Description }
            .Where(s => s.Length > 0).DefaultIfEmpty(n.Kind))
    };

    public static List<Difference> Compare(List<Node> before, List<Node> after)
    {
        var rows = new List<Difference>();
        void Visit(List<Node>? left, List<Node>? right, string parent)
        {
            if (left is not { Count: > 0 } && right is not { Count: > 0 }) return;
            var old = Index(left ?? []);
            var current = Index(right ?? []);
            foreach (var key in old.Keys.Union(current.Keys))
            {
                var a = old.GetValueOrDefault(key);
                var b = current.GetValueOrDefault(key);
                var node = a ?? b!;
                var segment = key.Kind == "FCDA" ? $"FCDA[{key.Occurrence}]" :
                    key.Name + (key.Occurrence == 1 ? "" : $" [{key.Occurrence}]");
                var path = parent == "" ? segment : $"{parent}.{segment}";
                var section = Section(node);
                if (a == null || b == null)
                    rows.Add(new(a == null ? Change.Added : Change.Removed, section, path, node.Kind,
                        a == null ? null : Summary(a), b == null ? null : Summary(b)));
                else
                {
                    void Check(string field, string? first, string? second)
                    {
                        if (first != second) rows.Add(new(Change.Modified, section, path, field, first, second));
                    }
                    if (section == "Модель")
                    {
                        Check("Значение", a.Value, b.Value);
                        Check("Тип", a.Type, b.Type);
                        Check("FC", a.Fc, b.Fc);
                        Check("Описание", a.Description, b.Description);
                    }
                    // Control fields include FCDA targets, report options and mapped GSE addresses.
                    if (a.Fields.Count + b.Fields.Count > 0)
                        foreach (var field in a.Fields.Keys.Union(b.Fields.Keys).Order(StringComparer.Ordinal))
                        {
                            if (node.Kind == "GSEControl" && field is "Состав набора" or "Связь GSE") continue;
                            Check(field, a.Fields.GetValueOrDefault(field), b.Fields.GetValueOrDefault(field));
                        }
                }
                Visit(a?.Children, b?.Children, path);
                Visit(a?.Controls, b?.Controls, path);
            }
        }
        Visit(before, after, "");
        return rows;
    }
}
