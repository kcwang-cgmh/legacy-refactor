using System;
using System.Windows.Forms;

namespace DemoShop
{
    public partial class MainForm : Form
    {
        public MainForm()
        {
            InitializeComponent();
        }

        private void menuOrder_Click(object sender, EventArgs e)
        {
            using (var form = new OrderForm())
            {
                form.ShowDialog(this);
            }
        }

        private void timerRefresh_Tick(object sender, EventArgs e)
        {
            lblCount.Text = new OrderDao().CountPending().ToString();
        }
    }
}
