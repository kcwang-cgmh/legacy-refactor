namespace LegacyScan;

// 輸出格式（scan.json）。給其他程式讀取用，改欄位時要更新 SchemaVersion。

public sealed record ScanResult(
    int SchemaVersion,
    string Source,
    FileSummary Files,
    IReadOnlyList<ProjectInfo> Projects,
    IReadOnlyList<FormInfo> Forms,
    IReadOnlyList<SqlEntry> Sql,
    IReadOnlyList<TableUse> Tables,
    IReadOnlyList<FeatureUse> Features,
    IReadOnlyList<SqlLink> Startup,
    IReadOnlyList<Location> Secrets)
{
    public const int CurrentSchema = 1;
}

/// <summary>Detail 說明那個位置有什麼，不會包含密碼內容。</summary>
public sealed record Location(string File, int Line, string Detail);

public sealed record FileSummary(
    int Scanned,
    int Big5,
    IReadOnlyList<string> UncertainEncoding,
    IReadOnlyList<string> Unreadable,
    IReadOnlyList<string> SyntaxErrors,
    IReadOnlyList<string> NotCompiled,
    IReadOnlyList<string> BrokenProjects,
    IReadOnlyList<string> Reports,
    IReadOnlyList<string> SqlScripts,
    IReadOnlyList<string> PossibleData);

/// <param name="IsInferred">基底類別不在這份程式碼裡，由名稱或 InitializeComponent 推測是表單。</param>
public sealed record FormInfo(
    string Id,
    string Name,
    string Kind,
    string? Title,
    string File,
    int Line,
    string? BaseType,
    bool IsInferred,
    IReadOnlyList<ControlInfo> Controls,
    IReadOnlyList<ActionInfo> Actions,
    IReadOnlyList<GridInfo> Grids,
    IReadOnlyList<string> ButtonsWithoutHandler,
    IReadOnlyList<string> Opens,
    IReadOnlyList<string> OpenedBy,
    IReadOnlyList<string> Sql,
    IReadOnlyList<string> Features);

public sealed record ControlInfo(string Name, string Type, string? Text);

/// <param name="IsUserAction">使用者直接操作的（按鈕、選單、雙擊…）；其他是載入、計時器等。</param>
/// <param name="HandlerFound">false 代表處理的方法不在這份程式碼裡。</param>
/// <param name="Messages">會跳出的訊息，常常就是檢查規則。</param>
/// <param name="Unresolved">可能會用到資料庫，但無法判斷呼叫的是哪個類別。</param>
public sealed record ActionInfo(
    string Id,
    string Control,
    string? ControlType,
    string? Text,
    string Event,
    bool IsUserAction,
    string Handler,
    bool HandlerFound,
    string File,
    int Line,
    string? InheritedFrom,
    IReadOnlyList<SqlLink> Sql,
    IReadOnlyList<string> Opens,
    IReadOnlyList<string> Features,
    IReadOnlyList<string> Messages,
    IReadOnlyList<string> Unresolved);

/// <param name="Via">從操作走到這段 SQL 經過的方法。</param>
public sealed record SqlLink(string Id, string Via);

public sealed record GridInfo(
    string Name,
    string Type,
    string Editing,
    IReadOnlyList<string> Evidence,
    int FrozenColumns,
    bool VirtualMode,
    IReadOnlyList<string> Columns);

/// <param name="Verb">SELECT、INSERT…；直接呼叫 Stored Procedure 時是 PROCEDURE；讀取 .sql 檔來執行時是 SCRIPT，Text 是檔案路徑。</param>
/// <param name="IsDynamic">含有執行時才決定的內容，在 Text 裡以 {…} 表示。</param>
/// <param name="IsConditional">有些片段在 if 或迴圈裡，不一定每次都會接上。</param>
public sealed record SqlEntry(
    string Id,
    string Verb,
    string Text,
    string Owner,
    string File,
    int Line,
    bool IsDynamic,
    bool IsConditional,
    IReadOnlyList<string> Reads,
    IReadOnlyList<string> Writes,
    IReadOnlyList<string> Procedures,
    IReadOnlyList<string> UsedBy);

public sealed record TableUse(string Name, IReadOnlyList<string> ReadBy, IReadOnlyList<string> WrittenBy);

public sealed record FeatureUse(string Category, string Detail, string? Owner, string File, int Line);
