using System.Diagnostics;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using LegacyScan;

Console.OutputEncoding = new UTF8Encoding(false);
return Commands.Run(args);

internal static partial class Commands
{
    private const int Ok = 0, CannotRun = 1, HasProblems = 2;

    private const string Usage = """
        用法：
          legacy-scan <舊專案資料夾> [-o <輸出資料夾>]     掃描，列出畫面、操作、SQL 和桌面專屬功能
          legacy-scan show <檔案> [起始行-結束行]          顯示原始碼：Big5 轉成 UTF-8、附行號、遮掉密碼
          legacy-scan check <舊專案資料夾> <規格資料夾>    檢查規格有沒有遺漏，並更新規格資料夾的「總覽.md」
          legacy-scan review <舊專案資料夾> <規格檔案> [R1,R5～R8]  把每條規則和它的來源程式碼放在一起，方便核對

        只會讀取舊專案，不會修改。沒有指定輸出資料夾時，會放在舊專案旁邊。
        check 發現要修正的地方時，結束代碼是 2。
        """;

    public static int Run(string[] args) => args switch
    {
        ["-h" or "--help"] => Print(Usage),
        ["show", var file] => Show(file, null),
        ["show", var file, var range] => Show(file, range),
        ["check", var source, var specs] => Check(source, specs),
        ["review", var source, var spec] => Review(source, spec, null),
        ["review", var source, var spec, var rules] => Review(source, spec, rules),
        [var source] when !source.StartsWith('-') && source is not ("show" or "check" or "review") => Scan(source, null),
        [var source, "-o" or "--output", var output] when !source.StartsWith('-') => Scan(source, output),
        _ => Fail(Usage),
    };

    private static int Scan(string sourceFolder, string? outputFolder)
    {
        var source = FullPath(sourceFolder);
        if (!Directory.Exists(source)) return Fail($"找不到資料夾：{source}");
        var output = FullPath(outputFolder ?? Path.Combine(Path.GetDirectoryName(source) ?? Environment.CurrentDirectory, Path.GetFileName(source) + "-scan"));
        if (IsInside(output, source)) return Fail("輸出資料夾不能放在舊專案裡面，請用 -o 指定其他位置。");

        var watch = Stopwatch.StartNew();
        var scan = Scanner.Scan(source);
        if (scan.Files.Scanned == 0) return Fail("這個資料夾裡找不到有被編譯的 .cs 或 .vb 檔案。");

        try
        {
            Output.Write(scan, output, Today);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Fail($"無法寫入 {output}：{e.Message}");
        }

        Print($"掃描完成（{watch.Elapsed.TotalSeconds:0.0} 秒）：{scan.Forms.Count} 個畫面、{scan.Sql.Count} 段 SQL、{scan.Files.Scanned} 個程式檔");
        if (scan.Secrets.Count > 0) Print($"⚠️ 有 {scan.Secrets.Count} 處疑似寫死的密碼，請先看報告");
        return Print($"先看這份：{Path.Combine(output, "report.md")}");
    }

    private static int Show(string file, string? range)
    {
        byte[] bytes;
        try { bytes = File.ReadAllBytes(file); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Fail($"無法讀取 {file}：{e.Message}"); }

        var (text, encoding) = SourceTree.Decode(bytes);
        var lines = text.Split('\n');
        var (from, to) = (1, lines.Length);
        if (range is not null)
        {
            var match = Regex.Match(range, @"^(\d{1,8})(?:-(\d{1,8}))?$");
            if (!match.Success) return Fail("行號要寫成 12 或 12-80");
            from = int.Parse(match.Groups[1].Value);
            to = match.Groups[2].Success ? int.Parse(match.Groups[2].Value) : from;
            if (from < 1 || from > lines.Length || to < from) return Fail($"行號不對，這個檔案有 {lines.Length} 行");
            to = Math.Min(to, lines.Length);
        }
        if (encoding == FileEncoding.Uncertain) Print("⚠️ 無法確定這個檔案的編碼，中文可能是亂碼");
        // 設計檔大多是座標和大小，看規則時用不到。指定行號時就完整顯示
        var hidesLayout = range is null && file.Contains(".designer.", StringComparison.OrdinalIgnoreCase);
        var hidden = 0;
        for (var i = from; i <= to; i++)
        {
            if (hidesLayout && Layout().IsMatch(lines[i - 1])) { hidden++; continue; }
            Print($"{i,5}  {Secrets.MaskSource(lines[i - 1].TrimEnd('\r'))}");
        }
        return hidden == 0 ? Ok : Print($"（略過 {hidden} 行排版設定，加上行號範圍可以看全部）");
    }

    [GeneratedRegex(@"\.(Location|Size|ClientSize|MinimumSize|MaximumSize|AutoSize\w*|AutoScale\w+|Font|TabIndex|TabStop|Margin|Padding|Anchor|Dock|ImeMode|UseVisualStyleBackColor|FlatStyle|TextAlign|ImageAlign|ImageIndex|SplitterDistance|ColumnHeadersHeight\w*|RowTemplate\.Height|Name)\s*=|(SuspendLayout|ResumeLayout|PerformLayout|BeginInit|EndInit|Controls\.Add)\(|^\s*(//.*|'.*|)\r?$|^\s*(Me\.|this\.)?\w+ = [Nn]ew [\w.:]*(Label|Panel|Button|TextBox|GroupBox|ToolStrip\w*|MenuStrip|PictureBox|TabPage|TabControl|Column)\(\);?\r?$|^\s*(AutoScale\w+|ClientSize|Margin|Name|Font) = ", RegexOptions.IgnoreCase)]
    private static partial Regex Layout();

    private static int Review(string sourceFolder, string specFile, string? rules)
    {
        var source = FullPath(sourceFolder);
        if (!Directory.Exists(source)) return Fail($"找不到資料夾：{source}");
        if (!File.Exists(specFile)) return Fail($"找不到規格：{specFile}");
        foreach (var line in SpecCheck.Review(new SourceTree(source), Scanner.Scan(source), new SpecFile(Path.GetFileName(specFile), File.ReadAllText(specFile)), rules)) Print(line);
        return Ok;
    }

    private static int Check(string sourceFolder, string specFolder)
    {
        var (source, folder) = (FullPath(sourceFolder), FullPath(specFolder));
        if (!Directory.Exists(source)) return Fail($"找不到資料夾：{source}");
        if (!Directory.Exists(folder)) return Fail($"找不到規格資料夾：{folder}");
        if (IsInside(folder, source)) return Fail("規格資料夾不能放在舊專案裡面。");

        var overview = Path.Combine(folder, SpecOverview.FileName);
        if (File.Exists(overview) && File.ReadLines(overview).FirstOrDefault() != SpecOverview.Marker) return Fail($"{overview} 不是這個工具產生的，請先改名再檢查。");

        var scan = Scanner.Scan(source);
        if (scan.Files.Scanned == 0) return Fail("這個資料夾裡找不到有被編譯的 .cs 或 .vb 檔案。");

        SpecCheckResult result;
        try
        {
            var specs = Directory.EnumerateFiles(folder, "*.md").Where(f => Path.GetFileName(f) != SpecOverview.FileName).Order(StringComparer.Ordinal)
                .Select(f => new SpecFile(Path.GetFileName(f), File.ReadAllText(f))).ToList();
            result = SpecCheck.Run(scan, new SourceTree(source), specs);
            File.WriteAllText(overview, SpecOverview.Write(result, scan.Source, Today));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Fail($"無法讀寫 {folder}：{e.Message}");
        }

        PrintSome("❌ 要修正", result.Problems.Select(p => $"{p.Spec}：{p.Text}").ToList());
        PrintSome("提醒（不一定有錯）", result.Hints.Select(h => $"{h.Spec}：{h.Text}").ToList());
        PrintSome("還沒整理", result.NotCovered);
        Print(result switch
        {
            { Specs.Count: 0 } => "這個資料夾裡還沒有規格",
            { Problems.Count: 0 } => $"✅ {result.Specs.Count} 份規格沒有要修正的地方",
            _ => $"共有 {result.Problems.Count} 個地方要修正",
        });
        Print($"總覽：{overview}");
        return result.Problems.Count == 0 ? Ok : HasProblems;
    }

    private static void PrintSome(string title, IReadOnlyList<string> items)
    {
        const int max = 40;
        if (items.Count == 0) return;
        Print($"{title}（{items.Count}）");
        foreach (var item in items.Take(max)) Print($"  - {item}");
        if (items.Count > max) Print($"  …還有 {items.Count - max} 個，完整清單在總覽");
        Print("");
    }

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);

    private static string FullPath(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    private static bool IsInside(string path, string folder) =>
        (path + Path.DirectorySeparatorChar).StartsWith(Path.TrimEndingDirectorySeparator(folder) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    private static int Print(string text) { Console.WriteLine(text); return Ok; }

    private static int Fail(string text) { Console.Error.WriteLine(text); return CannotRun; }
}

internal static class Output
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        // 讓中文保持可讀，不轉成 \uXXXX
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static void Write(ScanResult scan, string folder, DateOnly today)
    {
        var forms = Path.Combine(folder, "forms");
        Directory.CreateDirectory(forms);

        // 清掉上次產生、這次已經不存在的畫面；沒有標記的檔案是別人放的，不動
        foreach (var old in Directory.EnumerateFiles(forms, "*.md"))
            if (File.ReadLines(old).FirstOrDefault() == ReportWriter.Marker) File.Delete(old);

        File.WriteAllText(Path.Combine(folder, "scan.json"), JsonSerializer.Serialize(scan, Json));
        File.WriteAllText(Path.Combine(folder, "report.md"), ReportWriter.Overview(scan, today));
        foreach (var form in scan.Forms) File.WriteAllText(Path.Combine(forms, ReportWriter.FileName(form)), ReportWriter.Form(scan, form));
    }
}
