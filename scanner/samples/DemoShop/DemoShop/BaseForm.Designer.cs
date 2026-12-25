namespace DemoShop
{
    partial class BaseForm
    {
        private void InitializeComponent()
        {
            this.btnSave = new System.Windows.Forms.Button();
            this.btnClose = new System.Windows.Forms.Button();
            this.btnSave.Name = "btnSave";
            this.btnSave.Text = "儲存(&S)";
            this.btnSave.Click += new System.EventHandler(this.btnSave_Click);
            this.btnClose.DialogResult = System.Windows.Forms.DialogResult.Cancel;
            this.btnClose.Name = "btnClose";
            this.btnClose.Text = "關閉";
        }

        protected System.Windows.Forms.Button btnSave;
        protected System.Windows.Forms.Button btnClose;
    }
}
