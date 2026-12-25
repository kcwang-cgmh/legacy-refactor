using System.Data;
using Oracle.ManagedDataAccess.Client;

namespace DemoShop
{
    public static class DbHelper
    {
        public static DataTable Query(string sql)
        {
            using (var connection = new OracleConnection(Config.ConnectionString))
            using (var command = new OracleCommand(sql, connection))
            {
                var table = new DataTable();
                new OracleDataAdapter(command).Fill(table);
                return table;
            }
        }

        public static void Execute(string sql)
        {
            using (var connection = new OracleConnection(Config.ConnectionString))
            using (var command = new OracleCommand(sql, connection))
            {
                command.ExecuteNonQuery();
            }
        }

        public static int Count(string sql)
        {
            return System.Convert.ToInt32(Query(sql).Rows[0][0]);
        }

        public static void RunProcedure(string name, string argument)
        {
            using (var connection = new OracleConnection(Config.ConnectionString))
            using (var command = new OracleCommand())
            {
                command.Connection = connection;
                command.CommandType = CommandType.StoredProcedure;
                command.CommandText = name;
                command.Parameters.Add("p_order_no", argument);
                command.ExecuteNonQuery();
            }
        }
    }
}
