using System;

namespace LeaveDemo
{
    public static class Session
    {
        public static string EmpNo;
        public static string DeptNo;
        public static int Level;

        public static void Load()
        {
            EmpNo = Environment.UserName;
            DeptNo = LeaveDao.GetDept(EmpNo);
            Level = LeaveDao.GetLevel(EmpNo);
        }
    }
}
