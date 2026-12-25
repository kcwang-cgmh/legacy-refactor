using System;
using System.Drawing;
using System.Windows.Forms;

namespace LeaveDemo
{
    public partial class ApproveForm : Form
    {
        public ApproveForm()
        {
            InitializeComponent();
        }

        private void ApproveForm_Load(object sender, EventArgs e)
        {
            RefreshList();
            timerRefresh.Start();
        }

        private void Decide_Click(object sender, EventArgs e)
        {
            if (gridPending.CurrentRow == null) return;
            string leaveNo = (string)gridPending.CurrentRow.Cells["LEAVE_NO"].Value;
            string status = (string)((Button)sender).Tag;

            if ((string)gridPending.CurrentRow.Cells["EMP_NO"].Value == Session.EmpNo && Session.Level < 9)
            {
                MessageBox.Show("不能核准自己的假單");
                return;
            }

            LeaveDao.SetStatus(leaveNo, status);
            if (status == "20") LeaveDao.Deduct(leaveNo);
            RefreshList();
        }

        private void gridPending_CellFormatting(object sender, DataGridViewCellFormattingEventArgs e)
        {
            var applied = (DateTime)gridPending.Rows[e.RowIndex].Cells["APPLY_DATE"].Value;
            if ((DateTime.Now - applied).TotalDays > 7) e.CellStyle.BackColor = Color.MistyRose;
        }

        private void timerRefresh_Tick(object sender, EventArgs e)
        {
            RefreshList();
        }

        private void RefreshList()
        {
            gridPending.DataSource = LeaveDao.QueryPending(Session.DeptNo);
        }
    }
}
