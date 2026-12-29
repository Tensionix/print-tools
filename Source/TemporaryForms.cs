using System.ComponentModel;
using System.Runtime.InteropServices;
namespace Audion.Print;

// A form is visible to the spooler, not just this process. Never adopt a user's form.
// The open lease excludes other instances until verification or submission finishes.
internal sealed class TemporaryForms(string queue) : IDisposable
{
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct Info { public int Flags; public string Name; public int Width,Height,Left,Top,Right,Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    struct Defaults { public nint Type,Mode; public int Access; }
    const string Spool="winspool.drv";
    [DllImport(Spool,CharSet=CharSet.Unicode,SetLastError=true)]static extern bool OpenPrinter(string name,out nint h,ref Defaults d);
    [DllImport(Spool,CharSet=CharSet.Unicode,SetLastError=true)]static extern bool AddForm(nint h,int level,ref Info f);
    [DllImport(Spool,CharSet=CharSet.Unicode,SetLastError=true)]static extern bool DeleteForm(nint h,string name);
    [DllImport(Spool,CharSet=CharSet.Unicode,SetLastError=true)]static extern bool GetForm(nint h,string name,int level,nint data,int size,out int need);
    [DllImport(Spool)]static extern bool ClosePrinter(nint h);
    readonly List<(FileStream Lease, Info Form)> owned=[];
    readonly string folder=Path.Combine(Program.Local,"roll-forms");
    public bool Submitted {get;set;}
    nint Open()
    {
        var defaults=new Defaults{Access=12};
        if(!OpenPrinter(queue,out var handle,ref defaults))
            throw new IOException("Нет доступа к временным форматам Windows. "+new Win32Exception().Message);
        return handle;
    }
    public string Create(decimal w,decimal h)
    {
        Directory.CreateDirectory(folder);
        string name="Audion-"+Guid.NewGuid().ToString("N")[..18];
        int width=checked((int)(w*1000)),height=checked((int)(h*1000));
        var info=new Info{Name=name,Width=width,Height=height,Right=width,Bottom=height};
        var handle=Open();
        try
        {
            var lease=new FileStream(Path.Combine(folder,name+".tmp"),FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None);
            try
            {
                lease.Write(System.Text.Encoding.UTF8.GetBytes($"{queue}\n{width}\n{height}\num"));
                lease.Flush(true);
                if(!AddForm(handle,1,ref info))throw new IOException($"Не удалось создать формат {w} × {h} мм. "+new Win32Exception().Message);
                owned.Add((lease,info));
                return name;
            }
            catch { lease.Dispose();File.Delete(lease.Name);throw; }
        }
        finally {ClosePrinter(handle);}
    }
    bool Remove(Info info)
    {
        var handle=Open();
        try
        {
            GetForm(handle,info.Name,1,0,0,out int need);
            if(need==0)return Marshal.GetLastWin32Error() is 2 or 87 or 1902;
            var data=Marshal.AllocHGlobal(need);
            try
            {
                if(!GetForm(handle,info.Name,1,data,need,out _))return false;
                var current=Marshal.PtrToStructure<Info>(data);
                return current.Name==info.Name && current.Width==info.Width && current.Height==info.Height &&
                    current.Flags==0 && DeleteForm(handle,info.Name);
            }
            finally {Marshal.FreeHGlobal(data);}
        }
        finally {ClosePrinter(handle);}
    }
    bool Idle()
    {
        try {return QueueInfo.Read().GetAwaiter().GetResult().SingleOrDefault(q=>q.Name==queue)
            is {Unavailable:false,Count:0,Jobs.Length:0};}
        catch {return false;}
    }
    // Recover after a crash or delayed spool. Only our unique, unlocked, matching forms on an idle queue.
    public void Recover(bool idleVerified=false)
    {
        if(!Directory.Exists(folder))return;
        var paths=Directory.GetFiles(folder,"Audion-*.tmp");
        if(paths.Length==0 || !idleVerified && !Idle())return;
        foreach(var path in paths)
        try
        {
            string name=Path.GetFileNameWithoutExtension(path);
            if(!System.Text.RegularExpressions.Regex.IsMatch(name,"^Audion-[a-f0-9]{18}$"))continue;
            using(var lease=new FileStream(path,FileMode.Open,FileAccess.ReadWrite,FileShare.None))
            using(var reader=new StreamReader(lease))
            {
                if(reader.ReadLine()!=queue || !int.TryParse(reader.ReadLine(),out int w)||!int.TryParse(reader.ReadLine(),out int h))continue;
                // Older leases stored integer millimetres without a unit line.
                int unit=reader.ReadLine()=="um"?1:1000;
                if(!Remove(new Info{Name=name,Width=w*unit,Height=h*unit}))continue;
            }
            File.Delete(path);
        }
        catch(IOException) { }
        catch(UnauthorizedAccessException) { }
    }
    public static void RecoverIdle(QueueInfo[] snapshot)
    {
        try
        {
            if(!Directory.Exists(Path.Combine(Program.Local,"roll-forms")))return;
            foreach(var q in snapshot.Where(q=>q is {Active:true,Unavailable:false,Count:0,Jobs.Length:0}))
                new TemporaryForms(q.Name).Recover(true);
        }
        catch(IOException) { }
        catch(UnauthorizedAccessException) { }
    }
    public void Dispose()
    {
        bool remove=!Submitted || Idle();
        foreach(var (lease,form) in owned)
        {
            try
            {
                bool done=remove && Remove(form);
                lease.Dispose();
                if(done)File.Delete(lease.Name);
            }
            catch(IOException) { }
            catch(UnauthorizedAccessException) { }
            finally {lease.Dispose();}
        }
        owned.Clear();
    }
}
