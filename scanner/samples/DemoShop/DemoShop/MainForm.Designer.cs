namespace DemoShop
{
    partial class MainForm
    {
        private System.ComponentModel.IContainer components = null;

        private void InitializeComponent()
        {
            this.components = new System.ComponentModel.Container();
            this.menuFile = new System.Windows.Forms.ToolStripMenuItem();
            this.menuOrder = new System.Windows.Forms.ToolStripMenuItem();
            this.menuUnused = new System.Windows.Forms.ToolStripMenuItem();
            this.timerRefresh = new System.Windows.Forms.Timer(this.components);
            this.lblCount = new System.Windows.Forms.Label();
            this.menuFile.DropDownItems.AddRange(new System.Windows.Forms.ToolStripItem[] { this.menuOrder, this.menuUnused });
            this.menuFile.Name = "menuFile";
            this.menuFile.Text = "檔案";
            this.menuOrder.Name = "menuOrder";
            this.menuOrder.Text = "訂單維護";
            this.menuOrder.Click += new System.EventHandler(this.menuOrder_Click);
            this.menuUnused.Name = "menuUnused";
            this.menuUnused.Text = "尚未啟用";
            this.timerRefresh.Interval = 60000;
            this.timerRefresh.Tick += new System.EventHandler(this.timerRefresh_Tick);
            this.lblCount.Name = "lblCount";
            this.Name = "MainForm";
            this.Text = "示範商店";
        }

        private System.Windows.Forms.ToolStripMenuItem menuFile;
        private System.Windows.Forms.ToolStripMenuItem menuOrder;
        private System.Windows.Forms.ToolStripMenuItem menuUnused;
        private System.Windows.Forms.Timer timerRefresh;
        private System.Windows.Forms.Label lblCount;
    }
}
