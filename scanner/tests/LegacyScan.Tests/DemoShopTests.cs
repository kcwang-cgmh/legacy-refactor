namespace LegacyScan.Tests;

/// <summary>用 samples/DemoShop 驗證整個流程。範例裡刻意放了舊專案常見的麻煩寫法。</summary>
public class DemoShopTests
{
    private static readonly ScanResult Scan = Scanner.Scan(Path.Combine(AppContext.BaseDirectory, "samples", "DemoShop"));

    private static FormInfo Form(string name) => Scan.Forms.Single(f => f.Name == name);

    private static ActionInfo Action(string id) => Scan.Forms.SelectMany(f => f.Actions).Single(a => a.Id == id);

    private static List<SqlEntry> SqlOf(string actionId) => Action(actionId).Sql.Select(l => Scan.Sql.Single(s => s.Id == l.Id)).ToList();

    [Fact]
    public void 找出所有表單包含VB和繼承自訂基底的()
    {
        Assert.Equal(["BaseForm", "CustomerForm", "MainForm", "OrderForm", "StockDetailForm", "StockForm"], Scan.Forms.Select(f => f.Name));
    }

    [Fact]
    public void 基底類別在外部DLL的表單標成推測()
    {
        Assert.Equal(["CustomerForm"], Scan.Forms.Where(f => f.IsInferred).Select(f => f.Name));
    }

    [Fact]
    public void 沒加進專案檔的備份檔不算功能()
    {
        Assert.Equal(["DemoShop/OrderForm - 複製.cs"], Scan.Files.NotCompiled);
        Assert.DoesNotContain(Scan.Tables, t => t.Name == "ORDERS_OLD");
    }

    [Fact]
    public void 基底表單的儲存按鈕會追到子表單覆寫的方法和SQL()
    {
        var save = Action("OrderForm.btnSave.Click");

        Assert.Equal("BaseForm", save.InheritedFrom);
        Assert.Equal("儲存", save.Text);
        Assert.Equal(["ORDERS", "ORDER_LOG"], SqlOf(save.Id).SelectMany(s => s.Writes).Order(StringComparer.Ordinal));
        Assert.Contains(save.Sql, l => l.Via == "BaseForm.btnSave_Click → OrderForm.SaveData → OrderService.Save → OrderDao.WriteLog");
        Assert.Equal(["金額必須大於 0"], save.Messages);
        // 基底表單自己的 SaveData 是空的，不該有任何 SQL
        Assert.Empty(Action("BaseForm.btnSave.Click").Sql);
    }

    [Fact]
    public void 一般加法不會被當成事件()
    {
        Assert.DoesNotContain(Form("OrderForm").Actions, a => a.Event == "total");
    }

    [Fact]
    public void Big5檔案的中文和分段組合的SQL都正確()
    {
        var sql = Assert.Single(SqlOf("OrderForm.btnQuery.Click"));

        Assert.Equal(1, Scan.Files.Big5);
        Assert.Equal(
            "SELECT O.ORDER_NO, O.STATUS, C.NAME FROM ORDERS O, CUSTOMERS C WHERE O.CUSTOMER_ID = C.ID(+) AND O.STATUS <> '已結案' ORDER BY O.ORDER_NO",
            sql.Text);
        Assert.Equal(["CUSTOMERS", "ORDERS"], sql.Reads);
        Assert.True(sql.IsConditional);
        Assert.False(sql.IsDynamic);
    }

    [Theory]
    [InlineData("OrderForm.btnApprove.Click", "PKG_ORDER.APPROVE")] // 透過共用函式，而且事件是匿名方法
    [InlineData("StockForm.btnCloseDay.Click", "PKG_STOCK.CLOSE_DAY")] // VB 的 With 區塊
    public void 找出StoredProcedure(string action, string procedure)
    {
        Assert.Equal([procedure], SqlOf(action).SelectMany(s => s.Procedures));
    }

    [Fact]
    public void VB一個方法處理兩個按鈕會列成兩個操作()
    {
        Assert.Equal("入庫", Action("StockForm.btnAdd.Click").Text);
        Assert.Equal("出庫", Action("StockForm.btnSubtract.Click").Text);
        Assert.Equal(["STOCK"], SqlOf("StockForm.btnSubtract.Click").Single().Writes);
    }

    [Fact]
    public void 追出畫面之間的開啟關係()
    {
        Assert.Equal(["MainForm"], Form("OrderForm").OpenedBy);
        Assert.Equal(["Program.Main"], Form("MainForm").OpenedBy);
        Assert.Equal(["StockForm"], Form("StockDetailForm").OpenedBy); // VB 沒有 New 就直接 ShowDialog
        Assert.Empty(Form("CustomerForm").OpenedBy);
    }

    [Fact]
    public void 桌面專屬功能會算到實際使用的畫面()
    {
        Assert.Equal(["讀卡機"], Action("OrderForm.btnReadCard.Click").Features);
        Assert.Equal(["序列埠"], Action("StockForm.btnScan.Click").Features);
        Assert.Equal(["列印", "讀卡機"], Form("OrderForm").Features);
        Assert.Contains(Scan.Features, f => f.Category == "ClickOnce 部署");
    }

    [Theory]
    [InlineData("OrderForm", GridEditing.Editable)]
    [InlineData("CustomerForm", GridEditing.ReadOnly)]
    [InlineData("StockForm", GridEditing.NotLocked)]
    public void 判斷表格能不能編輯(string form, string editing)
    {
        Assert.Equal(editing, Assert.Single(Form(form).Grids).Editing);
    }

    [Fact]
    public void 多國語系表單從resx取得文字()
    {
        Assert.Equal("客戶查詢", Form("CustomerForm").Title);
        Assert.Equal("尋找", Action("CustomerForm.btnFind.Click").Text);
    }

    [Fact]
    public void 沒有處理方法的按鈕不包含父選單和關閉鈕()
    {
        Assert.Equal(["menuUnused"], Form("MainForm").ButtonsWithoutHandler);
        Assert.Empty(Form("BaseForm").ButtonsWithoutHandler);
    }

    [Fact]
    public void 密碼只記位置而且不會出現在任何輸出()
    {
        Assert.Equal("DemoShop/App.config", Assert.Single(Scan.Secrets).File);

        var output = Directory.CreateTempSubdirectory("legacy-scan-").FullName;
        try
        {
            Output.Write(Scan, output, new DateOnly(2026, 1, 1));
            var files = Directory.GetFiles(output, "*", SearchOption.AllDirectories);
            Assert.Equal(Scan.Forms.Count + 2, files.Length);
            Assert.All(files, f => Assert.DoesNotContain("not-a-real-password", File.ReadAllText(f)));
        }
        finally { Directory.Delete(output, recursive: true); }
    }

    [Fact]
    public void SQL和操作的編號不重複()
    {
        Assert.Distinct(Scan.Sql.Select(s => s.Id));
        Assert.Distinct(Scan.Forms.SelectMany(f => f.Actions).Select(a => a.Id));
    }
}
