using System.Text;

namespace LegacyScan.Tests;

public class ReaderTests
{
    [Theory]
    [InlineData("var sql = \"SELECT * \" + \"FROM ORDERS\"; Run(sql);", "SELECT * FROM ORDERS")]
    [InlineData("var sql = \"SELECT * \"; sql = sql + \"FROM ORDERS\"; Run(sql);", "SELECT * FROM ORDERS")]
    [InlineData("Run($\"SELECT * FROM ORDERS WHERE ID = {id}\");", "SELECT * FROM ORDERS WHERE ID = {id}")]
    [InlineData("Run(string.Format(\"SELECT * FROM {0} WHERE ID = {1}\", table, id));", "SELECT * FROM {table} WHERE ID = {id}")]
    [InlineData("var sb = new StringBuilder(\"SELECT * \"); sb.Append(\"FROM \").Append(table); Run(sb.ToString());", "SELECT * FROM {table}")]
    [InlineData("cmd.CommandText = \"SELECT * \"; cmd.CommandText += \"FROM ORDERS\";", "SELECT * FROM ORDERS")]
    [InlineData("var sql = \"SELECT * FROM ORDERS\"; sql += where; Run(sql);", "SELECT * FROM ORDERS{where}")]
    public void CSharp組合字串的各種寫法(string body, string expected)
    {
        Assert.Equal(expected, Assert.Single(TempProject.ScanHandler(body).Sql).Text);
    }

    [Fact]
    public void 同一個變數重複使用會分成兩段SQL()
    {
        var scan = TempProject.ScanHandler("var sql = \"DELETE FROM A\"; Run(sql); sql = \"DELETE FROM B\"; Run(sql);");
        Assert.Equal(["DELETE FROM A", "DELETE FROM B"], scan.Sql.Select(s => s.Text));
    }

    [Fact]
    public void 註解掉的程式不算()
    {
        Assert.Empty(TempProject.ScanHandler("// Run(\"DELETE FROM ORDERS\");\n").Sql);
    }

    [Theory]
    [InlineData("conn.Query(\"PKG.LIST\", args, commandType: CommandType.StoredProcedure);")] // Dapper
    [InlineData("var cmd = new OracleCommand(\"PKG.LIST\", conn); cmd.CommandType = CommandType.StoredProcedure;")]
    [InlineData("var name = \"PKG.LIST\"; cmd.CommandType = CommandType.StoredProcedure; cmd.CommandText = name;")]
    public void CSharp呼叫StoredProcedure的各種寫法(string body)
    {
        Assert.Equal(["PKG.LIST"], TempProject.ScanHandler(body).Sql.SelectMany(s => s.Procedures));
    }

    [Fact]
    public void 介面型別會追到實作()
    {
        var scan = TempProject.ScanHandler("dao.Save();", "private IDao dao;} interface IDao { void Save(); } class OracleDao : IDao { public void Save() { Run(\"DELETE FROM ORDERS\"); }");
        Assert.Equal("RunForm.btnRun_Click → OracleDao.Save", Assert.Single(scan.Forms.Single().Actions.Single().Sql).Via);
    }

    [Fact]
    public void 背景作業會追到DoWork()
    {
        var scan = TempProject.ScanHandler("worker.RunWorkerAsync();",
            "private BackgroundWorker worker; void Init() { worker.DoWork += worker_DoWork; } void worker_DoWork(object s, DoWorkEventArgs e) { Run(\"DELETE FROM ORDERS\"); }");
        Assert.Single(scan.Forms.Single().Actions.Single(a => a.Control == "btnRun").Sql);
    }

    [Fact]
    public void 無法判斷的呼叫會列出來而不是默默略過()
    {
        var scan = TempProject.ScanHandler("var dao = items[0]; dao.Purge();", "} class LogDao { public void Purge() { Run(\"DELETE FROM LOGS\"); }");
        var action = scan.Forms.Single().Actions.Single();
        Assert.Empty(action.Sql);
        Assert.Equal(["Purge"], action.Unresolved);
    }

    [Fact]
    public void VB用連接符號和AddHandler()
    {
        var scan = TempProject.Scan("RunForm.vb", """
            Public Class RunForm
                Inherits Form
                Private btnRun As New Button With {.Text = "執行"}
                Public Sub New()
                    AddHandler btnRun.Click, AddressOf Run
                End Sub
                Private Sub Run(sender As Object, e As EventArgs)
                    Dim sql = "SELECT * " & vbCrLf & _
                              "FROM ORDERS WHERE ID = " & txtId.Text
                    MsgBox("完成")
                End Sub
            End Class
            """);
        var action = Assert.Single(scan.Forms.Single().Actions);
        Assert.Equal("執行", action.Text);
        Assert.Equal(["完成"], action.Messages);
        Assert.Equal("SELECT * \nFROM ORDERS WHERE ID = {txtId.Text}", Assert.Single(scan.Sql).Text);
    }

    [Theory]
    [InlineData("中文", 950, FileEncoding.Big5)]
    [InlineData("中文", 65001, FileEncoding.Utf8)]
    [InlineData("中文", 1200, FileEncoding.Utf16)]
    [InlineData("ascii", 950, FileEncoding.Utf8)]
    internal void 自動判斷編碼(string text, int codePage, FileEncoding expected)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var encoding = Encoding.GetEncoding(codePage);
        var bytes = codePage == 1200 ? [.. encoding.GetPreamble(), .. encoding.GetBytes(text)] : encoding.GetBytes(text);
        Assert.Equal((text, expected), SourceTree.Decode(bytes));
    }

    [Fact]
    public void 西歐編碼不會誤判成Big5()
    {
        Assert.Equal(FileEncoding.Uncertain, SourceTree.Decode([.. "Price ("u8, 0x80, .. ")"u8]).Encoding);
    }

    [Theory]
    [InlineData("Data Source=X;User Id=a;Password=secret;", "Data Source=X;User Id=a;Password=***;")]
    [InlineData("UPDATE USERS SET PWD = '1234' WHERE ID = 1", "UPDATE USERS SET PWD = *** WHERE ID = 1")]
    [InlineData("ALTER USER A IDENTIFIED BY secret", "ALTER USER A IDENTIFIED BY ***")]
    [InlineData("SELECT 1 FROM A WHERE A.PWD = :pwd", "SELECT 1 FROM A WHERE A.PWD = :pwd")]
    [InlineData("SELECT 1 FROM A, B WHERE A.PWD = B.PWD", "SELECT 1 FROM A, B WHERE A.PWD = B.PWD")]
    public void 遮掉密碼但保留SQL條件(string text, string expected)
    {
        Assert.Equal(expected, Secrets.Mask(text));
    }

    [Fact]
    public void 程式裡寫死的密碼會列出位置()
    {
        var scan = TempProject.ScanHandler("""
            var conn = "Data Source=X;User Id=a;Password=secret;";
            string password = "secret";
            string typed = "Data Source=X;User Id=a;Password=" + txtPassword.Text;
            """);
        Assert.Equal(2, scan.Secrets.Count);
    }

    [Fact]
    public void 新版專案檔會自動包含資料夾裡的程式()
    {
        using var project = new TempProject()
            .File("App/App.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net48</TargetFramework></PropertyGroup><ItemGroup><Compile Remove=\"Old/**\" /></ItemGroup></Project>")
            .File("App/A.cs", "class A : System.Windows.Forms.Form { }")
            .File("App/Old/B.cs", "class B : System.Windows.Forms.Form { }");
        var scan = Scanner.Scan(project.Folder);
        Assert.Equal(["A"], scan.Forms.Select(f => f.Name));
        Assert.Equal(["App/Old/B.cs"], scan.Files.NotCompiled);
    }

    [Fact]
    public void 兩個專案的同名表單分開列()
    {
        const string form = "class Form1 : System.Windows.Forms.Form { }";
        const string csproj = "<Project Sdk=\"Microsoft.NET.Sdk\" />";
        using var project = new TempProject().File("A/A.csproj", csproj).File("A/Form1.cs", form).File("B/B.csproj", csproj).File("B/Form1.cs", form);
        Assert.Equal(["A:Form1", "B:Form1"], Scanner.Scan(project.Folder).Forms.Select(f => f.Id));
    }
}
