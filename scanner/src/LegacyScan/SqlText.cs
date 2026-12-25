using System.Text.RegularExpressions;

namespace LegacyScan;

internal sealed record SqlInfo(string Verb, IReadOnlyList<string> Reads, IReadOnlyList<string> Writes, IReadOnlyList<string> Procedures);

/// <summary>
/// 判斷一段文字是不是 SQL，並找出讀寫哪些資料表。
/// 這不是完整的 SQL 解析器：只看 FROM / JOIN / INTO 這些關鍵字後面接的名稱。
/// </summary>
internal static partial class SqlText
{
    [GeneratedRegex(@"--[^\n]*|/\*.*?\*/", RegexOptions.Singleline)]
    private static partial Regex Comments();

    [GeneratedRegex(@"'(?:[^']|'')*'?")]
    private static partial Regex Literals();

    // {…} 是執行時才知道的內容，當成名稱的一部分，例如 {schema}.ORDERS
    [GeneratedRegex(@"(?:\{[^}]*\}|""[^""]+""|\[[^\]]+\]|[\p{L}_#$][\p{L}\p{N}_#$]*)(?:\s*\.\s*(?:\{[^}]*\}|""[^""]+""|\[[^\]]+\]|[\p{L}_#$][\p{L}\p{N}_#$]*)|\{[^}]*\}|(?<=\})[\p{L}\p{N}_#$]+)*|:=|[(),;*]|[:@]\w+|\S")]
    private static partial Regex Tokens();

    private static readonly HashSet<string> EnglishWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "the", "a", "an", "this", "that", "these", "those", "your", "my", "our", "its", "all", "any", "one", "which", "existing", "selected", "current",
    };

    private static readonly HashSet<string> EndsFromList = new(StringComparer.Ordinal)
    {
        "WHERE", "GROUP", "ORDER", "HAVING", "UNION", "INTERSECT", "MINUS", "EXCEPT", "CONNECT", "START", "SET", "SELECT", "VALUES", "FETCH", "LIMIT", "FOR", "WHEN", "RETURNING", "WITH",
    };

    private static readonly HashSet<string> BlockKeywords = new(StringComparer.Ordinal)
    {
        "BEGIN", "END", "IF", "ELSE", "ELSIF", "THEN", "LOOP", "WHILE", "FOR", "RETURN", "COMMIT", "ROLLBACK", "SAVEPOINT", "NULL", "RAISE", "EXCEPTION", "WHEN", "DECLARE",
        "SELECT", "INSERT", "UPDATE", "DELETE", "MERGE", "OPEN", "CLOSE", "FETCH", "EXIT", "EXECUTE", "IMMEDIATE", "CALL", "EXEC", "TRUNCATE", "SET", "WITH", "LOCK",
    };

    public static SqlInfo? Analyze(string text)
    {
        var clean = Literals().Replace(Comments().Replace(text, " "), "''").Trim().TrimStart('(').TrimStart();
        var tokens = Tokens().Matches(clean).Select(m => m.Value).ToList();
        if (tokens.Count < 2) return null;

        var upper = tokens.Select(t => t.ToUpperInvariant()).ToList();
        if (FindVerb(tokens, upper) is not { } verb) return null;

        var info = Collect(verb, tokens, upper);
        // 「Select a file from the list」這種英文句子也符合 SELECT … FROM 的樣子
        var names = info.Reads.Concat(info.Writes);
        var isShouting = tokens[0] == upper[0];
        return !isShouting && names.Any(EnglishWords.Contains) ? null : info;
    }

    /// <summary>整個 .sql 檔。裡面會有很多段，只整理出讀寫哪些資料表。</summary>
    public static SqlInfo AnalyzeScript(string text)
    {
        const int limit = 2_000_000; // 匯出的資料可能很大，前面的部分已足夠看出用到哪些資料表
        var clean = Literals().Replace(Comments().Replace(text.Length > limit ? text[..limit] : text, " "), "''");
        var tokens = Tokens().Matches(clean).Select(m => m.Value).ToList();
        return Collect(Script, tokens, tokens.Select(t => t.ToUpperInvariant()).ToList());
    }

    /// <summary>程式讀取 .sql 檔來執行，真正的內容在那個檔案裡。</summary>
    public const string Script = "SCRIPT";

    [GeneratedRegex(@"^[^\n<>|*?""]{1,200}\.sql$", RegexOptions.IgnoreCase)]
    private static partial Regex ScriptPath();

    public static bool IsScriptPath(string text) => ScriptPath().IsMatch(text.Trim());

    private static string? FindVerb(List<string> tokens, List<string> upper)
    {
        if (LooksLikeSql(upper[0], tokens, upper)) return upper[0];
        // 主要的 SQL 前面可能先有設定，例如 ALTER SESSION SET …; SELECT …
        if (upper[0] is not ("SET" or "ALTER" or "LOCK" or "CREATE" or "DROP" or "USE" or "DECLARE" or "IF")) return null;
        for (var i = 1; i < tokens.Count - 1; i++)
            if (upper[i] is "SELECT" or "INSERT" or "UPDATE" or "DELETE" or "MERGE" && LooksLikeSql(upper[i], tokens[i..], upper[i..])) return upper[i];
        return null;
    }

    private static bool LooksLikeSql(string verb, List<string> tokens, List<string> upper)
    {
        var isShouting = tokens[0] == verb;
        return verb switch
        {
            "SELECT" => upper[1] != "FROM" && upper.Contains("FROM") || (isShouting && tokens.Any(t => t is "," or "*" || t.Contains('.')) || upper is [_, _, "(", .., ")"] or [_, _, "(", .., ")", ";"]),
            "INSERT" => upper[1] is "INTO" or "ALL" or "FIRST",
            "UPDATE" => upper.Contains("SET") && upper.Count > 3 && tokens.Contains("="),
            "DELETE" => upper[1] == "FROM" ? upper.Count > 2 : upper.Contains("WHERE") || (isShouting && upper.Count == 2 && tokens[1] == upper[1]),
            "MERGE" => upper[1] == "INTO",
            "WITH" => upper.Contains("AS") && upper.Contains("SELECT"),
            "TRUNCATE" => upper[1] == "TABLE",
            "CREATE" or "ALTER" or "DROP" or "LOCK" => isShouting && upper[1] is "TABLE" or "GLOBAL" && upper.Count > 2 && !upper.Contains("SELECT") && !tokens.Contains(";"),
            "BEGIN" or "DECLARE" => upper.Contains("END") && tokens.Contains(";"),
            "CALL" => isShouting || tokens.Contains("("),
            "EXEC" or "EXECUTE" => isShouting || tokens[1].Contains('.') || tokens[1].Contains('_'),
            _ => false,
        };
    }

    private enum State { None, ExpectTable, AfterTable }

    private static SqlInfo Collect(string verb, List<string> tokens, List<string> upper)
    {
        var reads = new SortedSet<string>(StringComparer.Ordinal);
        var writes = new SortedSet<string>(StringComparer.Ordinal);
        var procedures = new SortedSet<string>(StringComparer.Ordinal);
        var withNames = new HashSet<string>(StringComparer.Ordinal);
        var levels = new Stack<(State State, string Function)>();
        var state = State.None;
        var statement = "";

        string At(int i) => i >= 0 && i < upper.Count ? upper[i] : "";
        bool IsName(int i) => i < tokens.Count && (char.IsLetter(tokens[i][0]) || tokens[i][0] is '_' or '#' or '"' or '[' or '{');

        for (var i = 0; i < upper.Count; i++)
        {
            var token = upper[i];
            var previous = At(i - 1);

            if (previous is "" or ";" or "BEGIN" or "THEN" or "ELSE" or "LOOP") statement = token;

            switch (token)
            {
                case "(":
                    levels.Push((state == State.ExpectTable ? State.AfterTable : state, previous));
                    state = state == State.ExpectTable ? State.ExpectTable : State.None;
                    continue;
                case ")":
                    state = levels.Count > 0 ? levels.Pop().State : State.None;
                    continue;
                case ";":
                    levels.Clear();
                    state = State.None;
                    continue;
                case ",":
                    if (state == State.AfterTable) state = State.ExpectTable;
                    continue;
                case "FROM":
                    // EXTRACT(YEAR FROM 日期)、TRIM(' ' FROM 欄位) 的 FROM 後面不是資料表
                    if (levels.Count > 0 && levels.Peek().Function is "EXTRACT" or "TRIM" or "SUBSTRING" or "OVERLAY") continue;
                    if (previous is "DELETE" or "DISTINCT") { if (previous == "DELETE" && IsName(i + 1)) writes.Add(Normalize(tokens[i + 1])); continue; }
                    state = State.ExpectTable;
                    continue;
                case "JOIN":
                case "USING" when statement == "MERGE":
                    state = State.ExpectTable;
                    continue;
                case "INTO":
                    if ((previous is "INSERT" or "MERGE" || statement == "INSERT" && At(1) is "ALL" or "FIRST") && IsName(i + 1)) { writes.Add(Normalize(tokens[i + 1])); state = State.None; }
                    continue;
                case "UPDATE":
                    if (previous is not ("FOR" or "ON") && At(i + 1) is not ("SET" or "OF" or "") && IsName(i + 1)) writes.Add(Normalize(tokens[i + 1]));
                    continue;
                case "DELETE":
                    if (previous != "ON" && At(i + 1) is not ("FROM" or "WHERE" or "") && IsName(i + 1)) writes.Add(Normalize(tokens[i + 1]));
                    continue;
                case "TABLE" when previous is "TRUNCATE" or "CREATE" or "ALTER" or "DROP" or "LOCK" or "TEMPORARY":
                    var name = i + 1;
                    while (At(name) is "IF" or "NOT" or "EXISTS") name++;
                    if (IsName(name)) writes.Add(Normalize(tokens[name]));
                    continue;
                case "AS" when verb == "WITH" && At(i + 1) == "(":
                    withNames.Add(Normalize(previous == ")" ? NameBeforeColumns(tokens, i - 1) : tokens[i - 1]));
                    continue;
            }

            if (EndsFromList.Contains(token)) { state = State.None; continue; }

            if (previous is "CALL" or "EXEC" or "EXECUTE" && token != "IMMEDIATE" && IsName(i)
                || previous is ";" or "BEGIN" or "THEN" or "ELSE" && IsName(i) && !BlockKeywords.Contains(token) && At(i + 1) is "(" or ";"
                || previous is ":=" && IsName(i) && token.Contains('.') && At(i + 1) == "(")
            {
                procedures.Add(Normalize(tokens[i]));
                continue;
            }

            if (state == State.ExpectTable && IsName(i))
            {
                state = State.AfterTable;
                // 後面接括號的是函式，例如 TABLE(pkg.list())
                if (At(i + 1) != "(" && token != "DUAL" && token != "LATERAL") reads.Add(Normalize(tokens[i]));
            }
        }

        reads.ExceptWith(withNames);
        return new SqlInfo(verb, [.. reads], [.. writes], [.. procedures]);
    }

    private static string NameBeforeColumns(List<string> tokens, int close)
    {
        var open = tokens.LastIndexOf("(", close);
        return open > 0 ? tokens[open - 1] : tokens[close];
    }

    /// <summary>Oracle 不分大小寫，統一成大寫才能比對；{…} 是程式碼，保留原樣。</summary>
    internal static string Normalize(string name)
    {
        name = Regex.Replace(name, @"[""\[\]\s]", "");
        return Regex.Replace(name, @"\{[^}]*\}|[^{]+", m => m.Value[0] == '{' ? m.Value : m.Value.ToUpperInvariant());
    }
}
