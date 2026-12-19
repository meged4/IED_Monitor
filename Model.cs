namespace IEDMonitor;
using System.Xml;
using System.Xml.Linq;

public sealed record Node(string Name, string Kind, string Description, string Type,
    string Fc, string Value, List<Node> Children)
{
    public IEnumerable<Node> Leaves()
    {
        if (Children.Count == 0) yield return this;
        foreach (var child in Children)
            foreach (var leaf in child.Leaves()) yield return leaf;
    }
    public bool MissingGse { get; init; }
    public Node? LinkedSet { get; init; }
    public List<Node> Controls { get; init; } = [];
    public Dictionary<string,string> Fields { get; init; } = new();
    public IEnumerable<Node> Configurations() => Controls.Concat(Children.SelectMany(c => c.Configurations()));
    public string Context { get; init; } = "";
    public string Path { get; init; } = "";
}

public static class Scl
{
    internal static Project Demo()
    {
        using var input = typeof(Scl).Assembly.GetManifestResourceStream("IEDMonitor.Demo.icd")!;
        return Project.Read(input, "Demo.icd");
    }

    public static List<Node> Read(Stream input)
    {
        using var reader = XmlReader.Create(input, new() {
            DtdProcessing = DtdProcessing.Prohibit, MaxCharactersInDocument = 32_000_000
        });
        var root = XElement.Load(reader);
        if (root.Name.LocalName != "SCL") throw new InvalidDataException("Ожидается корневой элемент SCL.");
        var ns = root.Name.Namespace;
        static string A(XElement? x, string key) => (string?)x?.Attribute(key) ?? "";
        var types = root.Elements(ns+"DataTypeTemplates").Elements()
            .ToDictionary(x => (x.Name.LocalName, A(x,"id")));
        var goose = new Goose(root);
        int count = 0;
        Node Build(XElement x, string path, int depth, XElement? instance = null, string inheritedFc = "", string context = "")
        {
            if (++count > 150000 || depth > 48)
                throw new InvalidDataException("Слишком большая или циклическая модель.");
            var kind = x.Name.LocalName;
            var name = kind switch {
                "LDevice" => A(x,"inst"),
                "LN0" => "LLN0",
                "LN" => A(x,"prefix")+A(x,"lnClass")+A(x,"inst"),
                _ => A(x,"name")
            };
            var full = path == "" ? name : path+"."+name;
            var fc = (string?)x.Attribute("fc") ?? inheritedFc;
            var id = A(x,kind is "LN" or "LN0" ? "lnType" : "type");
            var target = kind switch {
                "LN" or "LN0" => "LNodeType",
                "DO" or "SDO" => "DOType",
                "DA" or "BDA" when A(x,"bType")=="Struct" => "DAType",
                _ => ""
            };
            var template = types.GetValueOrDefault((target,id));
            var data = instance ?? x;
            var description = (string?)data.Attribute("desc") ?? A(x,"desc");
            if (kind is "DO" or "SDO" or "DOI") context = description;
            var children = new List<Node>();
            IEnumerable<XElement> members = kind switch {
                "IED" => x.Elements(ns+"AccessPoint"),
                "AccessPoint" => x.Elements(ns+"Server").Elements(ns+"LDevice"),
                "LDevice" => x.Elements().Where(e => e.Name == ns+"LN0" || e.Name == ns+"LN"),
                _ => template?.Elements().Where(e => e.Name.LocalName is "DO" or "SDO" or "DA" or "BDA") ?? []
            };
            var overrides = data.Elements().Where(e => e.Name.LocalName is "DOI" or "SDI" or "DAI")
                .ToLookup(e => A(e,"name"));
            foreach (var m in members)
            {
                var matches = overrides[A(m,"name")];
                foreach (var match in matches.DefaultIfEmpty())
                    children.Add(Build(m,full,depth+1,match,fc,context));
            }
            foreach (var item in overrides)
                if (!members.Any(m => A(m,"name")==item.Key))
                    foreach (var m in item) children.Add(Build(m,full,depth+1,null,fc,context));
            var type = (string?)x.Attribute("bType") ?? (string?)template?.Attribute("cdc") ?? id;
            var controls = kind is "LN" or "LN0" ? Configuration.Read(x, full).ToList() : [];
            if (kind == "LN0") controls.AddRange(goose.Read(x, full, controls).ToList());
            count += controls.Sum(c => 1 + c.Children.Count);
            if (count > 150000) throw new InvalidDataException("Слишком большая модель.");
            var val = data.Element(ns+"Val") ?? x.Element(ns+"Val");
            // Retain additional SCL properties, such as trigger flags and IED manufacturer.
            var fields = new Dictionary<string,string>();
            void Collect(XElement element)
            {
                foreach (var property in element.Attributes())
                {
                    if (property.IsNamespaceDeclaration || property.Name.ToString() is
                        "name" or "desc" or "fc" or "bType" or "inst" or "lnClass" or "prefix") continue;
                    fields[property.Name.ToString()] = property.Value;
                }
            }
            Collect(x);
            if (instance != null) Collect(instance);
            return new(name,kind,description,type,fc,
                val?.Value ?? "",children) { Path = full, Context = context, Controls = controls, Fields = fields };
        }
        var result = root.Elements(ns+"IED").Select(x => Build(x,"",0)).ToList();
        return result.Count > 0 ? result : throw new InvalidDataException("В файле нет устройств IED.");
    }
}
