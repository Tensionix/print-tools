using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Audion.Print;

public record DriverBook(Dictionary<string, byte[]> Presets, string? Preferred = null, byte[]? Previous = null,
    Dictionary<string,Dictionary<string,Dictionary<string,string>>>? Jobs=null)
{
    public DriverBook Save(string name, byte[] value) => this with { Presets = new(Presets) { [name] = value } };
    public DriverBook Prefer(string? name) => name == null || Presets.ContainsKey(name) ? this with { Preferred = name } : throw new ArgumentException("Выберите пресет.");
    public Dictionary<string,string>? Job(string? name,string format) =>
        name==null ? null : Jobs?.GetValueOrDefault(name)?.GetValueOrDefault(format);
    public DriverBook SaveJob(string name,byte[] data,string format,Dictionary<string,string> values)
    {
        var jobs=new Dictionary<string,Dictionary<string,Dictionary<string,string>>>(Jobs??new());
        var byType=new Dictionary<string,Dictionary<string,string>>(jobs.GetValueOrDefault(name)??new());
        byType[format]=values.Where(p=>p.Key is not ("Страницы" or "Отчёты" or "Слайды" or "Листы" or "Листы книги"))
            .ToDictionary(p=>p.Key,p=>p.Value);
        jobs[name]=byType;
        return Save(name,data) with {Jobs=jobs};
    }
    public DriverBook Rename(string from,string to)
    {
        if(!Presets.ContainsKey(from) || Presets.ContainsKey(to))throw new ArgumentException("Проверь имя пресета.");
        var presets=new Dictionary<string,byte[]>(Presets);
        presets[to]=presets[from];presets.Remove(from);
        var jobs=new Dictionary<string,Dictionary<string,Dictionary<string,string>>>(Jobs??new());
        if(jobs.Remove(from,out var value))jobs[to]=value;
        return this with {Presets=presets,Jobs=jobs,Preferred=Preferred==from?to:Preferred};
    }
    public DriverBook Remember(byte[] current) => this with { Previous = Previous ?? current };
}

// No print job is created. Level 9 is scoped to the signed-in user.
public sealed partial class DriverProfiles(QueueInfo device)
{
    const string Spool = "winspool.drv";
    [DllImport(Spool, CharSet = CharSet.Unicode, SetLastError = true)] static extern bool OpenPrinter(string name, out IntPtr printer, IntPtr defaults);
    [DllImport(Spool)] static extern bool ClosePrinter(IntPtr printer);
    [DllImport(Spool, CharSet = CharSet.Unicode)] static extern int DocumentProperties(IntPtr owner, IntPtr printer, string name, IntPtr output, IntPtr input, int mode);
    [DllImport(Spool, CharSet = CharSet.Unicode, SetLastError = true)] static extern bool SetPrinter(IntPtr printer, int level, ref IntPtr mode, int command);
    [DllImport(Spool, CharSet = CharSet.Unicode, SetLastError = true)] static extern bool GetPrinter(IntPtr printer, int level, IntPtr buffer, int size, out int needed);
    const int Out = 2, Prompt = 4, In = 8;
    readonly string name = device.Name;
    readonly byte[] identity = SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\0', Environment.MachineName, device.Name, device.Driver, device.Version, device.Port)));
    string FileName => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Audion Print Tools", "Drivers", Convert.ToHexString(identity) + ".dat");
    public DriverBook Read()
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        if (!File.Exists(FileName)) return new(new());
        var bytes = ProtectedData.Unprotect(Materials.Read<byte[]>(FileName, []), identity, DataProtectionScope.CurrentUser);
        return JsonSerializer.Deserialize<DriverBook>(bytes) ?? throw new InvalidDataException("Не удалось прочитать пресеты.");
    }
    public void Write(DriverBook book)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        Materials.Save(FileName, ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(book), identity, DataProtectionScope.CurrentUser));
    }
    public async Task CheckQueue()
    {
        var live = (await QueueInfo.Read()).FirstOrDefault(q => q.Name == name);
        if (live is not { Active: true } || live.Driver != device.Driver || live.Version != device.Version || live.Port != device.Port)
            throw new InvalidOperationException("Очередь недоступна или драйвер изменился. Обновите устройства.");
    }
    T Open<T>(Func<IntPtr, T> action)
    {
        if (!OpenPrinter(name, out var printer, 0)) throw new Win32Exception(Marshal.GetLastWin32Error());
        try { return action(printer); } finally { ClosePrinter(printer); }
    }
    static int Size(byte[] b)
    {
        if (b.Length < 76 || BitConverter.ToUInt16(b, 68) < 76) throw new InvalidDataException("Недопустимый DEVMODE.");
        int size = BitConverter.ToUInt16(b, 68) + BitConverter.ToUInt16(b, 70);
        return size <= b.Length ? size : throw new InvalidDataException("Неполные параметры драйвера.");
    }
    public static bool Compatible(byte[] saved, byte[] current) => Size(saved) == saved.Length && Size(current) == current.Length &&
        saved.AsSpan(0, 72).SequenceEqual(current.AsSpan(0, 72));
    static byte[] Copy(IntPtr address, int count)
    {
        if (count < 76 || count > 4 * 1024 * 1024) throw new InvalidDataException("Драйвер вернул неверный размер параметров.");
        var value = new byte[count]; Marshal.Copy(address, value, 0, count);
        return value[..Size(value)];
    }
    static byte[]? UserMode(IntPtr printer)
    {
        if (!GetPrinter(printer, 9, 0, 0, out int bytes) && Marshal.GetLastWin32Error() != 122) throw new Win32Exception(Marshal.GetLastWin32Error());
        if (bytes < IntPtr.Size || bytes > 4 * 1024 * 1024) throw new InvalidDataException("Размер настроек недоступен.");
        var buffer = Marshal.AllocHGlobal(bytes);
        try
        {
            if (!GetPrinter(printer, 9, buffer, bytes, out _)) throw new Win32Exception(Marshal.GetLastWin32Error());
            var ptr = Marshal.ReadIntPtr(buffer);
            if (ptr == 0) return null;
            long offset = ptr.ToInt64() - buffer.ToInt64();
            if (offset < IntPtr.Size || offset >= bytes) throw new InvalidDataException("Не удалось прочитать настройки пользователя.");
            return Copy(ptr, bytes - (int)offset);
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }
    byte[]? Mode(IntPtr printer, byte[]? saved, IntPtr owner, bool prompt)
    {
        int count = DocumentProperties(0, printer, name, 0, 0, 0);
        if (count < 76 || count > 4194304) throw new InvalidDataException("Драйвер не предоставляет параметры печати.");
        var dest = Marshal.AllocHGlobal(count);
        var src = IntPtr.Zero;
        try
        {
            Marshal.Copy(new byte[count], 0, dest, count);
            if (DocumentProperties(0, printer, name, dest, 0, Out) != 1) throw new IOException("Не удалось прочитать настройки драйвера.");
            var current = Copy(dest, count);
            if (saved == null && !prompt) return current;
            saved ??= current;
            if (!Compatible(saved, current)) throw new InvalidDataException("Драйвер изменился. Пересоздайте пресет.");
            src = Marshal.AllocHGlobal(count);
            Marshal.Copy(new byte[count], 0, src, count);
            Marshal.Copy(saved, 0, src, saved.Length);
            int code = DocumentProperties(owner, printer, name, dest, src, In | Out | (prompt ? Prompt : 0));
            if (code == 2 && prompt) return null;
            if (code != 1) throw new IOException("Драйвер отклонил настройки.");
            return Copy(dest, count);
        }
        finally { Marshal.FreeHGlobal(dest); Marshal.FreeHGlobal(src); }
    }
    internal byte[] Snapshot()=>Open(p=>UserMode(p)??Mode(p,null,0,false)!);
    public byte[]? Edit(IntPtr owner, byte[]? saved) => Open(p => Mode(p, saved ?? UserMode(p), owner, true));
    // Private DEVMODE for this job only. Never write defaults.
    internal byte[] SingleA1(int form, int bin, byte[]? ticket = null) => Open(p =>
    {
        var mode = ticket ?? UserMode(p) ?? Mode(p, null, 0, false)!;
        if (BitConverter.ToUInt16(mode, 68) < 102) throw new IOException("Неполный DEVMODE.");
        int flags = (BitConverter.ToInt32(mode, 72) & ~0x1000c) | 0x393;
        BitConverter.TryWriteBytes(mode.AsSpan(72), flags);
        (int Offset, int Value)[] fields = [(76, 1), (78, form), (84, 100), (86, 1), (88, bin), (92, 2)];
        foreach (var (offset, value) in fields) BitConverter.TryWriteBytes(mode.AsSpan(offset), checked((short)value));
        var result = Mode(p, mode, 0, false)!;
        foreach (var (offset, value) in fields)
            if (BitConverter.ToInt16(result, offset) != value)
                throw new IOException($"Драйвер изменил поле {offset} с {value} на {BitConverter.ToInt16(result, offset)}.");
        if ((BitConverter.ToInt32(result, 72) & 0x200) == 0) throw new IOException("Источник подачи не подтверждён.");
        return result;
    });
    public string SettingsStamp() => Open(p =>
    {
        var current = UserMode(p) ?? Mode(p, null, 0, false)!;
        return Convert.ToHexString(SHA256.HashData(Mode(p, current, 0, false)!));
    });
    public object Inspect() => Open(p =>
    {
        var current = UserMode(p) ?? Mode(p, null, 0, false)!;
        var result = Mode(p, current, 0, false)!;
        var check = Mode(p, result, 0, false)!;
        int standard = BitConverter.ToUInt16(current, 68);
        return new
        {
            name,
            bytes = current.Length,
            extra = BitConverter.ToUInt16(current, 70),
            compatible = Compatible(result, current),
            unchanged = result.SequenceEqual(current),
            privateUnchanged = result.AsSpan(standard).SequenceEqual(current.AsSpan(standard)),
            stable = check.SequenceEqual(result),
            privateStable = check.AsSpan(standard).SequenceEqual(result.AsSpan(standard))
        };
    });
    public bool Adjusted(string? preset) => Open(p =>
    {
        var book = Read();
        var saved = (preset == null ? book.Previous : book.Presets[preset]) ?? throw new InvalidOperationException("Нет сохранённых параметров.");
        return !Mode(p, saved, 0, false)!.SequenceEqual(saved);
    });
    public bool Apply(string? preset) => Open(p =>
    {
        var book = Read();
        var saved = preset == null ? book.Previous : book.Presets[preset];
        if (saved == null) throw new InvalidOperationException("Нет сохранённых параметров.");
        var before = UserMode(p) ?? Mode(p, null, 0, false)!;
        var accepted = Mode(p, saved, 0, false)!;
        if (preset != null) { book = book.Remember(before); Write(book); }
        IntPtr ptr = Marshal.AllocHGlobal(accepted.Length);
        try
        {
            Marshal.Copy(accepted, 0, ptr, accepted.Length);
            if (!SetPrinter(p, 9, ref ptr, 0)) throw new Win32Exception(Marshal.GetLastWin32Error());
        }
        finally { Marshal.FreeHGlobal(ptr); }
        bool match = UserMode(p)?.SequenceEqual(accepted) == true;
        if (preset == null && match && accepted.SequenceEqual(saved)) Write(book with { Previous = null });
        return match && accepted.SequenceEqual(saved);
    });
}
