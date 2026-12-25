namespace DemoShop
{
    partial class OrderForm
    {
        private void InitializeComponent()
        {
            this.txtOrderNo = new System.Windows.Forms.TextBox();
            this.txtCustomer = new System.Windows.Forms.TextBox();
            this.numAmount = new System.Windows.Forms.NumericUpDown();
            this.chkOnlyOpen = new System.Windows.Forms.CheckBox();
            this.btnQuery = new System.Windows.Forms.Button();
            this.btnApprove = new System.Windows.Forms.Button();
            this.btnPrint = new System.Windows.Forms.Button();
            this.btnReadCard = new System.Windows.Forms.Button();
            this.gridOrders = new System.Windows.Forms.DataGridView();
            this.colOrderNo = new System.Windows.Forms.DataGridViewTextBoxColumn();
            this.colStatus = new System.Windows.Forms.DataGridViewComboBoxColumn();
            this.txtOrderNo.Name = "txtOrderNo";
            this.txtCustomer.Name = "txtCustomer";
            this.numAmount.Name = "numAmount";
            this.chkOnlyOpen.Name = "chkOnlyOpen";
            this.chkOnlyOpen.Text = "只看未結案";
            this.btnQuery.Name = "btnQuery";
            this.btnQuery.Text = "查詢";
            this.btnQuery.Click += new System.EventHandler(this.btnQuery_Click);
            this.btnApprove.Name = "btnApprove";
            this.btnApprove.Text = "核准";
            this.btnPrint.Name = "btnPrint";
            this.btnPrint.Text = "列印";
            this.btnPrint.Click += new System.EventHandler(this.btnPrint_Click);
            this.btnReadCard.Name = "btnReadCard";
            this.btnReadCard.Text = "讀會員卡";
            this.btnReadCard.Click += new System.EventHandler(this.btnReadCard_Click);
            this.gridOrders.Columns.AddRange(new System.Windows.Forms.DataGridViewColumn[] { this.colOrderNo, this.colStatus });
            this.gridOrders.Name = "gridOrders";
            this.colOrderNo.DataPropertyName = "ORDER_NO";
            this.colOrderNo.Frozen = true;
            this.colOrderNo.HeaderText = "訂單編號";
            this.colStatus.DataPropertyName = "STATUS";
            this.colStatus.HeaderText = "狀態";
            this.Name = "OrderForm";
            this.Text = "訂單維護";
        }

        private System.Windows.Forms.TextBox txtOrderNo;
        private System.Windows.Forms.TextBox txtCustomer;
        private System.Windows.Forms.NumericUpDown numAmount;
        private System.Windows.Forms.CheckBox chkOnlyOpen;
        private System.Windows.Forms.Button btnQuery;
        private System.Windows.Forms.Button btnApprove;
        private System.Windows.Forms.Button btnPrint;
        private System.Windows.Forms.Button btnReadCard;
        private System.Windows.Forms.DataGridView gridOrders;
        private System.Windows.Forms.DataGridViewTextBoxColumn colOrderNo;
        private System.Windows.Forms.DataGridViewComboBoxColumn colStatus;
    }
}
