using System;
using System.Drawing.Printing;
using System.Windows.Forms;

namespace DemoShop
{
    public partial class OrderForm : BaseForm
    {
        private readonly OrderService service = new OrderService();
        private decimal total;

        public OrderForm()
        {
            InitializeComponent();
            // 用程式接的匿名事件，設計檔裡看不到
            btnApprove.Click += (s, e) => service.Approve(txtOrderNo.Text);
        }

        private void btnQuery_Click(object sender, EventArgs e)
        {
            gridOrders.DataSource = service.Query(txtOrderNo.Text, chkOnlyOpen.Checked);
        }

        protected override void SaveData()
        {
            decimal amount = numAmount.Value;
            if (amount <= 0)
            {
                MessageBox.Show("金額必須大於 0");
                return;
            }
            this.total += amount;
            service.Save(txtOrderNo.Text, amount);
        }

        private void btnPrint_Click(object sender, EventArgs e)
        {
            var document = new PrintDocument();
            document.PrintPage += Document_PrintPage;
            document.Print();
        }

        private void Document_PrintPage(object sender, PrintPageEventArgs e)
        {
            e.Graphics.DrawString("訂單", Font, System.Drawing.Brushes.Black, 0, 0);
        }

        private void btnReadCard_Click(object sender, EventArgs e)
        {
            txtCustomer.Text = CardReader.ReadCustomerNo();
        }
    }
}
