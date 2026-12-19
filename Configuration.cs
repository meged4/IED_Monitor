using System.Xml.Linq;

namespace IEDMonitor;

public static class Configuration
{
    public static IEnumerable<Node> Read(XElement ln, string path)
    {
        var ns = ln.Name.Namespace;
        static string Get(XElement x, string name) => (string?)x.Attribute(name) ?? "";
        static Dictionary<string,string> Properties(XElement x) =>
            x.Attributes().Where(a => !a.IsNamespaceDeclaration)
                .ToDictionary(a => a.Name.ToString(), a => a.Value);

        foreach (var set in ln.Elements(ns+"DataSet"))
        {
            var name = Get(set,"name");
            var members = new List<Node>();
            foreach (var item in set.Elements(ns+"FCDA"))
            {
                var logical = Get(item,"prefix")+Get(item,"lnClass")+Get(item,"lnInst");
                var target = string.Join(".", new[] { Get(item,"ldInst"), logical,
                    Get(item,"doName"), Get(item,"daName") }.Where(s => s.Length > 0));
                if (item.Attribute("ix") != null) target += $"[{Get(item,"ix")}]";
                members.Add(new(target, "FCDA", Get(item,"desc"), "FCDA", Get(item,"fc"), "", [])
                {
                    Path = path+"."+name+" → "+target, Fields = Properties(item)
                });
            }
            yield return new(name, "DataSet", Get(set,"desc"), "DataSet", "", members.Count.ToString(), members)
                { Path = path+"."+name, Fields = Properties(set) };
        }
        foreach (var report in ln.Elements(ns+"ReportControl"))
        {
            var name = Get(report,"name");
            var type = Get(report,"buffered") is "true" or "1" ? "BRCB" : "URCB";
            var fields = Properties(report);
            foreach (var child in report.Elements().Where(e => e.Name.LocalName is "TrgOps" or "OptFields" or "RptEnabled"))
                foreach (var field in Properties(child))
                    fields[child.Name.LocalName+"."+field.Key] = field.Value;
            yield return new(name, "ReportControl", Get(report,"desc"), type, "", Get(report,"datSet"), [])
                { Path = path+"."+name, Fields = fields };
        }
    }
}
