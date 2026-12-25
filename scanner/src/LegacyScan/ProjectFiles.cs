using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace LegacyScan;

public sealed record ProjectInfo(
    string Name,
    string File,
    string Language,
    string? TargetFramework,
    string? OutputType,
    bool ClickOnce,
    IReadOnlyList<string> References,
    IReadOnlyList<string> ComReferences);

/// <param name="Compiled">每個有被編譯的檔案屬於哪個專案檔；null 代表找不到任何專案檔。</param>
internal sealed record ProjectSet(List<ProjectInfo> Projects, Dictionary<string, string>? Compiled, List<string> Failed);

/// <summary>讀 .csproj / .vbproj：框架版本、第三方元件，以及哪些檔案真的有被編譯。</summary>
internal static partial class ProjectFiles
{
    // 隨 .NET Framework 附的組件不算第三方。報表和 Office 雖然也是 Microsoft 開頭，但遷移時要處理，所以保留。
    [GeneratedRegex(@"^(System(\.(?!Data\.(OracleClient|SQLite)).*)?|mscorlib|Microsoft\.(CSharp|VisualBasic(\..*)?|Build(\..*)?)|Presentation(Core|Framework)|WindowsBase|WindowsFormsIntegration|UIAutomation.*|Accessibility|stdole|netstandard)$", RegexOptions.IgnoreCase)]
    private static partial Regex FrameworkAssembly();

    public static ProjectSet Read(SourceTree tree)
    {
        var projects = new List<ProjectInfo>();
        var failed = new List<string>();
        var compiled = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var path in tree.WithExtension(".csproj", ".vbproj"))
        {
            var isVb = path.EndsWith(".vbproj", StringComparison.OrdinalIgnoreCase);
            var folder = Parent(path);
            var sources = tree.WithExtension(isVb ? ".vb" : ".cs").Where(f => folder == "" || f.StartsWith(folder + "/", StringComparison.OrdinalIgnoreCase));

            XElement root;
            try
            {
                root = XDocument.Parse(tree.Read(path)?.Text ?? "").Root!;
            }
            catch (XmlException)
            {
                // 讀不懂專案檔時寧可多掃，不要漏掉
                failed.Add(path);
                foreach (var f in sources) compiled.TryAdd(f, path);
                continue;
            }

            var includes = Items(root, "Compile", "Include").SelectMany(p => Expand(p, folder, tree)).ToList();
            var isSdkStyle = root.Attribute("Sdk") is not null || Elements(root, "Sdk").Any();
            if (isSdkStyle)
            {
                var removed = Items(root, "Compile", "Remove").SelectMany(p => Expand(p, folder, tree)).ToHashSet(StringComparer.OrdinalIgnoreCase);
                foreach (var f in sources.Where(f => !removed.Contains(f))) compiled.TryAdd(f, path);
            }
            foreach (var f in includes) compiled.TryAdd(f, path);

            var references = Items(root, "Reference", "Include").Select(r => r.Split(',')[0].Trim())
                .Where(r => !FrameworkAssembly().IsMatch(r))
                .Concat(Elements(root, "PackageReference").Select(e => WithVersion(e.Attribute("Include")?.Value, e.Attribute("Version")?.Value ?? Child(e, "Version"))))
                .Concat(PackagesConfig(tree, folder));

            projects.Add(new ProjectInfo(
                System.IO.Path.GetFileNameWithoutExtension(path),
                path,
                isVb ? "VB.NET" : "C#",
                Value(root, "TargetFrameworkVersion") is { } old ? ".NET Framework " + old.TrimStart('v') : Value(root, "TargetFramework") ?? Value(root, "TargetFrameworks"),
                Value(root, "OutputType"),
                Value(root, "PublishUrl") is not null || Value(root, "GenerateManifests") == "true",
                MergeVersions(references),
                Items(root, "COMReference", "Include").Distinct().Order().ToList()));
        }

        return new ProjectSet(projects, projects.Count + failed.Count == 0 ? null : compiled, failed);
    }

    /// <summary>同一個元件常同時出現在 Reference 和 packages.config，留下有版本的那一筆。</summary>
    private static List<string> MergeVersions(IEnumerable<string?> references) =>
        references.OfType<string>().Where(r => r.Length > 0)
            .GroupBy(r => r.Split(' ')[0], StringComparer.OrdinalIgnoreCase)
            .Select(g => g.MaxBy(r => r.Length)!)
            .Order(StringComparer.OrdinalIgnoreCase).ToList();

    private static IEnumerable<string?> PackagesConfig(SourceTree tree, string folder)
    {
        var path = tree.Files.FirstOrDefault(f => f.Equals(Join(folder, "packages.config"), StringComparison.OrdinalIgnoreCase));
        if (path is null || tree.Read(path) is not { } file) return [];
        try
        {
            return Elements(XDocument.Parse(file.Text).Root!, "package")
                .Select(e => WithVersion(e.Attribute("id")?.Value, e.Attribute("version")?.Value)).ToList();
        }
        catch (XmlException) { return []; }
    }

    private static string? WithVersion(string? name, string? version) => version is null ? name : $"{name} {version}";

    // 舊專案檔有 XML 命名空間，新的沒有，所以只比對名稱
    private static IEnumerable<XElement> Elements(XElement root, string name) =>
        root.Descendants().Where(e => e.Name.LocalName == name);

    private static string? Child(XElement element, string name) =>
        element.Elements().FirstOrDefault(e => e.Name.LocalName == name)?.Value;

    private static string? Value(XElement root, string name) =>
        Elements(root, name).Select(e => e.Value.Trim()).FirstOrDefault(v => v.Length > 0);

    private static IEnumerable<string> Items(XElement root, string name, string attribute) =>
        Elements(root, name).Select(e => e.Attribute(attribute)?.Value).OfType<string>().SelectMany(v => v.Split(';', StringSplitOptions.RemoveEmptyEntries));

    private static IEnumerable<string> Expand(string include, string folder, SourceTree tree)
    {
        var path = Join(folder, Uri.UnescapeDataString(include.Trim()).Replace('\\', '/'));
        if (!path.Contains('*')) return [path];

        var pattern = "^" + Regex.Escape(path).Replace(@"\*\*/", "(.*/)?").Replace(@"\*", "[^/]*") + "$";
        return tree.Files.Where(f => Regex.IsMatch(f, pattern, RegexOptions.IgnoreCase));
    }

    private static string Parent(string path) => path.LastIndexOf('/') is var i and >= 0 ? path[..i] : "";

    /// <summary>接上資料夾並消掉 ..。</summary>
    private static string Join(string folder, string path)
    {
        var parts = new List<string>();
        foreach (var part in (folder + "/" + path).Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part == "..") { if (parts.Count > 0) parts.RemoveAt(parts.Count - 1); }
            else if (part != ".") parts.Add(part);
        }
        return string.Join('/', parts);
    }
}
