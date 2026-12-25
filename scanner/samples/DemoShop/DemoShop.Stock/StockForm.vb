Imports System.IO.Ports

Public Class StockForm

    Private Sub StockForm_Load(ByVal sender As Object, ByVal e As EventArgs) Handles MyBase.Load
        gridStock.DataSource = LoadStock("")
    End Sub

    ' 一個方法處理兩個按鈕
    Private Sub Adjust_Click(ByVal sender As Object, ByVal e As EventArgs) Handles btnAdd.Click, btnSubtract.Click
        Dim sql As String = "UPDATE STOCK SET QTY = QTY + :qty "
        sql &= "WHERE ITEM_NO = :itemNo"
        ExecuteSql(sql)
    End Sub

    Private Sub btnClose_Click(ByVal sender As Object, ByVal e As EventArgs) Handles btnCloseDay.Click
        Using cmd As New OracleCommand()
            With cmd
                .CommandType = CommandType.StoredProcedure
                .CommandText = "PKG_STOCK.CLOSE_DAY"
                .ExecuteNonQuery()
            End With
        End Using
    End Sub

    Private Sub gridStock_CellDoubleClick(ByVal sender As Object, ByVal e As DataGridViewCellEventArgs) Handles gridStock.CellDoubleClick
        ' VB 可以不用 New 就直接開啟表單
        StockDetailForm.ShowDialog()
    End Sub

    Private Sub btnScan_Click(ByVal sender As Object, ByVal e As EventArgs) Handles btnScan.Click
        Dim port As New SerialPort("COM1", 9600)
        port.Open()
    End Sub

End Class
