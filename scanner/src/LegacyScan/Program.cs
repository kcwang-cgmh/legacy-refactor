using System.Diagnostics;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using LegacyScan;

Console.OutputEncoding = Encoding.UTF8;

const string usage = """
    用法：legacy-scan <舊專案資料夾> [-o <輸出資料夾>]

    掃描 WinForms 專案（C# 與 VB.NET），列出畫面、操作、SQL 和桌面專屬功能。
    只會讀取舊專案，不會修改。沒有指定輸出資料夾時，會放在舊專案旁邊。
    """;

if (args is ["-h" or "--help"]) { Console.WriteLine(usage); return 0; }

string source;
string? output = null;
switch (args)
{
    case [var only] when !only.StartsWith('-'): source = only; break;
    case [var first, "-o" or "--output", var folder] when !first.StartsWith('-'): (source, output) = (first, folder); break;
    default: Console.Error.WriteLine(usage); return 1;
}

source = Path.TrimEndingDirectorySeparator(Path.GetFullPath(source));
if (!Directory.Exists(source)) { Console.Error.WriteLine($"找不到資料夾：{source}"); return 1; }

output = Path.GetFullPath(output ?? Path.Combine(Path.GetDirectoryName(source) ?? Environment.CurrentDirectory, Path.GetFileName(source) + "-scan"));
if ((output + Path.DirectorySeparatorChar).StartsWith(source + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
{
    Console.Error.WriteLine("輸出資料夾不能放在舊專案裡面，請用 -o 指定其他位置。");
    return 1;
}

var watch = Stopwatch.StartNew();
var scan = Scanner.Scan(source);
if (scan.Files.Scanned == 0) { Console.Error.WriteLine("這個資料夾裡找不到有被編譯的 .cs 或 .vb 檔案。"); return 1; }

try
{
    Output.Write(scan, output, DateOnly.FromDateTime(DateTime.Today));
}
catch (Exception e) when (e is IOException or UnauthorizedAccessException)
{
    Console.Error.WriteLine($"無法寫入 {output}：{e.Message}");
    return 1;
}

Console.WriteLine($"掃描完成（{watch.Elapsed.TotalSeconds:0.0} 秒）：{scan.Forms.Count} 個畫面、{scan.Sql.Count} 段 SQL、{scan.Files.Scanned} 個程式檔");
if (scan.Secrets.Count > 0) Console.WriteLine($"⚠️ 有 {scan.Secrets.Count} 處疑似寫死的密碼，請先看報告");
Console.WriteLine($"先看這份：{Path.Combine(output, "report.md")}");
return 0;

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
