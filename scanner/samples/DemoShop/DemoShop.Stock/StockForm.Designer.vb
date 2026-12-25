Partial Class StockForm
    Inherits System.Windows.Forms.Form

    Private Sub InitializeComponent()
        Me.btnAdd = New System.Windows.Forms.Button()
        Me.btnSubtract = New System.Windows.Forms.Button()
        Me.btnCloseDay = New System.Windows.Forms.Button()
        Me.btnScan = New System.Windows.Forms.Button()
        Me.gridStock = New System.Windows.Forms.DataGridView()
        Me.btnAdd.Name = "btnAdd"
        Me.btnAdd.Text = "入庫"
        Me.btnSubtract.Name = "btnSubtract"
        Me.btnSubtract.Text = "出庫"
        Me.btnCloseDay.Name = "btnCloseDay"
        Me.btnCloseDay.Text = "日結"
        Me.btnScan.Name = "btnScan"
        Me.btnScan.Text = "掃描條碼"
        Me.gridStock.Name = "gridStock"
        Me.Name = "StockForm"
        Me.Text = "庫存管理"
    End Sub

    Friend WithEvents btnAdd As System.Windows.Forms.Button
    Friend WithEvents btnSubtract As System.Windows.Forms.Button
    Friend WithEvents btnCloseDay As System.Windows.Forms.Button
    Friend WithEvents btnScan As System.Windows.Forms.Button
    Friend WithEvents gridStock As System.Windows.Forms.DataGridView
End Class
