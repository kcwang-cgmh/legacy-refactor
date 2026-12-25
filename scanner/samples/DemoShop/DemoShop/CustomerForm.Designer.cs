namespace DemoShop
{
    partial class CustomerForm
    {
        private void InitializeComponent()
        {
            System.ComponentModel.ComponentResourceManager resources = new System.ComponentModel.ComponentResourceManager(typeof(CustomerForm));
            this.btnFind = new System.Windows.Forms.Button();
            this.txtName = new System.Windows.Forms.TextBox();
            this.grid = new System.Windows.Forms.DataGridView();
            resources.ApplyResources(this.btnFind, "btnFind");
            this.btnFind.Name = "btnFind";
            this.btnFind.Click += new System.EventHandler(this.btnFind_Click);
            this.grid.Name = "grid";
            this.grid.ReadOnly = true;
            resources.ApplyResources(this, "$this");
            this.Name = "CustomerForm";
        }

        private System.Windows.Forms.Button btnFind;
        private System.Windows.Forms.TextBox txtName;
        private System.Windows.Forms.DataGridView grid;
    }
}
