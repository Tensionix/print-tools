using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace Audion.Print;

public static class DefaultPrinter
{
    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool GetDefaultPrinter(StringBuilder? buffer, ref int size);
    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool SetDefaultPrinter(string name);
    public static string Current()
    {
        int n = 0; GetDefaultPrinter(null, ref n);
        if (n <= 0) return "";
        var name = new StringBuilder(n);
        return GetDefaultPrinter(name, ref n) ? name.ToString() : "";
    }
    public static async Task Choose(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || !(await QueueInfo.Read()).Any(x => x.Active && x.Name == name))
            throw new InvalidOperationException("Устройство больше не доступно. Обновите список.");
        if (!SetDefaultPrinter(name)) throw new Win32Exception(Marshal.GetLastWin32Error());
        if (!Current().Equals(name, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Windows не подтвердила изменение принтера по умолчанию.");
    }
}