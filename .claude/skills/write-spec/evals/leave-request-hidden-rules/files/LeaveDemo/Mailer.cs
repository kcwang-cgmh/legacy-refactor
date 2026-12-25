using System;
using System.Net.Mail;

namespace LeaveDemo
{
    public static class Mailer
    {
        public static void NotifyManager(string deptNo, string leaveNo)
        {
            try
            {
                new SmtpClient("mail.example.com").Send("leave@example.com", deptNo + "@example.com", "有新的假單", leaveNo);
            }
            catch (Exception)
            {
            }
        }
    }
}
