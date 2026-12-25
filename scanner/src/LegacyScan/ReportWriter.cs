using System.Text;

namespace LegacyScan;

/// <summary>把掃描結果寫成給人看的 Markdown：一份總覽，加上每個畫面一份。</summary>
internal static class ReportWriter
{
    public const string Marker = "<!-- 由 legacy-scan 產生，重新掃描時會覆蓋 -->";

    public static string Overview(ScanResult scan, DateOnly today)
    {
        var md = new Markdown();
        md.Line(Marker);
        md.Title(1, $"掃描結果：{scan.Source}");
        md.Line($"> 掃描日期：{today:yyyy-MM-dd}  \n> ⚠️ 內容包含 SQL 和資料表名稱，請視同原始碼，不要放到公開的地方。");

        var forms = scan.Forms.Where(f => f.Kind == "Form").ToList();
        var userActions = scan.Forms.Sum(f => f.Actions.Count(a => a.IsUserAction && a.InheritedFrom is null));
        var procedures = scan.Sql.SelectMany(s => s.Procedures).Distinct().Count();

        md.Title(2, "一眼看完");
        md.Table(["項目", "數量"],
        [
            ["畫面", $"{forms.Count} 個表單、{scan.Forms.Count - forms.Count} 個使用者控制項"],
            ["使用者操作", $"{userActions} 個"],
            ["SQL", $"{scan.Sql.Count} 段，其中 {scan.Sql.Count(NeedsReview)} 段要人工看"],
            ["資料表", $"{scan.Tables.Count} 個"],
            ["Stored Procedure", $"{procedures} 個"],
            ["桌面專屬功能", $"{scan.Features.Where(f => f.Category != Catalog.Database).Select(f => f.Category).Distinct().Count()} 類"],
            ["掃描的程式檔", $"{scan.Files.Scanned} 個，其中 {scan.Files.Big5} 個是 Big5"],
        ]);

        Problems(md, scan);
        Projects(md, scan, today);
        Forms(md, scan);
        Features(md, scan);
        Grids(md, scan);
        Tables(md, scan);
        SqlToReview(md, scan);

        md.Title(2, "這份報告看不到的事");
        md.List(
        [
            "寫在資料庫裡的邏輯（Stored Procedure、Trigger）要另外匯出來看。",
            "執行時才組出來的 SQL，只能列出看得到的片段，用 `{…}` 標示未知的部分。",
            "用文字名稱動態載入的畫面或類別（例如從資料庫讀選單），追不到呼叫關係。",
            "密碼只能找出常見寫法，沒列出來不代表沒有。",
        ], 10);
        if (scan.Files.NotCompiled.Count > 0) { md.Line($"**略過的程式檔**（{scan.Files.NotCompiled.Count}）：沒有加進任何專案檔，通常是備份或舊檔。"); md.List(Code(scan.Files.NotCompiled), 60); }
        if (scan.Files.SqlScripts.Count > 0) { md.Line($"**SQL 檔案**（{scan.Files.SqlScripts.Count}）：沒有分析內容。"); md.List(Code(scan.Files.SqlScripts), 60); }
        return md.ToString();
    }

    private static bool NeedsReview(SqlEntry s) => s.IsDynamic || s.IsConditional;

    private static void Problems(Markdown md, ScanResult scan)
    {
        var files = scan.Files;
        var sections = new List<(string Title, IReadOnlyList<string> Items)>
        {
            ("疑似寫死的密碼，交給 AI 之前要先清掉", scan.Secrets.Select(s => $"`{s.File}:{s.Line}` {s.Detail}").ToList()),
            ("可能含有真實資料的檔案", Code(files.PossibleData)),
            ("讀不出來的檔案，這些內容不在報告裡", Code(files.Unreadable)),
            ("語法有錯的檔案，結果可能不完整", Code(files.SyntaxErrors)),
            ("編碼無法確定的檔案，中文可能是亂碼", Code(files.UncertainEncoding)),
            ("看不懂的專案檔，已改成掃描整個資料夾", Code(files.BrokenProjects)),
        };
        if (sections.All(s => s.Items.Count == 0)) return;

        md.Title(2, "⚠️ 先處理這些");
        foreach (var (title, items) in sections.Where(s => s.Items.Count > 0))
        {
            md.Line($"**{title}**（{items.Count}）");
            md.List(items, 30);
        }
    }

    private static void Projects(Markdown md, ScanResult scan, DateOnly today)
    {
        md.Title(2, "專案與元件");
        md.Table(["專案", "語言", "框架", "支援狀況"],
            scan.Projects.Select(p => new[] { p.Name, p.Language, p.TargetFramework ?? "", FrameworkSupport.Describe(p.TargetFramework, today) }));

        var parts = scan.Projects.SelectMany(p => p.References.Concat(p.ComReferences.Select(c => c + "（COM）"))).Distinct().Order(StringComparer.OrdinalIgnoreCase).ToList();
        if (parts.Count > 0) { md.Line("第三方元件："); md.List(Code(parts), 60); }

        var databases = scan.Features.Where(f => f.Category == Catalog.Database).GroupBy(f => f.Detail).Select(g => $"{g.Key}（{g.Count()} 處）").ToList();
        if (databases.Count > 0) md.Line("資料庫連線：" + string.Join("、", databases));
    }

    private static void Forms(Markdown md, ScanResult scan)
    {
        md.Title(2, "畫面");
        md.Table(["畫面", "標題", "操作", "SQL", "寫入的資料表", "桌面專屬功能"], scan.Forms.Select(f => new[]
        {
            $"[{f.Id}](forms/{FileName(f)}){(f.IsInferred ? " ❓" : "")}",
            f.Title ?? "",
            f.Actions.Count(a => a.IsUserAction).ToString(),
            f.Sql.Count.ToString(),
            string.Join("、", scan.Tables.Where(t => t.WrittenBy.Contains(f.Id)).Select(t => t.Name)),
            string.Join("、", f.Features),
        }));
        if (scan.Forms.Any(f => f.IsInferred)) md.Line("❓ 基底類別不在這份程式碼裡，是推測的，請確認。");

        var orphans = scan.Forms.Where(f => f.Kind == "Form" && f.OpenedBy.Count == 0 && !scan.Forms.Any(o => o.BaseType == f.Name)).Select(f => f.Id).ToList();
        if (orphans.Count > 0)
        {
            md.Line("**找不到從哪裡開啟的表單**：可能沒在用了，也可能是動態載入，請確認。");
            md.List(Code(orphans), 60);
        }
    }

    private static void Features(Markdown md, ScanResult scan)
    {
        var features = scan.Features.Where(f => f.Category != Catalog.Database).GroupBy(f => f.Category).ToList();
        if (features.Count == 0 && scan.Files.Reports.Count == 0) return;

        md.Title(2, "桌面專屬功能");
        md.Line("這些功能網頁不能直接照搬，要先決定怎麼處理。");
        md.Table(["功能", "內容", "用到的畫面", "網頁的替代方向"], features.Select(g => (Feature: g, Forms: scan.Forms.Where(f => f.Features.Contains(g.Key)).Select(f => f.Id).ToList()))
            .OrderByDescending(x => x.Forms.Count).Select(x => new[]
            {
                x.Feature.Key,
                Some(x.Feature.Select(f => f.Detail), 5),
                x.Forms.Count > 0 ? Some(x.Forms, 5) : $"（{Some(x.Feature.Select(f => f.Owner ?? f.File), 3)}）",
                Catalog.AdviceFor(x.Feature.Key),
            }));
        if (scan.Files.Reports.Count > 0) { md.Line($"**報表檔**（{scan.Files.Reports.Count}）"); md.List(Code(scan.Files.Reports), 60); }
    }

    private static void Grids(Markdown md, ScanResult scan)
    {
        var grids = scan.Forms.SelectMany(f => f.Grids.Select(g => (Form: f, Grid: g))).ToList();
        if (grids.Count == 0) return;

        md.Title(2, "表格");
        md.Line($"共 {grids.Count} 個。這裡用來判斷前端需要哪種表格元件。");
        md.Table(["能不能在格子裡編輯", "數量", "畫面"],
            grids.GroupBy(g => g.Grid.Editing).OrderByDescending(g => g.Count()).Select(g => new[] { g.Key, g.Count().ToString(), Some(g.Select(x => x.Form.Id), 8) }));
        if (grids.Any(g => g.Grid.Editing == GridEditing.NotLocked)) md.Line("「沒設唯讀」的表格預設可以編輯，但也可能只是忘了關，要實際操作確認。");
        var special = grids.Where(g => g.Grid.FrozenColumns > 0 || g.Grid.VirtualMode).ToList();
        if (special.Count > 0) md.List(special.Select(g => $"`{g.Form.Id}.{g.Grid.Name}`：{(g.Grid.FrozenColumns > 0 ? $"凍結 {g.Grid.FrozenColumns} 欄 " : "")}{(g.Grid.VirtualMode ? "虛擬捲動" : "")}").ToList(), 30);
    }

    private static void Tables(Markdown md, ScanResult scan)
    {
        if (scan.Tables.Count == 0) return;
        md.Title(2, "資料表");
        md.Line("⚠️ 表示有好幾個畫面會寫入，切換新舊系統時要一起考慮。");
        md.Table(["資料表", "讀取", "寫入"], scan.Tables.Select(t => new[]
        {
            (t.WrittenBy.Count > 1 ? "⚠️ " : "") + t.Name, Some(t.ReadBy, 6), Some(t.WrittenBy, 6),
        }));
    }

    private static void SqlToReview(Markdown md, ScanResult scan)
    {
        var review = scan.Sql.Where(NeedsReview).ToList();
        var unused = scan.Sql.Where(s => s.UsedBy.Count == 0).ToList();
        var unresolved = scan.Forms.SelectMany(f => f.Actions.Where(a => a.Unresolved.Count > 0).Select(a => $"`{a.Id}` 呼叫了 {string.Join("、", a.Unresolved)}")).Distinct().ToList();
        if (review.Count + unused.Count + unresolved.Count == 0) return;

        md.Title(2, "要人工看的 SQL");
        if (review.Count > 0)
        {
            md.Line($"**內容不固定**（{review.Count}）：條件或表名在執行時才決定。");
            md.List(review.Select(s => $"`{s.File}:{s.Line}` {s.Owner}").ToList(), 60);
        }
        if (unused.Count > 0)
        {
            md.Line($"**沒有連到任何畫面**（{unused.Count}）：可能沒在用，也可能是追不到呼叫關係。");
            md.List(unused.Select(s => $"`{s.File}:{s.Line}` {s.Owner}").ToList(), 60);
        }
        if (unresolved.Count > 0)
        {
            md.Line($"**無法確定呼叫對象**（{unresolved.Count}）：這些操作可能還會執行其他 SQL。");
            md.List(unresolved, 60);
        }
    }

    // ---- 單一畫面 ----

    public static string Form(ScanResult scan, FormInfo form)
    {
        var md = new Markdown();
        md.Line(Marker);
        md.Title(1, form.Title is null ? form.Id : $"{form.Id}：{form.Title}");
        md.List(
        [
            $"來源：`{form.File}:{form.Line}`",
            $"繼承自：{form.BaseType}{(form.IsInferred ? "（推測是畫面，請確認）" : "")}",
            $"從哪裡開啟：{(form.OpenedBy.Count == 0 ? "找不到" : string.Join("、", form.OpenedBy))}",
            $"會開啟：{(form.Opens.Count == 0 ? "無" : string.Join("、", form.Opens))}",
            $"桌面專屬功能：{(form.Features.Count == 0 ? "無" : string.Join("、", form.Features))}",
        ], 10);

        // 依照操作的順序編號，沒有連到操作的（例如建構子裡的）排最後
        var ordered = form.Actions.OrderByDescending(a => a.IsUserAction).SelectMany(a => a.Sql.Select(l => l.Id)).Concat(form.Sql).Distinct().ToList();
        var numbers = ordered.Select((id, i) => (id, i)).ToDictionary(x => x.id, x => $"S{x.i + 1}");
        Actions(md, "使用者操作", form.Actions.Where(a => a.IsUserAction), numbers);
        Actions(md, "其他事件", form.Actions.Where(a => !a.IsUserAction), numbers);
        if (form.ButtonsWithoutHandler.Count > 0) { md.Line("沒有找到處理方法的按鈕："); md.List(Code(form.ButtonsWithoutHandler), 30); }

        if (form.Grids.Count > 0)
        {
            md.Title(2, "表格");
            md.Table(["名稱", "能不能編輯", "依據", "欄位"], form.Grids.Select(g => new[] { g.Name, g.Editing, string.Join("、", g.Evidence), string.Join("、", g.Columns) }));
        }

        var fields = form.Controls.Where(c => !Catalog.ButtonTypes.Contains(c.Type) && !Catalog.GridTypes.Contains(c.Type) && !c.Type.EndsWith("Column", StringComparison.Ordinal)).GroupBy(c => c.Type).OrderByDescending(g => g.Count()).ToList();
        if (fields.Count > 0)
        {
            md.Title(2, "其他控制項");
            md.Table(["類型", "數量", "名稱"], fields.Select(g => new[] { g.Key, g.Count().ToString(), Some(g.Select(c => Label(c.Name, c.Text)), 12) }));
        }

        if (form.Sql.Count > 0)
        {
            md.Title(2, "SQL");
            foreach (var sql in ordered.Select(id => scan.Sql.First(s => s.Id == id)))
            {
                var notes = new List<string> { $"`{sql.File}:{sql.Line}`", sql.Owner };
                if (sql.IsDynamic) notes.Add("⚠️ 有執行時才決定的內容");
                if (sql.IsConditional) notes.Add("⚠️ 部分片段不一定會接上");
                md.Title(3, $"{numbers[sql.Id]}　{sql.Verb}");
                md.Line(string.Join("　", notes));
                var paths = form.Actions.SelectMany(a => a.Sql.Where(l => l.Id == sql.Id).Select(l => $"{Label(a.Control, a.Text)}：{l.Via}")).Distinct().ToList();
                md.List(paths, 5);
                md.CodeBlock("sql", sql.Text);
            }
        }
        return md.ToString();
    }

    private static void Actions(Markdown md, string title, IEnumerable<ActionInfo> source, Dictionary<string, string> numbers)
    {
        var actions = source.ToList();
        if (actions.Count == 0) return;
        md.Title(2, title);
        md.Table(["操作", "事件", "處理的方法", "SQL", "會開啟", "桌面專屬功能"], actions.Select(a => new[]
        {
            Label(a.Control, a.Text),
            a.Event,
            (a.HandlerFound ? $"{a.Handler} `{a.File}:{a.Line}`" : $"{a.Handler}（不在這份程式碼裡）") + (a.InheritedFrom is null ? "" : $"，繼承自 {a.InheritedFrom}"),
            string.Join("、", a.Sql.Select(s => numbers[s.Id]).Distinct()) + (a.Unresolved.Count == 0 ? "" : $" ❓可能還有：{string.Join("、", a.Unresolved)}"),
            string.Join("、", a.Opens),
            string.Join("、", a.Features),
        }));

        var messages = actions.Where(a => a.Messages.Count > 0).ToList();
        if (messages.Count == 0) return;
        md.Line("會跳出的訊息，常常就是檢查規則：");
        md.List(messages.SelectMany(a => a.Messages.Select(m => $"{Label(a.Control, a.Text)}：「{m}」")).ToList(), 60);
    }

    // ---- 共用 ----

    public static string FileName(FormInfo form) => string.Concat(form.Id.Select(c => char.IsLetterOrDigit(c) || c is '.' or '_' ? c : '-')) + ".md";

    /// <summary>顯示成「儲存（btnSave）」。執行時才知道的文字沒有幫助，只顯示名稱。</summary>
    private static string Label(string name, string? text) => text is null || text.StartsWith('{') ? name : $"{text}（{name}）";

    private static List<string> Code(IEnumerable<string> items) => items.Select(i => $"`{i}`").ToList();

    private static string Some(IEnumerable<string> items, int max)
    {
        var all = items.Distinct().ToList();
        return string.Join("、", all.Take(max)) + (all.Count > max ? $" 等 {all.Count} 個" : "");
    }

    private sealed class Markdown
    {
        private readonly StringBuilder _text = new();

        public void Title(int level, string text) => _text.Append('#', level).Append(' ').Append(OneLine(text)).Append("\n\n");

        public void Line(string text) => _text.Append(text).Append("\n\n");

        public void List(IReadOnlyList<string> items, int max)
        {
            if (items.Count == 0) return;
            foreach (var item in items.Take(max)) _text.Append("- ").Append(OneLine(item)).Append('\n');
            if (items.Count > max) _text.Append($"- …還有 {items.Count - max} 個，完整清單在 scan.json\n");
            _text.Append('\n');
        }

        public void Table(string[] header, IEnumerable<string[]> rows)
        {
            Row(header);
            Row(header.Select(_ => "---"));
            foreach (var row in rows) Row(row.Select(Cell));
            _text.Append('\n');
        }

        public void CodeBlock(string language, string text)
        {
            // 內容本身有 ``` 時，外框要更長
            var fence = text.Contains("```") ? "``````" : "```";
            _text.Append($"{fence}{language}\n{text}\n{fence}\n\n");
        }

        private void Row(IEnumerable<string> cells) => _text.Append("| ").AppendJoin(" | ", cells).Append(" |\n");

        // 控制項文字來自舊程式，可能含有會弄壞表格的符號
        private static string Cell(string text) => OneLine(text).Replace("|", "\\|").Replace("<", "&lt;");

        private static string OneLine(string text) => string.Join(' ', text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries));

        public override string ToString() => _text.ToString();
    }
}
