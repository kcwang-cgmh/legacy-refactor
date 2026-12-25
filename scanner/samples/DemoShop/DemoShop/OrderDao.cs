using System.Data;
using System.Text;

namespace DemoShop
{
    // 這個檔案刻意存成 Big5，舊專案很常見
    public class OrderDao
    {
        private const string InsertSql = "INSERT INTO ORDERS (ORDER_NO, AMOUNT, STATUS) VALUES (:orderNo, :amount, '處理中')";

        public DataTable Query(string orderNo, bool onlyOpen)
        {
            var sql = new StringBuilder();
            sql.Append("SELECT O.ORDER_NO, O.STATUS, C.NAME ");
            sql.Append("FROM ORDERS O, CUSTOMERS C ");
            sql.Append("WHERE O.CUSTOMER_ID = C.ID(+) ");
            if (onlyOpen)
            {
                sql.Append("AND O.STATUS <> '已結案' ");
            }
            sql.Append("ORDER BY O.ORDER_NO");
            return DbHelper.Query(sql.ToString());
        }

        public void Save(string orderNo, decimal amount)
        {
            DbHelper.Execute(InsertSql);
        }

        public void WriteLog(string orderNo)
        {
            string sql = "INSERT INTO ORDER_LOG (ORDER_NO, NOTE) ";
            sql += "VALUES ('" + orderNo + "', '儲存')";
            DbHelper.Execute(sql);
        }

        public int CountPending()
        {
            return DbHelper.Count("SELECT COUNT(*) FROM ORDERS WHERE STATUS = '處理中'");
        }
    }
}
