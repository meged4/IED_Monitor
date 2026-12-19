using System.Xml.Linq;

namespace IEDMonitor;

internal sealed class Goose
{
    private readonly record struct Key(string Ied, string Ap, string Ld, string Control);
    private readonly ILookup<Key,XElement> addresses;
    private readonly XNamespace ns;

    private static string Attr(XElement? x, string name) => (string?)x?.Attribute(name) ?? "";

    public Goose(XElement root)
    {
        ns = root.Name.Namespace;
        addresses = root.Elements(ns+"Communication").Elements(ns+"SubNetwork")
            .Elements(ns+"ConnectedAP").Elements(ns+"GSE")
            .ToLookup(g => new Key(Attr(g.Parent,"iedName"), Attr(g.Parent,"apName"),
                Attr(g,"ldInst"), Attr(g,"cbName")));
    }

    public IEnumerable<Node> Read(XElement ln, string path, List<Node> controls)
    {
        var sets = controls.Where(c => c.Kind == "DataSet").ToLookup(c => c.Name);
        foreach (var block in ln.Elements(ns+"GSEControl"))
        {
            if (Attr(block,"type") is not ("" or "GOOSE")) continue;
            var name = Attr(block,"name");
            var key = new Key(Attr(ln.Ancestors(ns+"IED").FirstOrDefault(),"name"),
                Attr(ln.Ancestors(ns+"AccessPoint").FirstOrDefault(),"name"), Attr(ln.Parent,"inst"), name);
            var setName = Attr(block,"datSet");
            var matches = sets[setName];
            var fields = new Dictionary<string,string>();
            var index = 0;
            foreach (var link in addresses[key])
            {
                var prefix = ++index == 1 ? "" : $"[{index}] ";
                fields[prefix+"Подсеть"] = Attr(link.Parent?.Parent,"name");
                foreach (var p in link.Elements(ns+"Address").Elements(ns+"P"))
                    fields[prefix+Attr(p,"type")] = p.Value.Trim();
                foreach (var tag in new[] { "MinTime", "MaxTime" })
                    if (link.Element(ns+tag) is XElement t)
                        fields[prefix+tag] = $"{t.Value.Trim()} {Attr(t,"multiplier")}{Attr(t,"unit")}".Trim();
            }
            if (index == 0) fields["Связь GSE"] = "Нет записи в Communication";
            foreach (var a in block.Attributes().Where(a => !a.IsNamespaceDeclaration))
                fields[a.Name.ToString()] = a.Value;
            var linked = setName.Length > 0 && matches.Count() == 1 ? matches.First() : null;
            fields["Состав набора"] = linked != null ? $"Элементов FCDA: {linked.Children.Count}" :
                matches.Count() > 1 ? "Неоднозначная ссылка" : "Набор не найден";
            yield return new(name,"GSEControl",Attr(block,"desc"),"GOOSE","",setName,[])
                { Path = path+"."+name, Fields = fields, LinkedSet = linked, MissingGse = index == 0 };
        }
    }
}
