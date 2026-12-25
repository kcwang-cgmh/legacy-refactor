namespace LegacyScan;

// 兩種語言的讀取器都產出這些「事實」，後面的分析就不用管原本是 C# 還是 VB。

internal enum TypeKind { Class, Interface, Module }

/// <summary>一個類別宣告。partial 類別的每一段各是一個 TypePart。</summary>
internal sealed class TypePart
{
    public required string Name { get; init; }
    /// <summary>命名空間加上外層類別。</summary>
    public required string Container { get; init; }
    public required TypeKind Kind { get; init; }
    public required string File { get; init; }
    public required int Line { get; init; }
    public required bool IsVisualBasic { get; init; }
    public bool IsAbstract { get; init; }
    public List<string> Bases { get; } = [];
    /// <summary>欄位、屬性與方法回傳值的型別，用來判斷 dao.Save() 的 dao 是哪個類別。</summary>
    public List<MemberFact> Members { get; } = [];
    public List<MethodFact> Methods { get; } = [];
    public List<HookFact> Hooks { get; } = [];
    public List<PropertyFact> Properties { get; } = [];
    public List<TypeUse> Uses { get; } = [];
    public List<NativeCall> NativeCalls { get; } = [];
}

internal sealed record MemberFact(string Name, string Type, int Line, bool IsField);

/// <summary>可執行的一段程式：方法、建構子、屬性，或欄位的初始值。</summary>
internal sealed class MethodFact
{
    public required string Name { get; init; }
    public required string File { get; init; }
    public required int Line { get; init; }
    public required int EndLine { get; init; }
    public bool IsOverride { get; init; }
    /// <summary>真正的方法。屬性、欄位初始值也會記成 MethodFact，但不能拿來接事件。</summary>
    public bool IsCallable { get; init; }
    public List<string> Parameters { get; } = [];
    public Dictionary<string, LocalFact> Locals { get; init; } = [];
    public HashSet<CallFact> Calls { get; } = [];
    public List<StringSite> Strings { get; } = [];
    public List<ProcedureName> ProcedureNames { get; } = [];
}

/// <summary>區域變數的型別；用 var 宣告時改記初始值的來源，例如 var dao = factory.Create()。</summary>
internal sealed record LocalFact(string? Type, MemberPath? From);

/// <summary>以點連接的存取路徑，例如 this.service.Orders。Root 是 new X() 或轉型時的型別。</summary>
internal sealed record MemberPath(string? RootType, string Names)
{
    public string[] Parts => Names.Length == 0 ? [] : Names.Split('.');
}

/// <summary>呼叫方法或讀取成員。Receiver 為 null 代表自己這個類別；無法判斷對象時 IsUnknown 為 true。</summary>
internal sealed record CallFact(MemberPath? Receiver, string Name, bool IsUnknown, string Arguments)
{
    /// <summary>字串引數的位置與內容，用來找包裝過的 Stored Procedure 呼叫和跳出的訊息。</summary>
    public IEnumerable<(int Index, string Text)> StringArguments =>
        Arguments.Length == 0
            ? []
            : Arguments.Split('\u0001').Select(a => a.Split('\u0002')).Select(a => (int.Parse(a[0]), a[1]));

    public static string PackArguments(IEnumerable<(int Index, string Text)> args) =>
        string.Join('\u0001', args.Select(a => $"{a.Index}\u0002{a.Text}"));
}

/// <summary>事件綁定。IsCertain 為 false 時，也可能只是 total += amount 這種加法。</summary>
internal sealed record HookFact(string Target, string Event, CallFact? Handler, MethodFact? Inline, string File, int Line, bool IsCertain);

internal sealed record PropertyFact(string Target, string Name, string Value);

/// <summary>程式中出現的型別名稱，Member 是後面接的成員，例如 Process.Start。</summary>
internal sealed record TypeUse(string Type, string? Member, int Line);

/// <summary>組合完成的一段字串。{…} 代表執行時才知道的內容。</summary>
internal sealed record StringSite(string Text, int Line, bool IsDynamic, bool IsConditional, string? AssignedTo);

/// <summary>Stored Procedure 名稱。名稱來自參數時 Text 為 null，由呼叫端決定。</summary>
internal sealed record ProcedureName(string? Text, string Expression, int Line);

/// <summary>DllImport 或 VB 的 Declare。</summary>
internal sealed record NativeCall(string Library, int Line);

internal sealed class FileFacts
{
    public List<TypePart> Types { get; } = [];
    public List<TypeUse> Imports { get; } = [];
    public List<SecretFact> Secrets { get; } = [];
    public int SyntaxErrors { get; set; }
}

internal sealed record SecretFact(string File, int Line, string Reason);
