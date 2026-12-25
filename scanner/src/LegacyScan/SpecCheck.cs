using System.Text.RegularExpressions;

namespace LegacyScan;

/// <param name="Problems">一定要處理的：遺漏、對不到舊程式、格式不完整。Key 是規格檔名。</param>
/// <param name="NotCovered">還沒開始整理的畫面或 SQL，屬於進度，不算錯誤。</param>
/// <param name="Hints">不一定有錯，但值得再看一眼。</param>
internal sealed record SpecCheckResult(
    IReadOnlyList<SpecFile> Specs,
    IReadOnlyList<(string Spec, string Text)> Problems,
    IReadOnlyList<string> NotCovered,
    IReadOnlyList<(string Spec, string Text)> Hints);

/// <summary>拿規格和舊程式逐項比對，找出遺漏和對不到的內容。不判斷規則寫得對不對，那要由人確認。</summary>
internal sealed partial class SpecCheck
{
    [GeneratedRegex(@"`([^`]+?\.[A-Za-z]\w*):(\d+)(?:\s*[-–~]\s*(\d+))?`")]
    private static partial Regex SourceReference();

    [GeneratedRegex(@"\d{4}[-/]\d{1,2}[-/]\d{1,2}")]
    private static partial Regex Date();

    [GeneratedRegex(@"\{[^}]*\}")]
    private static partial Regex Placeholder();

    private readonly ScanResult _scan;
    private readonly SourceTree _tree;
    private readonly IReadOnlyList<SpecFile> _specs;
    private readonly List<(string, string)> _problems = [], _hints = [];
    private readonly List<string> _notCovered = [];
    private readonly Dictionary<string, string[]> _lines = [];

    private SpecCheck(ScanResult scan, SourceTree tree, IReadOnlyList<SpecFile> specs) => (_scan, _tree, _specs) = (scan, tree, specs);

    public static SpecCheckResult Run(ScanResult scan, SourceTree tree, IReadOnlyList<SpecFile> specs)
    {
        var check = new SpecCheck(scan, tree, specs);
        foreach (var spec in specs) check.CheckSpec(spec);
        foreach (var form in scan.Forms) check.CheckForm(form);
        check.CheckSqlWithoutForm();
        return new SpecCheckResult(specs, check._problems, check._notCovered, check._hints);
    }

    // ---- 單一規格 ----

    private void CheckSpec(SpecFile spec)
    {
        void Problem(string text) => _problems.Add((spec.Name, text));

        if (spec.Status is not (SpecFile.NotStarted or SpecFile.Draft or SpecFile.Waiting or SpecFile.Confirmed))
            Problem($"狀態要填「{SpecFile.NotStarted}、{SpecFile.Draft}、{SpecFile.Waiting}、{SpecFile.Confirmed}」其中一個");
        foreach (var form in spec.Forms.Where(f => _scan.Forms.All(x => x.Id != f))) Problem($"來源畫面 `{form}` 在舊程式裡找不到");
        if (!spec.IsStarted) return;

        if (spec.Handling is not (SpecFile.Keep or SpecFile.Change or SpecFile.Drop) && (spec.Handling != SpecFile.Undecided || spec.Status == SpecFile.Confirmed))
            Problem($"處理方式要填「{SpecFile.Keep}、{SpecFile.Change}、{SpecFile.Drop}」其中一個，還沒決定前可以寫「{SpecFile.Undecided}」");
        CheckReferences(spec, Problem);
        CheckConfirmation(spec, Problem);
        if (spec.Handling == SpecFile.Drop) return;

        foreach (var section in new[] { SpecFile.Operations, SpecFile.Rules, SpecFile.Data, SpecFile.Cases }.Where(s => !spec.Has(s))) Problem($"缺少「{section}」段落，沒有內容也要保留標題並寫「無」");
        foreach (var item in spec.ExcludedWithoutReason) Problem($"不列入的 {item} 沒有寫原因");
        CheckRules(spec, Problem);
    }

    private void CheckRules(SpecFile spec, Action<string> problem)
    {
        var asked = spec.QuestionRows.SelectMany(q => SpecFile.RuleIds(q.Text)).ToHashSet();
        var tested = spec.RulesWithCase;
        foreach (var rule in spec.RuleRows)
        {
            if (!Regex.IsMatch(rule.Id, @"^R\d+$")) { problem($"規則編號「{rule.Id}」要寫成 R1、R2…"); continue; }
            if (rule.Certainty is not (SpecFile.Certain or SpecFile.Guess or SpecFile.TryIt or SpecFile.ConfirmedByPeople))
                problem($"{rule.Id} 的把握度要填「{SpecFile.Certain}、{SpecFile.Guess}、{SpecFile.TryIt}、{SpecFile.ConfirmedByPeople}」其中一個");
            // 同仁口頭補充的規則，本來就不在程式碼裡
            if (rule.Certainty != SpecFile.ConfirmedByPeople && !SourceReference().IsMatch(rule.Source)) problem($"{rule.Id} 沒有寫來源，格式是 `檔案:行號`");
            if (rule.Certainty == SpecFile.Guess && !asked.Contains(rule.Id)) problem($"{rule.Id} 是推測，要在「{SpecFile.Questions}」列出問題");
            // 還不確定的規則寫不出預期結果，確認後再補
            if (rule.Certainty is SpecFile.Certain or SpecFile.ConfirmedByPeople && !tested.Contains(rule.Id)) problem($"{rule.Id} 沒有驗收案例");
        }
        foreach (var id in spec.RuleRows.GroupBy(r => r.Id).Where(g => g.Count() > 1)) problem($"規則編號 {id.Key} 重複");
        foreach (var id in SpecFile.RuleIds(spec.Text).Distinct().Except(spec.RuleRows.Select(r => r.Id))) problem($"提到了 {id}，但規則表裡沒有。要提到別份規格的規則，寫成「〈規格名稱〉的 {id}」");
        foreach (var (title, id) in spec.RulesElsewhere.Where(r => !_specs.Any(s => s.Title == r.Title && s.RuleRows.Any(x => x.Id == r.Rule)))) problem($"〈{title}〉沒有 {id}");
    }

    private void CheckReferences(SpecFile spec, Action<string> problem)
    {
        var actions = _scan.Forms.SelectMany(f => f.Actions.Select(a => (a.Id, Form: f.Id))).DistinctBy(a => a.Id).ToDictionary(a => a.Id, a => a.Form);
        var sql = _scan.Sql.Select(s => s.Id).ToHashSet();
        // 沒有事件的按鈕、整個檔案，不強制寫，但可以寫進「不列入」
        var others = _scan.Forms.SelectMany(f => f.Controls.Select(c => c.Name).Concat(f.ButtonsWithoutHandler).SelectMany(c => new[] { c, $"{f.Id}.{c}" })).Concat(_tree.Files).ToHashSet();

        foreach (var id in spec.OperationIds.Distinct())
        {
            if (!actions.TryGetValue(id, out var form)) problem($"操作 `{id}` 在舊程式裡找不到");
            else if (!spec.Forms.Contains(form)) problem($"操作 `{id}` 屬於 {form}，要把 {form} 加進來源畫面");
        }
        foreach (var id in spec.DataIds.Distinct().Where(id => !sql.Contains(id))) problem($"SQL `{id}` 在舊程式裡找不到");
        foreach (var id in spec.ExcludedIds.Distinct().Where(id => !sql.Contains(id) && !actions.ContainsKey(id) && !others.Contains(id) && !SourceReference().IsMatch($"`{id}`")))
            problem($"不列入的 `{id}` 在舊程式裡找不到");

        foreach (var match in SourceReference().Matches(spec.Text).DistinctBy(m => m.Value))
            if (Parse(match) is var (path, from, to) && WhyInvalid(path, from, to) is { } reason)
                problem($"來源 {match.Value} {reason}");
    }

    /// <summary>把規格裡每條規則和它指到的原始碼放在一起，方便逐條核對。</summary>
    public static IEnumerable<string> Review(SourceTree tree, ScanResult scan, SpecFile spec, string? rules = null)
    {
        const int maxLines = 40;
        var check = new SpecCheck(scan, tree, [spec]);
        var wanted = rules is null ? null : SpecFile.RuleIds(rules).ToHashSet();
        var shown = new Dictionary<string, string>();
        foreach (var rule in spec.RuleRows.Where(r => wanted?.Contains(r.Id) != false))
        {
            yield return $"{rule.Id}［{rule.Certainty}］{rule.Text}";
            foreach (Match match in SourceReference().Matches(rule.Source))
            {
                var (path, from, to) = Parse(match);
                if (check.WhyInvalid(path, from, to) is { } reason) { yield return $"  {match.Value} {reason}"; continue; }
                var file = check.Find(path)[0];
                if (!shown.TryAdd($"{file}:{from}-{to}", rule.Id)) { yield return $"  {file}:{from}{(to is null ? "" : $"-{to}")}（和 {shown[$"{file}:{from}-{to}"]} 相同，不重複顯示）"; continue; }
                yield return $"  {file}";
                var last = Math.Min(to ?? from, from + maxLines - 1);
                for (var line = from; line <= last; line++) yield return $"  {line,5}  {Secrets.MaskSource(check._lines[file][line - 1].TrimEnd('\r'))}";
                if (last < to) yield return $"  ⚠️ 只顯示前 {maxLines} 行，後面還有 {to - last} 行。範圍這麼大，通常可以指得更精準";
            }
            yield return "";
        }
    }

    private static (string Path, int From, int? To) Parse(Match match) =>
        (match.Groups[1].Value.Replace('\\', '/'), Number(match.Groups[2].Value), match.Groups[3].Success ? Number(match.Groups[3].Value) : null);

    private static int Number(string text) => int.TryParse(text, out var number) ? number : 0;

    private List<string> Find(string path)
    {
        var files = _tree.Files.Where(f => f.Equals(path, StringComparison.OrdinalIgnoreCase)).ToList();
        return files.Count > 0 ? files : _tree.Files.Where(f => f.EndsWith("/" + path, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    private string? WhyInvalid(string path, int from, int? to)
    {
        var files = Find(path);
        if (files.Count == 0) return "找不到這個檔案";
        if (files.Count > 1) return $"有 {files.Count} 個同名檔案，請寫完整路徑";
        if (_scan.Files.NotCompiled.Contains(files[0])) return "沒有加進專案檔，可能是備份檔";

        if (!_lines.TryGetValue(files[0], out var lines)) _lines[files[0]] = lines = _tree.Read(files[0])?.Text.Split('\n') ?? [];
        var last = to ?? from;
        if (from < 1 || last < from || last > lines.Length) return $"行號不對，這個檔案只有 {lines.Length} 行";
        return lines[(from - 1)..last].Any(l => l.Any(char.IsLetterOrDigit)) ? null : "指到的是空白行";
    }

    private static void CheckConfirmation(SpecFile spec, Action<string> problem)
    {
        if (spec.Status != SpecFile.Confirmed) return;
        if (!Date().IsMatch(spec.Confirmation) || !Date().Replace(spec.Confirmation, "").Any(char.IsLetter)) problem($"狀態是「{SpecFile.Confirmed}」，但沒有寫確認人和日期");
        if (spec.QuestionRows.Count(q => !q.IsAnswered) is > 0 and var open) problem($"狀態是「{SpecFile.Confirmed}」，但還有 {open} 個問題沒有回答");
        foreach (var rule in spec.RuleRows.Where(r => r.Certainty is SpecFile.Guess or SpecFile.TryIt)) problem($"狀態是「{SpecFile.Confirmed}」，但 {rule.Id} 還是{rule.Certainty}");
        foreach (var feature in spec.FeatureRows.Where(f => f.Decision is "" or SpecFile.Undecided)) problem($"狀態是「{SpecFile.Confirmed}」，但「{feature.Name}」還沒決定替代方案");
    }

    // ---- 遺漏 ----

    private void CheckForm(FormInfo form)
    {
        // 基底表單的內容會出現在繼承它的畫面，不用另外寫一份
        if (form.OpenedBy.Count == 0 && _scan.Forms.Any(f => f.BaseType == form.Name && f.Id != form.Id)) return;

        var specs = _specs.Where(s => s.Forms.Contains(form.Id)).ToList();
        var started = specs.Where(s => s.IsStarted).ToList();
        if (started.Count == 0)
        {
            _notCovered.Add($"{form.Id}{(form.Title is null ? "" : $"（{form.Title}）")}：{(specs.Count == 0 ? "還沒有規格" : $"「{specs[0].Title}」還沒開始")}");
            return;
        }
        if (started.All(s => s.Handling == SpecFile.Drop)) return;

        var missing = MissingFrom(form, started).ToList();
        // 同一個畫面還有別份規格沒開始，缺的可能會寫在那裡
        if (started.Count < specs.Count) _notCovered.AddRange(missing.Select(m => $"{form.Id}：{m}"));
        else _problems.AddRange(missing.Select(m => (started[0].Name, $"漏了 {m}")));

        // 只比對開頭幾個字，「讀取 A 檔失敗」「讀取 B 檔失敗」這種類似的訊息寫一次就夠
        var text = Squeeze(string.Concat(started.Select(s => s.Text)));
        foreach (var message in form.Actions.SelectMany(a => a.Messages).DistinctBy(Beginning))
            if (Beginning(message) is { Length: > 1 } beginning && !text.Contains(beginning, StringComparison.OrdinalIgnoreCase))
                _hints.Add((started[0].Name, $"{form.Id} 會跳出「{message}」，規格裡沒有提到"));

        static string Beginning(string message) => Placeholder().Split(message).Select(Squeeze).FirstOrDefault(p => p.Length > 1) is { } part ? part[..Math.Min(part.Length, 8)] : "";
    }

    private IEnumerable<string> MissingFrom(FormInfo form, List<SpecFile> specs)
    {
        var excluded = specs.SelectMany(s => s.ExcludedIds).ToHashSet();
        var operations = specs.SelectMany(s => s.OperationIds).Concat(excluded).ToHashSet();
        var data = specs.SelectMany(s => s.DataIds).Concat(excluded).ToHashSet();

        foreach (var action in form.Actions.Where(a => !operations.Contains(a.Id)).DistinctBy(a => a.Id))
            yield return $"操作 `{action.Id}`{(action.Text is null ? "" : $"（{action.Text}）")}";
        foreach (var id in form.Sql.Where(id => !data.Contains(id)))
            yield return $"SQL `{id}`（{form.Id} 會用到）";
        foreach (var feature in form.Features.Where(f => !specs.Any(s => s.FeatureRows.Any(r => r.Name.Contains(f)) || s.ExcludedRows.Any(r => r.Contains(f)))))
            yield return $"{form.Id} 的桌面專屬功能「{feature}」";
    }

    private void CheckSqlWithoutForm()
    {
        var written = _specs.Where(s => s.IsStarted).SelectMany(s => s.DataIds.Concat(s.ExcludedIds)).ToHashSet();
        _notCovered.AddRange(_scan.Sql.Where(s => s.UsedBy.Count == 0 && !written.Contains(s.Id)).Select(s => $"SQL `{s.Id}`：{(_scan.Startup.FirstOrDefault(l => l.Id == s.Id) is { } start ? $"程式啟動時會執行（{start.Via}）" : "沒有連到任何畫面，要確認是不是還在用")}"));
    }

    private static string Squeeze(string text) => string.Concat(text.Where(char.IsLetterOrDigit));
}
