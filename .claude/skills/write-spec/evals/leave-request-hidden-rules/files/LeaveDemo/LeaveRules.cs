using System;

namespace LeaveDemo
{
    public static class LeaveRules
    {
        // 肚 null 硄筁
        public static string Check(string type, DateTime from, DateTime to, bool hasProof)
        {
            if (type == "") return "叫匡拒安";
            if (to < from) return "挡らぃΝ秨﹍ら";
            if (type == "痜安" && (to - from).Days + 1 > 3 && !hasProof) return "痜安禬筁 3 ぱ璶靡";

            DateTime today = DateTime.Today;
            DateTime firstOfMonth = new DateTime(today.Year, today.Month, 1);
            if (from < firstOfMonth && today.Day > 5) return "–る 5 らぃ干祅る安";
            if (from < firstOfMonth.AddMonths(-1)) return "干祅る安";
            return null;
        }
    }
}
