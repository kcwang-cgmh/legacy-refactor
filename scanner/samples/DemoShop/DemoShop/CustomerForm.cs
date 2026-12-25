using System;

namespace DemoShop
{
    // 基底類別在公司共用的 DLL 裡，這份程式碼看不到
    public partial class CustomerForm : Company.Shared.EditFormBase
    {
        public CustomerForm()
        {
            InitializeComponent();
        }

        private void btnFind_Click(object sender, EventArgs e)
        {
            var sql = string.Format("SELECT * FROM CUSTOMERS WHERE NAME LIKE '%{0}%'", txtName.Text);
            grid.DataSource = DbHelper.Query(sql);
        }
    }
}
