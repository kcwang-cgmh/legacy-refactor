namespace LeaveDemo
{
    partial class ApproveForm
    {
        private System.Windows.Forms.DataGridView gridPending;
        private System.Windows.Forms.Button btnOk;
        private System.Windows.Forms.Button btnReject;
        private System.Windows.Forms.Timer timerRefresh;

        private void InitializeComponent()
        {
            this.gridPending = new System.Windows.Forms.DataGridView();
            this.btnOk = new System.Windows.Forms.Button();
            this.btnReject = new System.Windows.Forms.Button();
            this.timerRefresh = new System.Windows.Forms.Timer();
            this.gridPending.Name = "gridPending";
            this.gridPending.ReadOnly = true;
            this.gridPending.CellFormatting += new System.Windows.Forms.DataGridViewCellFormattingEventHandler(this.gridPending_CellFormatting);
            this.btnOk.Name = "btnOk";
            this.btnOk.Text = "核准";
            this.btnOk.Tag = "20";
            this.btnOk.Click += new System.EventHandler(this.Decide_Click);
            this.btnReject.Name = "btnReject";
            this.btnReject.Text = "退回";
            this.btnReject.Tag = "90";
            this.btnReject.Click += new System.EventHandler(this.Decide_Click);
            this.timerRefresh.Interval = 60000;
            this.timerRefresh.Tick += new System.EventHandler(this.timerRefresh_Tick);
            this.Load += new System.EventHandler(this.ApproveForm_Load);
            this.Name = "ApproveForm";
            this.Text = "假單核准";
        }
    }
}
