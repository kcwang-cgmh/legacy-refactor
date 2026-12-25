Module StockModule

    Public Function LoadStock(ByVal itemNo As String) As DataTable
        Dim sql As String = "SELECT ITEM_NO, QTY FROM STOCK"
        If itemNo <> "" Then
            sql = sql & " WHERE ITEM_NO = '" & itemNo & "'"
        End If
        Return RunQuery(sql)
    End Function

    Public Function RunQuery(ByVal sql As String) As DataTable
        Return Nothing
    End Function

    Public Sub ExecuteSql(ByVal sql As String)
    End Sub

End Module
