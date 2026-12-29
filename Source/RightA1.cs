using System.Runtime.InteropServices;
using System.Security.Cryptography;
using SkiaSharp;

namespace Audion.Print;

internal static class RightA1
{
    const string Right = "HP 7100 R";
    static string Root => ControlA1.Root;
    static string Guard => Path.Combine(Root, "02-A1-R-1067.once");
    internal record Check(string Id, string Queue, string Digest, string Profile, HpMedia Roll, Bin Bin, string Image, MapReport Session, string? PaperMode = null,string? Quality=null);
    static async Task<(HpMedia roll, Bin bin, byte[] mode, int form)> Inspect(Box bounds, string queue, int? slot, string? paperMode,string? quality)
    {
        if (queue is not ("HP 7100 L" or Right) || (slot == null) != (paperMode == null) || slot is < 1 or > 3)
            throw new IOException("Неверное назначение подачи.");
        var q = (await QueueInfo.Read()).Single(x => x.Name == queue);
        if (!q.Active || q.Unavailable || q.Status != "Normal" || q.Jobs.Length > 0 || !q.Driver.Contains("HP DesignJet"))
            throw new IOException($"Проверь очередь {queue}.");
        var p = Probe.Inspect(queue);
        ControlA1.CheckArea(bounds, p);
        var media = await HpMedia.Read(q);
        var roll = slot == null ? HpMedia.Preferred(media, 1067, "Бумага с покрытием", 584, .841m)
            : media.SingleOrDefault(r => r.Slot == slot);
        if (roll is not { MaxMm: >= 584, Metres: >= .841m })
            throw new IOException("На выбранном рулоне нет подтверждённого запаса для A1.");
        var (bin, mode) = Configure(q, p, roll, paperMode,quality);
        return (roll, bin, mode, p.Requested!.Id);
    }
    static (Bin, byte[]) Configure(QueueInfo q, Probe p, HpMedia roll, string? paperMode,string? quality=null)
    {
        var bin = p.Bins.Single(x => x.Name == $"Рулон {roll.Slot}");
        int form = p.Requested!.Id;
        var driver = new DriverProfiles(q);
        var mode = driver.SingleA1(form, bin.Id);
        if (paperMode == null) return (bin, mode);
        using var ticket = new HpTicket(q.Name);
        return (bin, ticket.Apply(driver, mode, roll.Slot, bin.Id, paperMode, form,quality));
    }
    public static async Task<object> TestModes()
    {
        var result = new List<string>();
        foreach (var q in (await QueueInfo.Read()).Where(q => q.Name is Right or "HP 7100 L"))
        {
            var p = Probe.Inspect(q.Name);
            foreach (var roll in await HpMedia.Read(q))
            foreach (string paper in Roll.DriverPapers.Skip(1))
            {
                var (bin, _) = Configure(q, p, roll, paper);
                result.Add($"{q.Name} · {bin.Id} · {paper}");
            }
        }
        if (result.Count == 0) throw new IOException("Нет показаний HP.");
        return new { passed = result.Count, result };
    }
    static string Hash(byte[] data) => Convert.ToHexString(SHA256.HashData(data));
    public static async Task<Check> Prepare(string queue = Right, int? slot = null, string? paperMode = null,string? quality=null)
    {
        string id = Guid.NewGuid().ToString("N"), folder = Path.Combine(Root, id);
        Directory.CreateDirectory(folder);
        using var gate = new FileStream(Path.Combine(Root, "run.lock"), FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
        var source = ControlSource.Capture(folder);
        var (roll, bin, mode, form) = await Inspect(source.Sheet.Bounds, queue, slot, paperMode,quality);
        var session = await MapInfoSession.Run(folder, form, null, queue, source.PathName);
        var bytes = File.ReadAllBytes(Path.Combine(folder, "page.png"));
        var check = new Check(id, queue, source.Digest, Hash(mode), roll, bin, Hash(bytes), session, paperMode,quality);
        Materials.Save(Path.Combine(folder, "right.json"), check);
        return check;
    }

    const string Gdi = "gdi32.dll";
    [DllImport(Gdi, CharSet = CharSet.Unicode)] static extern IntPtr CreateDC(string driver, string name, string? output, byte[] devmode);
    [DllImport(Gdi)] static extern bool DeleteDC(IntPtr dc);
    [DllImport(Gdi)] static extern int GetDeviceCaps(IntPtr dc, int index);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct Doc { public int Size; public string Name; public IntPtr Output, Type; public int Flags; }
    [DllImport(Gdi, CharSet = CharSet.Unicode)] static extern int StartDoc(IntPtr dc, ref Doc doc);
    [DllImport(Gdi)] static extern int StartPage(IntPtr dc);
    [DllImport(Gdi)] static extern int AbortDoc(IntPtr dc);
    [DllImport(Gdi)] static extern int EndPage(IntPtr dc);
    [DllImport(Gdi)] static extern int EndDoc(IntPtr dc);
    [DllImport(Gdi)] static extern int StretchDIBits(IntPtr dc, int x, int y, int w, int h, int sx, int sy, int sw, int sh,
        IntPtr pixels, int[] header, int usage, int rop);
    [DllImport("winspool.drv", CharSet = CharSet.Unicode)] static extern bool OpenPrinter(string name, out IntPtr printer, IntPtr options);
    [DllImport("winspool.drv")] static extern bool ClosePrinter(IntPtr printer);
    [DllImport("winspool.drv", CharSet = CharSet.Unicode)] static extern bool GetJob(IntPtr printer, int job, int level, IntPtr data, int size, out int needed);

    // JOB_INFO_2W on x64. Read the job's own DEVMODE while it is still in the spooler.
    static byte[]? JobMode(string queue, int job)
    {
        if (IntPtr.Size != 8 || !OpenPrinter(queue, out var p, 0)) return null;
        try
        {
            GetJob(p, job, 2, 0, 0, out int size);
            if (size is < 160 or > 8388608) return null;
            var memory = Marshal.AllocHGlobal(size);
            try
            {
                if (!GetJob(p, job, 2, memory, size, out _) || Marshal.ReadInt32(memory) != job) return null;
                // JobId, padding, nine string pointers, then pDevMode.
                var mode = Marshal.ReadIntPtr(memory, 80);
                if (mode < memory || mode > memory + size - 90 || (Marshal.ReadInt32(mode, 72) & 0x200) == 0) return null;
                int length = (ushort)Marshal.ReadInt16(mode,68) + (ushort)Marshal.ReadInt16(mode,70);
                if (length < 102 || mode > memory + size - length) return null;
                var data = new byte[length];
                Marshal.Copy(mode,data,0,length);
                return data;
            }
            finally { Marshal.FreeHGlobal(memory); }
        }
        finally { ClosePrinter(p); }
    }

    static Box Measure(SKBitmap page)
    {
        if (page is not { Width: 7016, Height: 9933, ColorType: SKColorType.Bgra8888, RowBytes: 28064 } ||
            page.AlphaType != SKAlphaType.Opaque) throw new IOException("Нужна непрозрачная страница A1 300 DPI.");
        var pixels = MemoryMarshal.Cast<byte, uint>(page.GetPixelSpan());
        int left = page.Width, top = page.Height, right = 0, bottom = 0;
        for (int y = 0; y < page.Height; y++)
        {
            var line = pixels.Slice(y * page.Width, page.Width);
            int a = line.IndexOfAnyExcept(0xffffffffu);
            if (a < 0) continue;
            left = Math.Min(left, a);
            right = Math.Max(right, line.LastIndexOfAnyExcept(0xffffffffu));
            top = Math.Min(top, y);
            bottom = y;
        }
        static decimal Mm(int n) => Math.Round(n * 25.4m / 300, 2);
        var frame = new Box(Mm(left), Mm(top), Mm(right), Mm(bottom));
        if (Math.Abs(frame.X - 10) > .6m || Math.Abs(frame.Y - 10) > .6m ||
            Math.Abs(frame.Right - 500) > .6m || Math.Abs(frame.Bottom - 680) > .6m)
            throw new IOException("Неверные размеры рамки " + frame);
        return frame;
    }

    public static async Task<object> Output(string token, bool send, Check? approved = null)
    {
        string id = Guid.ParseExact(token, "N").ToString("N"), folder = Path.Combine(Root, id);
        using var gate = new FileStream(Path.Combine(Root, "run.lock"), FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);

        var check = Materials.Read<Check?>(Path.Combine(folder, "right.json"), null) ?? throw new IOException("Нужна проверка R.");
        var bytes = File.ReadAllBytes(Path.Combine(folder, "page.png"));
        string queue = check.Queue;
        bool custom = check.PaperMode != null;
        string guard = custom ? Path.Combine(folder, "feed.once") : Guard;
        if (send && File.Exists(guard)) throw new IOException("Попытка уже зарегистрирована. Проверь очередь.");
        if (send && (Program.Shot != null || (custom || approved != null) && approved != check))
            throw new IOException("Требуется подтверждение задания в окне пробы.");
        if (check.Id != id || !custom && queue != Right || Hash(bytes) != check.Image)
            throw new IOException("Изменился лист.");
        using var page = SKBitmap.Decode(bytes) ?? throw new IOException("Нет страницы.");
        var frame = Measure(page);
        var source = ControlSource.Capture();
        var (roll, bin, mode, form) = await Inspect(source.Sheet.Bounds, queue, custom ? check.Roll.Slot : null, check.PaperMode,check.Quality);
        if ((roll with { Active = check.Roll.Active }) != check.Roll || bin != check.Bin || check.Digest != source.Digest || Hash(mode) != check.Profile)
            throw new IOException("Изменились гнездо, профиль или исходные данные.");
        var dc = CreateDC("WINSPOOL", queue, null, mode);
        if (dc == 0) throw new IOException("Нет контекста печати.");
        bool active = false;
        try
        {
            int Cap(int n) => GetDeviceCaps(dc, n);
            int dx = Cap(88), dy = Cap(90), ox = Cap(112), oy = Cap(113);
            int w = (int)Math.Round(594 * dx / 25.4), h = (int)Math.Round(841 * dy / 25.4);
            if (dx <= 0 || dy <= 0 || Math.Abs(Cap(110) - w) > dx / 100 || Math.Abs(Cap(111) - h) > dy / 100 ||
                ox < 0 || oy < 0 || ox * 25.4 / dx > 6 || oy * 25.4 / dy > 6 ||
                (ox + Cap(8)) * 25.4 / dx < 588 || (oy + Cap(10)) * 25.4 / dy < 835)
                throw new IOException("Драйвер изменил размер или поля листа.");
            var proof = new { id, queue, source.PathName,source.Sheet.Layout,roll,bin,check.PaperMode,check.Quality,form, frame, dx, dy, ox, oy, w, h };
            if (!send) return proof;
            var doc = new Doc { Size = Marshal.SizeOf<Doc>(), Name = Path.GetFileName(source.PathName) };
            ControlA1.Claim(guard, id);
            var log = Path.Combine(folder, "right-output.json");
            Materials.Save(log, new { at = DateTime.Now, proof, state = "Передаётся" });
            int job = StartDoc(dc, ref doc);
            if (job <= 0) throw new IOException("StartDoc. Проверь очередь, повтор запрещён.");
            active = true;
            var jobMode = JobMode(queue,job) ?? throw new IOException("Не удалось прочитать настройки задания Windows.");
            int jobBin = BitConverter.ToInt16(jobMode,88);
            if (check.PaperMode != null)
            {
                using var ticket = new HpTicket(queue);
                ticket.Verify(jobMode,roll.Slot,bin.Id,check.PaperMode,form);
            }
            Materials.Save(log, new { at = DateTime.Now, proof, job, jobBin, state = "Создано задание" });
            if (jobBin != bin.Id) throw new IOException($"Очередь не подтвердила источник. Код {jobBin}. Вывод отменён.");
            if (StartPage(dc) <= 0) throw new IOException("Ошибка StartPage.");
            // Top-down BGRX. Map the whole sheet in physical units, clipping only blank margins.
            int[] header = [40, page.Width, -page.Height, 0x00200001, 0, 0, 0, 0, 0, 0];
            int rows = StretchDIBits(dc, -ox, -oy, w, h, 0, 0, page.Width, page.Height, page.GetPixels(), header, 0, 0x00cc0020);
            GC.KeepAlive(page);
            if (rows <= 0 || EndPage(dc) <= 0) throw new IOException("Ошибка вывода страницы. Проверь очередь.");
            active = false;
            if (EndDoc(dc) <= 0) throw new IOException("Статус неизвестен. Не повторять.");
            var result = new { at = DateTime.Now, proof, job, jobBin, rows, state = "Передано в Windows" };
            Materials.Save(log, result);
            return result;
        }
        finally
        {
            if (active) AbortDoc(dc);
            DeleteDC(dc);
        }
    }
}