namespace LeaveDemo
{
    partial class LeaveForm
    {
        private System.Windows.Forms.TextBox txtEmpNo;
        private System.Windows.Forms.ComboBox cboType;
        private System.Windows.Forms.DateTimePicker dtpFrom;
        private System.Windows.Forms.DateTimePicker dtpTo;
        private System.Windows.Forms.NumericUpDown numHours;
        private System.Windows.Forms.TextBox txtReason;
        private System.Windows.Forms.CheckBox chkProof;
        private System.Windows.Forms.Button btnApply;
        private System.Windows.Forms.Button btnDelete;
        private System.Windows.Forms.Button btnApprove;
        private System.Windows.Forms.DataGridView gridLeaves;

        private void InitializeComponent()
        {
            this.txtEmpNo = new System.Windows.Forms.TextBox();
            this.cboType = new System.Windows.Forms.ComboBox();
            this.dtpFrom = new System.Windows.Forms.DateTimePicker();
            this.dtpTo = new System.Windows.Forms.DateTimePicker();
            this.numHours = new System.Windows.Forms.NumericUpDown();
            this.txtReason = new System.Windows.Forms.TextBox();
            this.chkProof = new System.Windows.Forms.CheckBox();
            this.btnApply = new System.Windows.Forms.Button();
            this.btnDelete = new System.Windows.Forms.Button();
            this.btnApprove = new System.Windows.Forms.Button();
            this.gridLeaves = new System.Windows.Forms.DataGridView();
            this.txtEmpNo.Name = "txtEmpNo";
            this.txtEmpNo.MaxLength = 6;
            this.txtEmpNo.KeyPress += new System.Windows.Forms.KeyPressEventHandler(this.txtEmpNo_KeyPress);
            this.cboType.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            this.cboType.Items.AddRange(new object[] { "事假", "病假", "特休" });
            this.cboType.Name = "cboType";
            this.cboType.SelectedIndexChanged += new System.EventHandler(this.cboType_SelectedIndexChanged);
            this.numHours.DecimalPlaces = 1;
            this.numHours.Increment = 0.5M;
            this.numHours.Maximum = 80;
            this.numHours.Name = "numHours";
            this.txtReason.MaxLength = 50;
            this.txtReason.Name = "txtReason";
            this.chkProof.Name = "chkProof";
            this.chkProof.Text = "已附證明";
            this.btnApply.Name = "btnApply";
            this.btnApply.Text = "送出申請(&S)";
            this.btnApply.Click += new System.EventHandler(this.btnApply_Click);
            this.btnDelete.Name = "btnDelete";
            this.btnDelete.Text = "刪除";
            this.btnDelete.Enabled = false;
            this.btnDelete.Click += new System.EventHandler(this.btnDelete_Click);
            this.btnApprove.Name = "btnApprove";
            this.btnApprove.Text = "核准作業";
            this.btnApprove.Click += new System.EventHandler(this.btnApprove_Click);
            this.gridLeaves.Name = "gridLeaves";
            this.gridLeaves.ReadOnly = true;
            this.gridLeaves.SelectionChanged += new System.EventHandler(this.gridLeaves_SelectionChanged);
            this.Load += new System.EventHandler(this.LeaveForm_Load);
            this.Resize += new System.EventHandler(this.LeaveForm_Resize);
            this.Name = "LeaveForm";
            this.Text = "請假申請";
        }
    }
}
