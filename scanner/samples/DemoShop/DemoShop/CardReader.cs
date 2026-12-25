using System.Runtime.InteropServices;
using System.Text;

namespace DemoShop
{
    public static class CardReader
    {
        [DllImport("DemoCardReader.dll")]
        private static extern int ReadCard(StringBuilder buffer, int size);

        public static string ReadCustomerNo()
        {
            var buffer = new StringBuilder(32);
            ReadCard(buffer, buffer.Capacity);
            return buffer.ToString();
        }
    }
}
