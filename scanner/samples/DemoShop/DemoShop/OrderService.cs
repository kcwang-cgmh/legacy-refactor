using System.Data;

namespace DemoShop
{
    public class OrderService
    {
        private readonly OrderDao dao = new OrderDao();

        public DataTable Query(string orderNo, bool onlyOpen)
        {
            return dao.Query(orderNo, onlyOpen);
        }

        public void Save(string orderNo, decimal amount)
        {
            dao.Save(orderNo, amount);
            dao.WriteLog(orderNo);
        }

        public void Approve(string orderNo)
        {
            DbHelper.RunProcedure("PKG_ORDER.APPROVE", orderNo);
        }
    }
}
