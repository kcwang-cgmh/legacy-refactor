using System.Windows.Forms;

namespace DemoShop
{
    // 沒有加進專案檔的備份檔，不應該被當成功能
    public class OrderFormOld : Form
    {
        private void Save()
        {
            DbHelper.Execute("DELETE FROM ORDERS_OLD");
        }
    }
}
