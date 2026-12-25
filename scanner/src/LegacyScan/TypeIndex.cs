using System.Text.RegularExpressions;

namespace LegacyScan;

/// <summary>合併 partial 之後的類別。</summary>
internal sealed class TypeInfo
{
    public required string Project { get; init; }
    public required List<TypePart> Parts { get; init; }
    public List<TypeInfo> Bases { get; } = [];
    public List<TypeInfo> Derived { get; } = [];
    /// <summary>不在這份程式碼裡的基底類別或介面。</summary>
    public List<string> ExternalBases { get; } = [];

    public TypePart Main => Parts.FirstOrDefault(p => !p.File.Contains(".designer.", StringComparison.OrdinalIgnoreCase)) ?? Parts[0];
    public string Name => Parts[0].Name;
    public string FullName => Parts[0].Container.Length == 0 ? Name : Parts[0].Container + "." + Name;
    public TypeKind Kind => Parts[0].Kind;
    public bool IsAbstract => Parts.Any(p => p.IsAbstract);
    public StringComparison Comparison => Parts[0].IsVisualBasic ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    public IEnumerable<MethodFact> Methods => Parts.SelectMany(p => p.Methods);
    public IEnumerable<MemberFact> Members => Parts.SelectMany(p => p.Members);
    public IEnumerable<HookFact> Hooks => Parts.SelectMany(p => p.Hooks);
    public IEnumerable<PropertyFact> Properties => Parts.SelectMany(p => p.Properties);

    // 追呼叫關係時會查幾十萬次，所以這些結果只算一次。繼承關係在 TypeIndex 建好之後就不會再變。
    private List<TypeInfo>? _lineage, _descendants;
    private ILookup<string, MethodFact>? _methodsByName;
    private Dictionary<string, string?>? _memberTypes;

    /// <summary>自己，然後一路往上的基底類別。</summary>
    public IReadOnlyList<TypeInfo> Lineage() => _lineage ??= Walk([this], t => t.Bases);

    public IReadOnlyList<TypeInfo> Descendants() => _descendants ??= Walk(Derived, t => t.Derived);

    public IEnumerable<MethodFact> MethodsNamed(string name) =>
        (_methodsByName ??= Methods.ToLookup(m => m.Name, StringComparer.FromComparison(Comparison)))[name];

    /// <summary>欄位、屬性或方法回傳值的型別，包含從基底類別繼承來的。</summary>
    public string? MemberType(string name)
    {
        _memberTypes ??= new Dictionary<string, string?>(StringComparer.FromComparison(Comparison));
        if (!_memberTypes.TryGetValue(name, out var type))
            _memberTypes[name] = type = Lineage().SelectMany(t => t.Members.Where(m => m.Name.Equals(name, t.Comparison))).FirstOrDefault()?.Type;
        return type;
    }

    private static List<TypeInfo> Walk(IEnumerable<TypeInfo> start, Func<TypeInfo, List<TypeInfo>> next)
    {
        var result = new List<TypeInfo>();
        var seen = new HashSet<TypeInfo>();
        var queue = new Queue<TypeInfo>(start);
        while (queue.TryDequeue(out var type))
        {
            if (!seen.Add(type)) continue;
            result.Add(type);
            foreach (var t in next(type)) queue.Enqueue(t);
        }
        return result;
    }
}

internal sealed partial class TypeIndex
{
    [GeneratedRegex(@"<.*>|\(\s*Of\b.*\)|\[[\],]*\]|\(\s*\)|\?|^global::|^Global\.", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex Decorations();

    private readonly ILookup<string, TypeInfo> _byName;
    private readonly Dictionary<(string, TypeInfo), List<TypeInfo>> _resolved = [];

    public TypeIndex(IEnumerable<(string Project, TypePart Part)> parts)
    {
        Types = parts
            .GroupBy(p => (p.Project, p.Part.IsVisualBasic, Name: Key(p.Part)))
            .Select(g => new TypeInfo { Project = g.Key.Project, Parts = [.. g.Select(p => p.Part)] })
            .OrderBy(t => t.FullName, StringComparer.Ordinal).ThenBy(t => t.Project, StringComparer.Ordinal).ToList();
        _byName = Types.ToLookup(t => t.Name, StringComparer.OrdinalIgnoreCase);

        foreach (var type in Types)
        {
            foreach (var name in type.Parts.SelectMany(p => p.Bases).Distinct())
            {
                var found = Resolve(name, type).Where(t => t != type).ToList();
                if (found.Count == 0) type.ExternalBases.Add(name);
                foreach (var b in found)
                {
                    if (type.Bases.Contains(b)) continue;
                    type.Bases.Add(b);
                    b.Derived.Add(type);
                }
            }
        }
    }

    public List<TypeInfo> Types { get; }

    private static string Key(TypePart part)
    {
        var name = part.Container + "." + part.Name;
        return part.IsVisualBasic ? name.ToUpperInvariant() : name;
    }

    /// <summary>去掉泛型、陣列等修飾後的簡單名稱。</summary>
    public static string SimpleName(string type) => Decorations().Replace(type, "").Split('.')[^1].Trim();

    /// <summary>找出程式中寫的型別名稱是專案裡的哪個類別；找不到代表是外部元件。</summary>
    public List<TypeInfo> Resolve(string typeText, TypeInfo context)
    {
        if (!_resolved.TryGetValue((typeText, context), out var found)) _resolved[(typeText, context)] = found = Find(typeText, context);
        return found;
    }

    private List<TypeInfo> Find(string typeText, TypeInfo context)
    {
        var name = Decorations().Replace(typeText, "").Trim();
        var candidates = _byName[name.Split('.')[^1]]
            .Where(t => t.Name.Equals(name.Split('.')[^1], context.Comparison))
            .Where(t => !name.Contains('.') || Matches(t, name)).ToList();
        if (candidates.Count <= 1) return candidates;

        // 同名類別：先看同一個專案、同一個命名空間
        var sameProject = candidates.Where(t => t.Project == context.Project).ToList();
        if (sameProject.Count > 0) candidates = sameProject;
        var sameContainer = candidates.Where(t => context.FullName.StartsWith(t.Parts[0].Container + ".", StringComparison.OrdinalIgnoreCase)).ToList();
        return sameContainer.Count == 1 ? sameContainer : candidates;
    }

    private static bool Matches(TypeInfo type, string qualified)
    {
        if (type.FullName.Equals(qualified, StringComparison.OrdinalIgnoreCase)
            || type.FullName.EndsWith("." + qualified, StringComparison.OrdinalIgnoreCase)) return true;
        // VB 的根命名空間寫在專案檔，程式碼裡看不到
        return type.Parts[0].IsVisualBasic && !qualified.StartsWith("System.", StringComparison.OrdinalIgnoreCase)
            && qualified.EndsWith("." + type.FullName, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>一路往上找到第一個外部基底類別，例如 OrderForm → BaseForm → Form。</summary>
    public static string? ExternalRoot(TypeInfo type)
    {
        var bases = type.Lineage().SelectMany(t => t.ExternalBases).Select(SimpleName).ToList();
        return bases.FirstOrDefault(b => !IsInterfaceName(b)) ?? bases.FirstOrDefault();
    }

    private static bool IsInterfaceName(string name) => name.Length > 1 && name[0] == 'I' && char.IsUpper(name[1]);

    /// <summary>控制項實際上是哪一種：專案自訂的 MyGrid : DataGridView 會回傳 DataGridView。</summary>
    public string RootTypeName(string typeText, TypeInfo context) =>
        Resolve(typeText, context) is [var own, ..] ? ExternalRoot(own) ?? own.Name : SimpleName(typeText);
}
