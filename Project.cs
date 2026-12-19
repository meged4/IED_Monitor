using System.IO.Compression;
using System.Text.Json;

namespace IEDMonitor;

// Keys are scoped to the embedded model. Multiple instances may share a path.
internal sealed class Project
{
    public const string Extension = ".iedproj";
    const int SourceLimit = 128 * 1024 * 1024;
    const int ManifestLimit = 32 * 1024 * 1024;
    private record Key(string Path, string Fc, int Occurrence);
    private record Manifest(int Version, string SourceName, Key[] Favorites);

    private readonly byte[] source;
    private readonly Dictionary<Node,Key> keys = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<Node> selected = new(ReferenceEqualityComparer.Instance);
    private HashSet<Node> saved = new(ReferenceEqualityComparer.Instance);
    public DiagnosticsResult Warnings { get; }
    public List<Node> Roots { get; }
    public string SourceName { get; }
    public int Count => selected.Count;
    public bool Modified => !selected.SetEquals(saved);
    public bool IsSignal(Node node) => keys.ContainsKey(node);
    public bool IsFavorite(Node node) => selected.Contains(node);

    private Project(byte[] bytes, string name)
    {
        source = bytes;
        SourceName = name;
        using var input = new MemoryStream(bytes, writable: false);
        Roots = Scl.Read(input);
        Warnings = Diagnostics.Inspect(Roots);
        var occurrences = new Dictionary<(string,string),int>();
        foreach (var leaf in Roots.SelectMany(root => root.Leaves()))
        {
            if (leaf.Kind is not ("DA" or "BDA" or "DAI")) continue;
            var pair = (leaf.Path,leaf.Fc);
            var index = occurrences.GetValueOrDefault(pair);
            keys.Add(leaf,new(leaf.Path,leaf.Fc,index));
            occurrences[pair] = index + 1;
        }
    }

    public void Toggle(Node node)
    {
        if (!IsSignal(node)) throw new ArgumentException("Выберите атрибут модели.");
        if (!selected.Add(node)) selected.Remove(node);
    }

    public void MarkSaved() => saved = new(selected, ReferenceEqualityComparer.Instance);

    private static byte[] ReadBytes(Stream input, int limit)
    {
        using var output = new MemoryStream();
        var buffer = new byte[81920];
        int length;
        while ((length = input.Read(buffer)) > 0)
        {
            if (output.Length + length > limit) throw new InvalidDataException("Превышен допустимый размер файла.");
            output.Write(buffer, 0, length);
        }
        return output.ToArray();
    }

    public static Project Read(Stream input, string name)
    {
        if (!name.EndsWith(Extension, StringComparison.OrdinalIgnoreCase))
            return new(ReadBytes(input, SourceLimit), name);

        // Read only these two entries, never extract archive paths to disk.
        using var buffer = new MemoryStream(ReadBytes(input, SourceLimit + ManifestLimit + 1024 * 1024));
        using var zip = new ZipArchive(buffer, ZipArchiveMode.Read);
        byte[] Entry(string entryName, int limit)
        {
            var entry = zip.GetEntry(entryName) ?? throw new InvalidDataException($"Отсутствует {entryName}.");
            using var stream = entry.Open();
            return ReadBytes(stream, limit);
        }
        var info = JsonSerializer.Deserialize<Manifest>(Entry("project.json", ManifestLimit));
        if (info?.Version != 1 || info.Favorites == null || string.IsNullOrWhiteSpace(info.SourceName))
            throw new InvalidDataException("Некорректный формат или неподдерживаемая версия проекта.");
        var project = new Project(Entry("model.scl", SourceLimit), info.SourceName);
        var pending = info.Favorites.ToHashSet();
        foreach (var (signal,key) in project.keys)
            if (pending.Remove(key)) project.selected.Add(signal);
        if (pending.Count != 0 || project.Count != info.Favorites.Length)
            throw new InvalidDataException("Избранные сигналы не соответствуют модели проекта.");
        project.MarkSaved();
        return project;
    }

    public void Save(string path)
    {
        if (!path.EndsWith(Extension, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Укажите расширение {Extension}.");
        var info = new Manifest(1, SourceName, selected.Select(n => keys[n]).ToArray());
        var json = JsonSerializer.SerializeToUtf8Bytes(info);
        if (json.Length > ManifestLimit) throw new InvalidDataException("Список избранного слишком велик.");

        AtomicFile.Write(path, output => {
            using (var archive = new ZipArchive(output, ZipArchiveMode.Create))
            {
                using (var entry = archive.CreateEntry("project.json").Open()) entry.Write(json);
                using (var entry = archive.CreateEntry("model.scl").Open()) entry.Write(source);
            }
        });
    }
}
