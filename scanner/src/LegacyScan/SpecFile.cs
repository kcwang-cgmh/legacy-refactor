using System.Text.RegularExpressions;

namespace LegacyScan;

internal sealed record SpecRule(string Id, string Text, string Source, string Certainty);

internal sealed record SpecQuestion(bool IsAnswered, string Text);

internal sealed record SpecFeature(string Name, string Decision);

/// <summary>一份功能規格。只取檢查需要的欄位，其他內容由人自由發揮。</summary>
internal sealed partial class SpecFile
{
    // 檢查程式認得的標題，要和 write-spec skill 的範本一致
    public const string Operations = "操作", Rules = "規則", Data = "資料", Features = "桌面專屬功能", Cases = "驗收案例", Excluded = "不列入", Questions = "請先確認";

    public const string NotStarted = "未開始", Draft = "草稿", Waiting = "待確認", Confirmed = "已確認";
    public const string Keep = "照舊", Change = "修改", Drop = "不做";
    /// <summary>Guess 要問同仁；TryIt 只要開舊程式操作一次就知道，不用占用同仁的時間。</summary>
    public const string Certain = "程式碼明確", Guess = "推測", TryIt = "待實測", ConfirmedByPeople = "同仁確認";
    public const string Undecided = "待決定";

    [GeneratedRegex("`([^`]+)`")]
    private static partial Regex CodeSpan();

    [GeneratedRegex(@"\bR(\d+)(?:\s*[-–—~～至到]\s*R(\d+))?\b")]
    private static partial Regex RuleId();

    [GeneratedRegex(@"〈([^〉]+)〉\s*的?\s*(R\d+)\b")]
    private static partial Regex OtherSpecRule();

    [GeneratedRegex(@"^\s*[-*]\s*([^：:|`]{2,6})[：:]\s*(.*)$")]
    private static partial Regex HeaderLine();

    [GeneratedRegex(@"^\s*[-*]\s*\[([ xX])\]\s*(.+)$")]
    private static partial Regex CheckBox();

    [GeneratedRegex(@"(?<!\\)\|")]
    private static partial Regex CellBorder();

    private readonly Dictionary<string, string> _header = [];
    private readonly Dictionary<string, List<string>> _sections = [];

    public SpecFile(string name, string text)
    {
        Name = name;
        Text = text;
        List<string>? section = null;
        foreach (var line in text.Split('\n').Select(l => l.TrimEnd('\r')))
        {
            if (line.StartsWith("## ", StringComparison.Ordinal)) _sections[line[3..].Trim()] = section = [];
            else if (section is not null) section.Add(line);
            else if (line.StartsWith("# ", StringComparison.Ordinal)) Title = line[2..].Trim();
            else if (HeaderLine().Match(line) is { Success: true } m) _header[m.Groups[1].Value.Trim()] = m.Groups[2].Value.Trim();
        }
    }

    public string Name { get; }

    public string Text { get; }

    public string Title { get; } = "";

    public string Status => Header("狀態");

    public string Handling => Header("處理方式");

    public string Confirmation => Header("確認");

    /// <summary>沒有畫面的功能（例如排程）寫「無」。</summary>
    public IReadOnlyList<string> Forms => Header("來源畫面").Split(['、', ',', '，'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(f => f.Trim('`')).Where(f => f != "無").ToList();

    public bool IsStarted => Status != NotStarted;

    public bool Has(string section) => _sections.ContainsKey(section);

    public IReadOnlyList<SpecRule> RuleRows => Table(Rules).Select(r => new SpecRule(r("編號"), r("規則"), r("來源"), r("把握度").Replace("⚠️", "").Trim())).ToList();

    public IReadOnlyList<SpecFeature> FeatureRows => Table(Features).Select(r => new SpecFeature(r("功能"), r("決定"))).ToList();

    public IReadOnlyList<SpecQuestion> QuestionRows => Lines(Questions).Select(l => CheckBox().Match(l)).Where(m => m.Success)
        .Select(m => new SpecQuestion(m.Groups[1].Value != " ", m.Groups[2].Value)).ToList();

    public IEnumerable<string> OperationIds => Table(Operations).SelectMany(r => Codes(r("對照")));

    public IEnumerable<string> DataIds => Table(Data).SelectMany(r => Codes(r("對照")));

    public IReadOnlyList<string> ExcludedRows => Table(Excluded).Select(r => r("項目")).Where(i => i is not ("" or "無" or "沒有")).ToList();

    public IEnumerable<string> ExcludedIds => ExcludedRows.SelectMany(Codes);

    /// <summary>不列入的項目都要寫原因，否則等於默默漏掉。</summary>
    public IEnumerable<string> ExcludedWithoutReason => Table(Excluded).Where(r => r("原因").Length == 0).Select(r => r("項目")).Intersect(ExcludedRows);

    public HashSet<string> RulesWithCase => Table(Cases).SelectMany(r => RuleIds(r("規則"))).ToHashSet();

    /// <summary>「R2～R9」算 R2 到 R9 全部。別份規格的規則不算，見 <see cref="RulesElsewhere"/>。</summary>
    public static IEnumerable<string> RuleIds(string text) => RuleId().Matches(OtherSpecRule().Replace(text, "")).SelectMany(m =>
    {
        var from = int.Parse(m.Groups[1].Value);
        var to = m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : from;
        return Enumerable.Range(from, Math.Clamp(to - from + 1, 1, 200)).Select(n => $"R{n}");
    });

    /// <summary>寫成「〈假單核准〉的 R16」的規則。</summary>
    public IEnumerable<(string Title, string Rule)> RulesElsewhere => OtherSpecRule().Matches(Text).Select(m => (m.Groups[1].Value.Trim(), m.Groups[2].Value)).Distinct();

    private static IEnumerable<string> Codes(string cell) => CodeSpan().Matches(cell).Select(m => m.Groups[1].Value.Trim());

    private string Header(string name) => _header.GetValueOrDefault(name, "");

    private List<string> Lines(string section) => _sections.GetValueOrDefault(section, []);

    /// <summary>用欄位名稱取值，欄位順序可以不同，也可以多加欄位。</summary>
    private IEnumerable<Func<string, string>> Table(string section)
    {
        string[]? columns = null;
        foreach (var line in Lines(section).Where(l => l.TrimStart().StartsWith('|')))
        {
            var cells = CellBorder().Split(line.Trim()).Skip(1).Select(c => c.Replace("\\|", "|").Trim()).ToArray();
            if (cells.All(c => c.All(x => x is '-' or ':' or ' '))) continue;
            if (columns is null) { columns = cells; continue; }
            var names = columns;
            yield return column => Array.IndexOf(names, column) is >= 0 and var i && i < cells.Length ? cells[i] : "";
        }
    }
}
