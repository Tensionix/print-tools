using System.Runtime.InteropServices;
using System.Text;

namespace Audion.Print;

public record Bin(int Id, string Name);
public record Form(int Id, string Name, double Width, double Height);
public record Probe(string Name, Bin[] Bins, Form[] Forms, Form? Requested, double[] Physical,
                    double[] Printable, double[] Origin, bool Match, string? Error)
{
    // Inspection uses a private DEVMODE. Only ShowProperties opens the standard Windows dialog.
    const string Spool = "winspool.drv", Gdi = "gdi32.dll";
    [DllImport(Spool, CharSet = CharSet.Unicode)] static extern int DeviceCapabilities(string name, string? port, short what, IntPtr data, IntPtr mode);
    [DllImport(Spool, CharSet = CharSet.Unicode, SetLastError = true)] static extern bool OpenPrinter(string name, out IntPtr handle, IntPtr defaults);
    [DllImport(Spool)] static extern bool ClosePrinter(IntPtr handle);
    [DllImport(Spool, CharSet = CharSet.Unicode)] static extern int DocumentProperties(IntPtr window, IntPtr handle, string name, IntPtr output, IntPtr input, int flags);
    [DllImport(Spool, SetLastError = true)] static extern bool PrinterProperties(IntPtr owner, IntPtr printer);
    public static void ShowProperties(IntPtr owner, string name)
    {
        if (!OpenPrinter(name, out var handle, 0)) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        try
        {
            if (!PrinterProperties(owner, handle)) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        }
        finally { ClosePrinter(handle); }
    }
    [DllImport(Gdi, CharSet = CharSet.Unicode)] static extern IntPtr CreateIC(string driver, string name, string? output, IntPtr mode);
    [DllImport(Gdi)] static extern int GetDeviceCaps(IntPtr dc, int what);
    [DllImport(Gdi)] static extern bool DeleteDC(IntPtr dc);

    static byte[] Read(string name, short what, int stride)
    {
        int count = DeviceCapabilities(name, null, what, 0, 0);
        if (count <= 0 || count > 65535) throw new IOException("Данные устройства недоступны");
        var mem = Marshal.AllocHGlobal(65536 * stride);
        try
        {
            if (DeviceCapabilities(name, null, what, mem, 0) != count) throw new IOException("Изменился список форматов");
            var bytes = new byte[count * stride];
            Marshal.Copy(mem, bytes, 0, bytes.Length);
            return bytes;
        }
        finally { Marshal.FreeHGlobal(mem); }
    }
    internal static double[] Area(string name, Form form, bool custom, bool landscape = false)
    {
        if (!OpenPrinter(name, out var handle, 0)) throw new IOException("Не удалось прочитать очередь");
        try
        {
            int bytes = DocumentProperties(0, handle, name, 0, 0, 0);
            if (bytes < 220) throw new IOException("DEVMODE недоступен");
            var data = Marshal.AllocHGlobal(bytes);
            var dest = Marshal.AllocHGlobal(bytes);
            try
            {
                if (DocumentProperties(0, handle, name, data, 0, 2) != 1) throw new IOException("Не удалось прочитать режим");
                int flags = (Marshal.ReadInt32(data, 72) & ~0x1000f) | 3;
                Marshal.WriteInt16(data, 76, (short)(landscape ? 2 : 1));
                Marshal.WriteInt16(data, 78, checked((short)form.Id));
                if (custom)
                {
                    flags |= 12;
                    Marshal.WriteInt16(data, 80, checked((short)Math.Round(form.Height * 10)));
                    Marshal.WriteInt16(data, 82, checked((short)Math.Round(form.Width * 10)));
                }
                Marshal.WriteInt32(data, 72, flags);
                if (DocumentProperties(0, handle, name, dest, data, 10) != 1) throw new IOException("Формат отклонён");
                var dc = CreateIC("WINSPOOL", name, null, dest);
                if (dc == 0) throw new IOException("Геометрия недоступна");
                try
                {
                    int[] ids = [110, 111, 8, 10, 112, 113];
                    return ids.Select((id, i) => Math.Round(GetDeviceCaps(dc, id) * 25.4 / GetDeviceCaps(dc, 88 + 2 * (i % 2)), 2)).ToArray();
                }
                finally { DeleteDC(dc); }
            }
            finally { Marshal.FreeHGlobal(data); Marshal.FreeHGlobal(dest); }
        }
        finally { ClosePrinter(handle); }
    }
    static string Label(byte[] data, int i, int size) => Encoding.Unicode.GetString(data, i * size, size).Split('\0')[0].Trim();
    static Bin[] ReadBins(string name)
    {
        var bi = Read(name, 6, 2); var bn = Read(name, 12, 48);
        if (bi.Length / 2 != bn.Length / 48) throw new IOException("Изменился список лотков");
        return Enumerable.Range(0, bi.Length / 2).Select(i => new Bin(BitConverter.ToUInt16(bi, i * 2), Label(bn, i, 48))).ToArray();
    }
    static Form[] ReadForms(string name)
    {
        var fi = Read(name, 2, 2); var fn = Read(name, 16, 128); var fs = Read(name, 3, 8);
        if (fi.Length / 2 != fn.Length / 128 || fi.Length / 2 != fs.Length / 8) throw new IOException("Изменился список форматов");
        return Enumerable.Range(0, fi.Length / 2).Select(i => new Form(BitConverter.ToUInt16(fi, i * 2), Label(fn, i, 128),
            BitConverter.ToInt32(fs, i * 8) / 10d, BitConverter.ToInt32(fs, i * 8 + 4) / 10d)).ToArray();
    }
    internal static PrinterOptions Options(string name)
    {
        Bin[] bins = []; Form[] forms = [];
        try { bins = ReadBins(name); } catch (IOException) { }
        try { forms = ReadForms(name); } catch (IOException) { }
        return new(forms, bins, DeviceCapabilities(name, null, 7, 0, 0) == 1, DeviceCapabilities(name, null, 32, 0, 0) == 1,
            forms.Length == 0 || bins.Length == 0 ? "Часть параметров драйвера недоступна." : null);
    }
    internal static PrinterOptions ForQueue(QueueInfo queue)
    {
        var options=Options(queue.Name);
        if(!queue.Driver.Contains("Kyocera",StringComparison.OrdinalIgnoreCase))return options;
        try
        {
            var indices=new Dictionary<string,int>();
            var advanced=KyoceraTicket.Options(queue.Name,indices);
            return options with {Advanced=advanced,Paper=KyoceraPaper.Read(queue,indices)};
        }
        catch(Exception e) {return options with {Error="Не удалось получить расширенные параметры Kyocera. "+e.Message};}
    }
    public static Probe Inspect(string name, Form? custom = null)
    {
        try
        {
            var bins = ReadBins(name);
            var forms = ReadForms(name);
            var target = custom ?? forms.First(f => f.Name == "A1");
            var mm = Area(name, target, custom != null);
            bool match = Math.Abs(target.Width - mm[0]) < .2 && Math.Abs(target.Height - mm[1]) < .2;
            return new(name, bins, forms, target, mm[..2], mm[2..4], mm[4..], match, null);
        }
        catch (Exception e) { return new(name, [], [], null, [], [], [], false, e.Message); }
    }
    public (decimal Left,decimal Right) StandardMargins(int nominal)
    {
        var label = nominal switch { 610 => "Arch D", 914 => "Arch E", 1067 => "Arch E1", _ => throw new ArgumentException("Нет опорного формата.") };
        var paper = Forms.FirstOrDefault(x => x.Name == label) ?? throw new IOException("Нет опорного формата " + label);
        var mm = Area(Name, paper, false, nominal == 1067);
        if (Math.Abs(mm[0] - (nominal == 1067 ? paper.Height : paper.Width)) > .2 || mm[2] <= 0 || mm[2] > mm[0] || mm[4] < 0 || mm[4] + mm[2] > mm[0] + .05)
            throw new IOException("Не удалось проверить поля " + label);
        decimal left=(decimal)mm[4];
        return (left,Math.Max(0,(decimal)mm[0]-(decimal)mm[2]-left));
    }
    public record WidthCheck(int RollMm, string Form, bool Landscape, double Requested, double? Physical,
        double? Printable, double? Left, double? Right, string? Error)
    {
        public decimal? SingleMm=>Physical is double w && Printable is double p && Left is double l && Right is double r
            ? Math.Min(Math.Floor((decimal)p),Roll.Printable((decimal)w,(decimal)l+(decimal)r)) : null;
        public decimal? PairMm=>2*SingleMm;
    }
    public WidthCheck[] Widths()
    {
        WidthCheck Measure(int stock, Form? form, bool landscape = false)
        {
            double expected = landscape ? form?.Height ?? 0 : form?.Width ?? 0;
            try
            {
                if (form == null) throw new IOException(Error ?? "Нет подходящего формата.");
                var mm = Area(Name, form, false, landscape);
                if (Math.Abs(mm[0] - expected) > .2 || Math.Abs(mm[1] - (landscape ? form.Width : form.Height)) > .2)
                    throw new IOException("Драйвер подменил формат.");
                if (mm[2] <= 0 || mm[2] > mm[0] || mm[4] < 0 || mm[2] + mm[4] > mm[0] + .05)
                    throw new IOException("Не удалось согласовать поля.");
                return new(stock, form.Name, landscape, expected, mm[0], mm[2], mm[4], Math.Round(mm[0] - mm[2] - mm[4], 2), null);
            }
            catch (Exception e) { return new(stock, form?.Name ?? "—", landscape, expected, null, null, null, null, e.Message); }
        }
        // Standard sizes only. Oversize asks for wider media to add the margins.
        Form? Arch(string label) => Forms.FirstOrDefault(f => f.Name == label);
        var widths = new List<WidthCheck> { Measure(610, Arch("Arch D")), Measure(914, Arch("Arch E")), Measure(1067, Arch("Arch E1"), true) };
        foreach (var f in Forms.Where(f => f.Id is >= 1000 and < 1100 && (f.Width is >= 910 and <= 914.4 || f.Width is >= 1060 and <= 1066.8))
            .OrderBy(f => f.Width).DistinctBy(f => f.Width))
            widths.Add(Measure(f.Width < 1000 ? 914 : 1067, f));
        return widths.ToArray();
    }
    public static Probe[] Both(Form? custom = null) => [Inspect("HP 7100 L", custom), Inspect("HP 7100 R", custom)];
}
