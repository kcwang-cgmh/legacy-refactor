namespace LegacyScan.Tests;

public class SqlTextTests
{
    [Theory]
    [InlineData("SELECT * FROM ORDERS", "ORDERS")]
    [InlineData("Select a.Id From Orders a Left Join Customers c On a.Cid = c.Id, Items i", "CUSTOMERS,ITEMS,ORDERS")]
    [InlineData("SELECT * FROM A, B, C WHERE A.ID = B.ID(+)", "A,B,C")]
    [InlineData("SELECT * FROM (SELECT ID FROM INNER_T WHERE X IN (1,2)) S, OUTER_T O", "INNER_T,OUTER_T")]
    [InlineData("SELECT EXTRACT(YEAR FROM ORDER_DATE), TRIM(' ' FROM NAME) FROM ORDERS", "ORDERS")]
    [InlineData("WITH X AS (SELECT * FROM ORDERS), Y AS (SELECT 1 FROM DUAL) SELECT * FROM X, Y", "ORDERS")]
    [InlineData("SELECT * FROM SHOP.ORDERS@REMOTE -- FROM NOTHING", "SHOP.ORDERS")]
    [InlineData("SELECT 'FROM FAKE' FROM \"ORDERS\"", "ORDERS")]
    [InlineData("SELECT * FROM {schema}.ORDERS_{year} WHERE 1=1", "{schema}.ORDERS_{year}")]
    [InlineData("SELECT * FROM ORDERS WHERE ID = 1 FOR UPDATE", "ORDERS")]
    [InlineData("SELECT * FROM TABLE(PKG.LIST(1))", "")]
    [InlineData("ALTER SESSION SET NLS_DATE_FORMAT='YYYY/MM/DD'; SELECT * FROM ORDERS", "ORDERS")]
    public void 讀取的資料表(string sql, string tables)
    {
        var info = SqlText.Analyze(sql);
        Assert.NotNull(info);
        Assert.Equal(tables, string.Join(',', info.Reads));
        Assert.Empty(info.Writes);
    }

    [Theory]
    [InlineData("INSERT INTO LOGS (A) SELECT B FROM ORDERS", "LOGS", "ORDERS")]
    [InlineData("UPDATE ORDERS SET A = (SELECT MAX(B) FROM ITEMS)", "ORDERS", "ITEMS")]
    [InlineData("DELETE FROM ORDERS WHERE ID IN (SELECT ID FROM OLD_ORDERS)", "ORDERS", "OLD_ORDERS")]
    [InlineData("DELETE ORDERS WHERE ID = 1", "ORDERS", "")]
    [InlineData("MERGE INTO ORDERS O USING STAGING S ON (O.ID = S.ID) WHEN MATCHED THEN UPDATE SET O.A = S.A WHEN NOT MATCHED THEN INSERT (A) VALUES (S.A)", "ORDERS", "STAGING")]
    [InlineData("BEGIN UPDATE A SET X = 1; INSERT INTO B VALUES (1); END;", "A,B", "")]
    [InlineData("TRUNCATE TABLE TEMP_ORDERS", "TEMP_ORDERS", "")]
    [InlineData("SET IDENTITY_INSERT dbo.Orders ON;INSERT INTO dbo.Orders (Id) VALUES (1)", "DBO.ORDERS", "")]
    [InlineData("LOCK TABLE ORDERS IN EXCLUSIVE MODE; UPDATE ORDERS SET A = 1", "ORDERS", "")]
    [InlineData("CREATE TABLE TEMP_X (ID NUMBER)", "TEMP_X", "")]
    [InlineData("CREATE TABLE TEMP_X AS SELECT * FROM ORDERS", "TEMP_X", "ORDERS")]
    public void 寫入的資料表(string sql, string writes, string reads)
    {
        var info = SqlText.Analyze(sql);
        Assert.NotNull(info);
        Assert.Equal(writes, string.Join(',', info.Writes));
        Assert.Equal(reads, string.Join(',', info.Reads));
    }

    [Theory]
    [InlineData("BEGIN PKG_ORDER.APPROVE(:id); END;", "PKG_ORDER.APPROVE")]
    [InlineData("BEGIN :result := PKG_ORDER.TOTAL(:id); COMMIT; END;", "PKG_ORDER.TOTAL")]
    [InlineData("CALL SP_CLOSE_DAY(:day)", "SP_CLOSE_DAY")]
    [InlineData("EXEC dbo.usp_Close", "DBO.USP_CLOSE")]
    public void SQL裡呼叫的StoredProcedure(string sql, string procedure)
    {
        Assert.Equal([procedure], SqlText.Analyze(sql)?.Procedures ?? []);
    }

    [Theory]
    [InlineData("Select a file from the list")]
    [InlineData("Please select from the menu")]
    [InlineData("Delete")]
    [InlineData("Delete entry")]
    [InlineData("Delete this order?")]
    [InlineData("Update failed, please set the value")]
    [InlineData("Insert a row")]
    [InlineData("Begin")]
    [InlineData("With best regards")]
    [InlineData("Execute")]
    [InlineData("Select (one)")]
    [InlineData("Set the default printer")]
    [InlineData("Set a value; select one from the list")]
    [InlineData("Create table")]
    [InlineData("Drop table here to import")]
    [InlineData("SELECT")]
    [InlineData("")]
    public void 一般文字不會被當成SQL(string text)
    {
        Assert.Null(SqlText.Analyze(text));
    }
}
