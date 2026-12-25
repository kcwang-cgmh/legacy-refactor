using System;
using System.Windows.Forms;

namespace LeaveDemo
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
            Session.Load();
            Application.Run(new LeaveForm());
        }
    }
}
