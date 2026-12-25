using System;
using System.Windows.Forms;

namespace LeaveDemo
{
    public partial class LeaveForm : Form
    {
        public LeaveForm()
        {
            InitializeComponent();
        }

        private void LeaveForm_Load(object sender, EventArgs e)
        {
            txtEmpNo.Text = Session.EmpNo;
            txtEmpNo.ReadOnly = Session.Level < 3;
            btnApprove.Visible = Session.Level >= 5;
            RefreshList();
        }

        private void txtEmpNo_KeyPress(object sender, KeyPressEventArgs e)
        {
            if (!char.IsControl(e.KeyChar) && !char.IsDigit(e.KeyChar)) e.Handled = true;
        }

        private void cboType_SelectedIndexChanged(object sender, EventArgs e)
        {
            chkProof.Enabled = cboType.Text == "病假";
            if (!chkProof.Enabled) chkProof.Checked = false;
        }

        private void btnApply_Click(object sender, EventArgs e)
        {
            string error = LeaveRules.Check(cboType.Text, dtpFrom.Value.Date, dtpTo.Value.Date, chkProof.Checked);
            if (error != null)
            {
                MessageBox.Show(error);
                return;
            }
            if (cboType.Text == "特休" && LeaveDao.GetRemainHours(txtEmpNo.Text) < numHours.Value) return;

            string leaveNo = LeaveDao.Insert(txtEmpNo.Text, cboType.Text, dtpFrom.Value.Date, dtpTo.Value.Date, numHours.Value, txtReason.Text);
            Mailer.NotifyManager(Session.DeptNo, leaveNo);
            RefreshList();
        }

        // 只有主管可以刪除
        private void btnDelete_Click(object sender, EventArgs e)
        {
            if (MessageBox.Show("確定要刪除嗎？", "刪除", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
            LeaveDao.Delete((string)gridLeaves.CurrentRow.Cells["LEAVE_NO"].Value);
            RefreshList();
        }

        private void gridLeaves_SelectionChanged(object sender, EventArgs e)
        {
            btnDelete.Enabled = gridLeaves.CurrentRow != null && (string)gridLeaves.CurrentRow.Cells["STATUS"].Value == "10";
        }

        private void btnApprove_Click(object sender, EventArgs e)
        {
            using (var form = new ApproveForm()) form.ShowDialog();
            RefreshList();
        }

        private void LeaveForm_Resize(object sender, EventArgs e)
        {
            gridLeaves.Width = ClientSize.Width - 20;
        }

        private void RefreshList()
        {
            gridLeaves.DataSource = LeaveDao.QueryMine(txtEmpNo.Text);
        }
    }
}
