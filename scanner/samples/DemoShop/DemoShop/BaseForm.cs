using System;
using System.Windows.Forms;

namespace DemoShop
{
    // 共用的基底表單：按鈕放在這裡，實際的儲存動作由子表單覆寫
    public partial class BaseForm : Form
    {
        public BaseForm()
        {
            InitializeComponent();
        }

        private void btnSave_Click(object sender, EventArgs e)
        {
            SaveData();
        }

        protected virtual void SaveData() { }
    }
}
