using System;
using System.Data;
using Oracle.ManagedDataAccess.Client;

namespace LeaveDemo
{
    public static class LeaveDao
    {
        public static string ConnectionString;

        public static DataTable QueryMine(string empNo)
        {
            string sql = "SELECT LEAVE_NO, LEAVE_TYPE, DATE_FROM, DATE_TO, HOURS, STATUS FROM HR_LEAVE";
            sql += " WHERE EMP_NO = :empNo AND DEL_FLAG = 'N' AND APPLY_DATE >= SYSDATE - 90";
            sql += " ORDER BY APPLY_DATE DESC";
            return Fill(sql, new OracleParameter("empNo", empNo));
        }

        public static DataTable QueryPending(string deptNo)
        {
            string sql = "SELECT L.LEAVE_NO, L.EMP_NO, E.EMP_NAME, L.LEAVE_TYPE, L.HOURS, L.APPLY_DATE FROM HR_LEAVE L, HR_EMP E"
                + " WHERE L.EMP_NO = E.EMP_NO AND L.STATUS = '10' AND L.DEL_FLAG = 'N' AND E.DEPT_NO = :deptNo";
            return Fill(sql, new OracleParameter("deptNo", deptNo));
        }

        public static string Insert(string empNo, string type, DateTime from, DateTime to, decimal hours, string reason)
        {
            string leaveNo = DateTime.Now.ToString("yyyyMMddHHmmss");
            // ·s¥Ó½Ð¤@«ß«Ý¼f
            Execute("INSERT INTO HR_LEAVE (LEAVE_NO, EMP_NO, LEAVE_TYPE, DATE_FROM, DATE_TO, HOURS, REASON, STATUS, DEL_FLAG, APPLY_DATE)"
                + " VALUES (:leaveNo, :empNo, :type, :dateFrom, :dateTo, :hours, :reason, '10', 'N', SYSDATE)",
                new OracleParameter("leaveNo", leaveNo), new OracleParameter("empNo", empNo), new OracleParameter("type", type),
                new OracleParameter("dateFrom", from), new OracleParameter("dateTo", to), new OracleParameter("hours", hours), new OracleParameter("reason", reason));
            return leaveNo;
        }

        public static void Delete(string leaveNo)
        {
            Execute("UPDATE HR_LEAVE SET DEL_FLAG = 'Y' WHERE LEAVE_NO = :leaveNo", new OracleParameter("leaveNo", leaveNo));
        }

        public static void SetStatus(string leaveNo, string status)
        {
            Execute("UPDATE HR_LEAVE SET STATUS = :status, APPROVE_DATE = SYSDATE WHERE LEAVE_NO = :leaveNo",
                new OracleParameter("status", status), new OracleParameter("leaveNo", leaveNo));
        }

        public static void Deduct(string leaveNo)
        {
            using (var connection = new OracleConnection(ConnectionString))
            using (var command = new OracleCommand("PKG_LEAVE.DEDUCT", connection))
            {
                command.CommandType = CommandType.StoredProcedure;
                command.Parameters.Add(new OracleParameter("P_LEAVE_NO", leaveNo));
                connection.Open();
                command.ExecuteNonQuery();
            }
        }

        public static decimal GetRemainHours(string empNo)
        {
            return Convert.ToDecimal(Scalar("SELECT NVL(SUM(REMAIN_HOURS), 0) FROM HR_ANNUAL WHERE EMP_NO = :empNo AND YEAR = TO_CHAR(SYSDATE, 'YYYY')", new OracleParameter("empNo", empNo)));
        }

        public static string GetDept(string empNo)
        {
            return (string)Scalar("SELECT DEPT_NO FROM HR_EMP WHERE EMP_NO = :empNo", new OracleParameter("empNo", empNo));
        }

        public static int GetLevel(string empNo)
        {
            return Convert.ToInt32(Scalar("SELECT EMP_LEVEL FROM HR_EMP WHERE EMP_NO = :empNo", new OracleParameter("empNo", empNo)));
        }

        private static DataTable Fill(string sql, params OracleParameter[] args)
        {
            using (var adapter = new OracleDataAdapter(sql, ConnectionString))
            {
                adapter.SelectCommand.Parameters.AddRange(args);
                var table = new DataTable();
                adapter.Fill(table);
                return table;
            }
        }

        private static object Scalar(string sql, params OracleParameter[] args)
        {
            using (var connection = new OracleConnection(ConnectionString))
            using (var command = new OracleCommand(sql, connection))
            {
                command.Parameters.AddRange(args);
                connection.Open();
                return command.ExecuteScalar();
            }
        }

        private static void Execute(string sql, params OracleParameter[] args)
        {
            using (var connection = new OracleConnection(ConnectionString))
            using (var command = new OracleCommand(sql, connection))
            {
                command.Parameters.AddRange(args);
                connection.Open();
                command.ExecuteNonQuery();
            }
        }
    }
}
