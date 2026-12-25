using System.Text;

namespace LegacyScan.Tests;

public class SpecCheckTests
{
    // 一個畫面、一個按鈕、一段 SQL、一個桌面專屬功能，規格剛好寫齊
    private const string Form = """
        using System.Windows.Forms;
        public class RunForm : Form
        {
            private Button btnRun;
            public RunForm() { this.btnRun.Click += new System.EventHandler(this.btnRun_Click); }
            private void btnRun_Click(object sender, System.EventArgs e)
            {
                if (total <= 0) { MessageBox.Show("金額必須大於 0"); return; }
                Run("INSERT INTO ORDERS (ID) VALUES (1)");
                new PrintDocument().Print();
            }

        }
        """;

    private const string Spec = """
        # 訂單

        - 狀態：待確認
        - 確認：
        - 處理方式：照舊
        - 來源畫面：RunForm

        ## 請先確認

        - [ ] R2：一次只新增一筆，對嗎？

        ## 操作

        | 操作 | 會發生什麼 | 規則 | 對照 |
        | --- | --- | --- | --- |
        | 執行 | 新增並列印 | R1、R2 | `RunForm.btnRun.Click` |

        ## 規則

        | 編號 | 規則 | 來源 | 把握度 |
        | --- | --- | --- | --- |
        | R1 | 金額必須大於 0，否則顯示「金額必須大於 0」 | `RunForm.cs:8` | 程式碼明確 |
        | R2 | 一次新增一筆 | `RunForm.cs:9` | ⚠️ 推測 |

        ## 資料

        | 動作 | 資料表或 Stored Procedure | 說明 | 對照 |
        | --- | --- | --- | --- |
        | 新增 | ORDERS | 訂單 | `RunForm.btnRun_Click#1` |

        ## 桌面專屬功能

        | 功能 | 現在怎麼做 | 建議替代方案 | 決定 |
        | --- | --- | --- | --- |
        | 列印 | 印表機 | PDF | 待決定 |

        ## 驗收案例

        | 規則 | 操作 | 預期結果 |
        | --- | --- | --- |
        | R1 | 金額填 0 | 不儲存 |
        | R2 | 按執行 | 多一筆 |

        ## 不列入

        | 項目 | 原因 |
        | --- | --- |
        """;

    private static SpecCheckResult Check(string source, params string[] specs)
    {
        using var project = new TempProject().File("RunForm.cs", source);
        return SpecCheck.Run(Scanner.Scan(project.Folder), new SourceTree(project.Folder), specs.Select((s, i) => new SpecFile($"{i + 1}.md", s)).ToList());
    }

    private static List<string> Problems(string find, string replace)
    {
        Assert.Contains(find, Spec);
        return Check(Form, Spec.Replace(find, replace)).Problems.Select(p => p.Text).ToList();
    }

    [Fact]
    public void 寫齊的規格沒有問題()
    {
        var result = Check(Form, Spec);

        Assert.Empty(result.Problems);
        Assert.Empty(result.NotCovered);
        Assert.Empty(result.Hints);
    }

    [Theory]
    [InlineData("`RunForm.btnRun.Click`", "", "漏了 操作 `RunForm.btnRun.Click`")]
    [InlineData("`RunForm.btnRun_Click#1`", "", "漏了 SQL `RunForm.btnRun_Click#1`")]
    [InlineData("| 列印 | 印表機 | PDF | 待決定 |", "", "漏了 RunForm 的桌面專屬功能「列印」")]
    [InlineData("`RunForm.btnRun.Click`", "`RunForm.btnGo.Click`", "操作 `RunForm.btnGo.Click` 在舊程式裡找不到")]
    [InlineData("`RunForm.btnRun_Click#1`", "`RunForm.btnRun_Click#9`", "SQL `RunForm.btnRun_Click#9` 在舊程式裡找不到")]
    [InlineData("來源畫面：RunForm", "來源畫面：OtherForm", "來源畫面 `OtherForm` 在舊程式裡找不到")]
    [InlineData("狀態：待確認", "狀態：完成", "狀態要填")]
    [InlineData("處理方式：照舊", "處理方式：", "處理方式要填")]
    [InlineData("`RunForm.cs:8`", "看程式", "R1 沒有寫來源")]
    [InlineData("`RunForm.cs:8`", "`RunForm.cs:800`", "行號不對")]
    [InlineData("`RunForm.cs:8`", "`RunForm.cs:12`", "指到的是空白行")]
    [InlineData("`RunForm.cs:8`", "`Other.cs:8`", "找不到這個檔案")]
    [InlineData("程式碼明確", "應該是", "R1 的把握度要填")]
    [InlineData("R2：一次只新增一筆", "一次只新增一筆", "R2 是推測，要在「請先確認」列出問題")]
    [InlineData("| R1 | 金額填 0 | 不儲存 |", "", "R1 沒有驗收案例")]
    [InlineData("| R1、R2 |", "| R1、R7 |", "提到了 R7，但規則表裡沒有")]
    [InlineData("## 驗收案例", "## 測試", "缺少「驗收案例」段落")]
    public void 找出遺漏和對不到的內容(string find, string replace, string expected)
    {
        Assert.Contains(Problems(find, replace), p => p.Contains(expected));
    }

    [Fact]
    public void 不列入的項目算處理過但一定要有原因()
    {
        const string end = "| 項目 | 原因 |\n| --- | --- |";
        var spec = Spec.ReplaceLineEndings("\n").Replace("`RunForm.btnRun.Click`", "");

        Assert.Empty(Check(Form, spec.Replace(end, end + "\n| `RunForm.btnRun.Click` | 沒有人用 |")).Problems);
        Assert.Contains("沒有寫原因", Assert.Single(Check(Form, spec.Replace(end, end + "\n| `RunForm.btnRun.Click` | |")).Problems).Text);
    }

    [Fact]
    public void 已確認的規格不能還有沒解決的事()
    {
        var problems = Problems("狀態：待確認", "狀態：已確認");

        Assert.Contains(problems, p => p.Contains("沒有寫確認人和日期"));
        Assert.Contains(problems, p => p.Contains("還有 1 個問題沒有回答"));
        Assert.Contains(problems, p => p.Contains("R2 還是推測"));
        Assert.Contains(problems, p => p.Contains("「列印」還沒決定"));

        var confirmed = Spec.Replace("狀態：待確認", "狀態：已確認").Replace("確認：\n", "確認：王小明 2026-12-25\n").Replace("- [ ]", "- [x]").Replace("⚠️ 推測", "同仁確認").Replace("待決定", "改用 PDF");
        Assert.Empty(Check(Form, confirmed).Problems);
    }

    [Fact]
    public void 還沒開始的功能算進度不算錯誤()
    {
        Assert.Contains("還沒有規格", Assert.Single(Check(Form).NotCovered));

        var stub = Check(Form, "# 訂單\n\n- 狀態：未開始\n- 來源畫面：RunForm\n");
        Assert.Empty(stub.Problems);
        Assert.Contains("「訂單」還沒開始", Assert.Single(stub.NotCovered));

        // 同一個畫面拆成兩份，另一份還沒寫，缺的可能在那裡
        var half = Check(Form, Spec.Replace("`RunForm.btnRun.Click`", ""), "# 其他\n\n- 狀態：未開始\n- 來源畫面：RunForm\n");
        Assert.Empty(half.Problems);
        Assert.Single(half.NotCovered);
    }

    [Fact]
    public void 決定不做的功能不用寫規則()
    {
        Assert.Empty(Check(Form, "# 訂單\n\n- 狀態：草稿\n- 確認：\n- 處理方式：不做\n- 來源畫面：RunForm\n").Problems);
    }

    [Fact]
    public void 待實測的規則不用問同仁也不用先寫案例()
    {
        var spec = Spec.Replace("⚠️ 推測", "待實測").Replace("- [ ] R2：一次只新增一筆，對嗎？", "").Replace("| R2 | 按執行 | 多一筆 |", "");

        Assert.Empty(Check(Form, spec).Problems);
        Assert.Contains(Check(Form, spec.Replace("狀態：待確認", "狀態：已確認")).Problems, p => p.Text.Contains("R2 還是待實測"));
    }

    [Theory]
    [InlineData("R1、R2", true)]
    [InlineData("R1～R2", true)]
    [InlineData("R1-R2", true)]
    [InlineData("R1", false)]
    public void 驗收案例可以用範圍表示(string rules, bool isComplete)
    {
        var spec = Spec.Replace("⚠️ 推測", "程式碼明確").Replace("| R1 | 金額填 0 | 不儲存 |", $"| {rules} | 金額填 0 | 不儲存 |").Replace("| R2 | 按執行 | 多一筆 |", "");

        Assert.Equal(isComplete, Check(Form, spec).Problems.Count == 0);
    }

    [Fact]
    public void 可以提到別份規格的規則()
    {
        const string other = "# 核准\n\n- 狀態：草稿\n- 確認：\n- 處理方式：照舊\n- 來源畫面：無\n\n## 操作\n\n無\n\n## 規則\n\n| 編號 | 規則 | 來源 | 把握度 |\n| --- | --- | --- | --- |\n| R16 | 狀態 | `RunForm.cs:8` | 待實測 |\n\n## 資料\n\n無\n\n## 驗收案例\n\n無\n";

        Assert.Empty(Check(Form, Spec.Replace("新增並列印", "新增並列印，見〈核准〉的 R16"), other).Problems);
        Assert.Contains("〈核准〉沒有 R99", Assert.Single(Check(Form, Spec.Replace("新增並列印", "見〈核准〉R99"), other).Problems).Text);
    }

    [Fact]
    public void 類似的訊息只提醒一次()
    {
        var form = Form.Replace("Run(\"INSERT", "MessageBox.Show(\"讀取商品資料檔案 A 失敗\"); MessageBox.Show(\"讀取商品資料檔案 B 失敗\"); Run(\"INSERT");

        Assert.Single(Check(form, Spec).Hints);
    }

    [Fact]
    public void 啟動時執行的SQL不會說成沒人用()
    {
        using var project = new TempProject().File("RunForm.cs", Form)
            .File("Program.cs", """static class Program { static void Main() { Session.Load(); } }  static class Session { public static void Load() { Run("SELECT LV FROM EMP"); } }""");

        var result = SpecCheck.Run(Scanner.Scan(project.Folder), new SourceTree(project.Folder), [new SpecFile("a.md", Spec)]);

        Assert.Contains("程式啟動時會執行（Program.Main → Session.Load）", Assert.Single(result.NotCovered));
    }

    [Fact]
    public void 核對時把規則和來源程式碼放在一起()
    {
        using var project = new TempProject().File("RunForm.cs", Form);

        var lines = SpecCheck.Review(new SourceTree(project.Folder), Scanner.Scan(project.Folder), new SpecFile("a.md", Spec)).ToList();

        Assert.StartsWith("R1［程式碼明確］金額必須大於 0", lines[0]);
        Assert.Contains("if (total <= 0)", lines[2]);
        Assert.StartsWith("R2", SpecCheck.Review(new SourceTree(project.Folder), Scanner.Scan(project.Folder), new SpecFile("a.md", Spec), "R2,R5～R8").First());
    }

    [Fact]
    public void 沒提到的訊息只是提醒()
    {
        var result = Check(Form, Spec.Replace("金額必須大於 0，否則顯示「金額必須大於 0」", "要檢查金額"));

        Assert.Empty(result.Problems);
        Assert.Contains("金額必須大於 0", Assert.Single(result.Hints).Text);
    }

    [Fact]
    public void 沒有連到畫面的SQL也要有人處理()
    {
        const string job = """public class Job { public void Go() { Run("DELETE FROM LOGS"); } }""";
        using var project = new TempProject().File("RunForm.cs", Form).File("Job.cs", job);

        var result = SpecCheck.Run(Scanner.Scan(project.Folder), new SourceTree(project.Folder), [new SpecFile("a.md", Spec)]);

        Assert.Empty(result.Problems);
        Assert.Contains("`Job.Go#1`", Assert.Single(result.NotCovered));
    }

    [Fact]
    public void 指到備份檔會提醒()
    {
        const string project = """<Project xmlns="http://schemas.microsoft.com/developer/msbuild/2003"><ItemGroup><Compile Include="RunForm.cs" /></ItemGroup></Project>""";
        using var folder = new TempProject().File("RunForm.cs", Form).File("Old.cs", "class Old { }").File("App.csproj", project);

        var result = SpecCheck.Run(Scanner.Scan(folder.Folder), new SourceTree(folder.Folder), [new SpecFile("a.md", Spec.Replace("`RunForm.cs:8`", "`Old.cs:1`"))]);

        Assert.Contains("可能是備份檔", Assert.Single(result.Problems).Text);
    }

    [Theory]
    [InlineData("""<add key="DbPassword" value="S3cret!" />""")]
    [InlineData("""private const string AdminPwd = "S3cret!";""")]
    [InlineData("""Const DbPassword As String = "S3cret!" """)]
    [InlineData("""var c = "Data Source=X;Password=S3cret!;User Id=a";""")]
    public void 顯示原始碼時遮掉密碼(string line)
    {
        Assert.DoesNotContain("S3cret", Secrets.MaskSource(line));
    }

    [Theory]
    [InlineData("""if (txtPassword.Text == "") return;""")]
    [InlineData("""string name = "S3cret!";""")]
    public void 不是密碼的程式碼保持原樣(string line)
    {
        Assert.Equal(line, Secrets.MaskSource(line));
    }
}
