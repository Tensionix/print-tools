using System.Runtime.InteropServices;
using System.Text;

namespace Audion.Print;

// KX 8.4 exports JobScreenMode but can ignore it on import. Let the driver
// produce its own private data, exclusively on a copy of this job's DEVMODE.
internal readonly record struct KxSelection(string? Screen,bool EcoOff);

internal sealed class KyoceraHalftone
{
    const string U="user32.dll";
    [DllImport(U)]static extern nint GetThreadDesktop(int tid);
    [DllImport(U,CharSet=CharSet.Unicode,SetLastError=true)]static extern nint CreateDesktop(string title,nint dev,nint mode,int flags,int access,nint security);
    [DllImport(U)]static extern bool SetThreadDesktop(nint h);
    [DllImport(U)]static extern bool CloseDesktop(nint h);
    [DllImport("kernel32")]static extern int GetCurrentThreadId();
    delegate bool WndProc(nint hwnd,nint data);
    [DllImport(U)]static extern bool EnumThreadWindows(int thread,WndProc fn,nint data);
    [DllImport(U)]static extern bool EnumChildWindows(nint hwnd,WndProc fn,nint data);
    [DllImport(U,CharSet=CharSet.Unicode)]static extern int GetClassName(nint h,StringBuilder s,int size);
    [DllImport(U,CharSet=CharSet.Unicode)]static extern int GetWindowText(nint h,StringBuilder s,int size);
    [DllImport(U)]static extern bool IsWindowVisible(nint hwnd);
    [DllImport(U)]static extern bool IsWindowEnabled(nint hwnd);
    [DllImport(U)]static extern int GetDlgCtrlID(nint h);
    [DllImport(U)]static extern nint GetParent(nint h);
    [DllImport(U,CharSet=CharSet.Unicode)]static extern nint SendMessage(nint h,int m,nint w,nint l);
    [DllImport(U,CharSet=CharSet.Unicode)]static extern bool PostMessage(nint h,int m,nint w,nint l);
    static string Cl(nint h){var s=new StringBuilder(160);GetClassName(h,s,160);return s.ToString();}
    static string Text(nint h){var s=new StringBuilder(160);GetWindowText(h,s,160);return s.ToString();}
    static List<nint> Windows(int tid){
      var list=new List<nint>();EnumThreadWindows(tid,(h,l)=>{if(IsWindowVisible(h))list.Add(h);return true;},0);return list;
    }
    static List<nint> Children(nint win){
      var list=new List<nint>();EnumChildWindows(win,(h,l)=>{if(IsWindowVisible(h))list.Add(h);return true;},0);return list;
    }
    static IOException Unavailable()=>new("Драйвер KX не подтвердил экран полутонов. Проверь «Изображение → Графика» в пресете или выбери «По профилю».");

    // Scoped to one proof. Opening the KX dialog a second time can change
    // opaque bytes even with the same options. Reuse only its exact answer,
    // never bypass the fresh check of the input, normalization or readback.
    (byte[] Input,KxSelection Option,byte[] Answer)? proof;
    public byte[] Select(byte[] input,KxSelection option,Func<byte[],KxSelection,byte[]> choose)
    {
        if(proof is {} saved)
        {
            if(saved.Option!=option || !saved.Input.SequenceEqual(input))
                throw new IOException("Настройки KX изменились. Повтори проверку.");
            return saved.Answer.ToArray();
        }
        var answer=choose(input.ToArray(),option);
        proof=(input.ToArray(),option,answer.ToArray());
        return answer;
    }

    internal static byte[] Configure(DriverProfiles printer,byte[] input,KxSelection option)
    {
        byte[]? result=null;
        Exception? error=null;
        var controller=new Thread(()=>
        {
            try { result=Run(printer,input,option); }
            catch(Exception e) { error=e; }
        }) { IsBackground=true };
        controller.Start();
        if(!controller.Join(15000))
            throw new IOException("Драйвер KX не ответил при выборе экрана полутонов.");
        if(error!=null)throw new IOException(error.Message,error);
        return result??throw Unavailable();
    }

    static byte[] Run(DriverProfiles printer,byte[] input,KxSelection option)
    {
        // Never search the interactive desktop. Only address the private
        // property sheet on our own driver thread, never printer defaults.
        var previous=GetThreadDesktop(GetCurrentThreadId());
        if(previous==0)throw Unavailable();
        var desk=CreateDesktop("AudionKX"+Guid.NewGuid().ToString("N"),0,0,0,0x1ff,0);
        if(desk==0)throw Unavailable();
        int tid=0;
        byte[]? mode=null;
        Exception? error=null;
        var driver=new Thread(()=>
        {
            try
            {
                if(!SetThreadDesktop(desk))throw Unavailable();
                Volatile.Write(ref tid,GetCurrentThreadId());
                mode=printer.Edit(0,input);
            }
            catch(Exception e){error=e;}
        }) { IsBackground=true };
        try
        {
            if(!SetThreadDesktop(desk))throw Unavailable();
            driver.Start();
            long deadline=Environment.TickCount64+11000;
            nint Wait(Func<int,nint> find)
            {
                while(driver.IsAlive && Environment.TickCount64<deadline)
                {
                    int id=Volatile.Read(ref tid);
                    var h=id==0?0:find(id);
                    if(h!=0)return h;
                    Thread.Sleep(35);
                }
                throw error??Unavailable();
            }
            var main=Wait(id=>Windows(id).SingleOrDefault(w=>Cl(w)=="#32770" &&
                Children(w).Any(h=>GetDlgCtrlID(h)==12320 && Cl(h)=="SysTabControl32")));
            // PSM_SETCURSEL. Proceed only if the expected KX controls exist.
            SendMessage(main,0x465,4,0);
            var graphics=Wait(_=>Children(main).SingleOrDefault(h=>GetDlgCtrlID(h)==3018 &&
                Cl(h)=="Button" && Text(h).Replace("&","").TrimEnd('.', '…',' ') is "Графика" or "Graphics"));
            if(option.EcoOff)
            {
                var page=GetParent(graphics);
                nint Control(int id,string cls)=>Children(page).SingleOrDefault(h=>
                    GetParent(h)==page && GetDlgCtrlID(h)==id && Cl(h)==cls);
                var label=Control(5155,"Static");
                if(!Text(Control(5154,"Static")).Contains("EcoPrint") || Text(label) is not ("Вкл." or "On"))
                    throw new IOException("Не удалось подтвердить режим EcoPrint в драйвере KX.");
                Click(Control(1699,"Button"));
                Wait(_=>Text(label) is "Выкл." or "Off"?label:0);
            }
            if(option.Screen is {} screen)
            {
                Click(graphics);
                var popup=Wait(id=>Windows(id).SingleOrDefault(w=>Cl(w)=="#32770" &&
                    Text(w) is "Параметры графики" or "Graphics Settings"));
                var combo=Children(popup).SingleOrDefault(h=>GetDlgCtrlID(h)==1351 &&
                    GetParent(h)==popup && Cl(h)=="ComboBox");
                if(combo==0 || !IsWindowEnabled(combo))throw Unavailable();
                Change(popup,combo,screen);
                Accept(popup);
                Wait(_=>IsWindowEnabled(main) && !IsWindowVisible(popup)?main:0);
            }
            Accept(main);
            if(!driver.Join(2000) || mode==null)throw error??Unavailable();
            return mode;
        }
        finally
        {
            for(int i=0;i<8 && driver.IsAlive;i++)
            {
                int id=Volatile.Read(ref tid);
                if(id!=0)
                    foreach(var w in Windows(id).Where(w=>Cl(w)=="#32770" && IsWindowEnabled(w)))
                        PostMessage(w,0x10,0,0); // WM_CLOSE on unrecognised UI
                driver.Join(100);
            }
            SetThreadDesktop(previous);
            CloseDesktop(desk);
        }
    }
    static void Click(nint button)
    {
        if(button==0 || !IsWindowEnabled(button) || !PostMessage(button,0xf5,0,0))throw Unavailable();
    }
    static void Accept(nint dialog)=>Click(Children(dialog).SingleOrDefault(h=>
        GetParent(h)==dialog && GetDlgCtrlID(h)==1 && Cl(h)=="Button"));

    static void Change(nint popup,nint combo,string option)
    {
        int count=(int)SendMessage(combo,0x146,0,0); // CB_GETCOUNT
        if(count is <1 or >16)throw Unavailable();
        for(int i=0;i<count;i++)
        {
            int length=(int)SendMessage(combo,0x149,i,0);
            if(length is <1 or >256)throw Unavailable();
            var buffer=Marshal.AllocHGlobal((length+1)*2);
            string? label;
            try
            {
                if(SendMessage(combo,0x148,i,buffer)!=length)throw Unavailable();
                label=Marshal.PtrToStringUni(buffer,length);
            }
            finally{Marshal.FreeHGlobal(buffer);}
            if(label!=option)continue;
            if(SendMessage(combo,0x14e,i,0)!=i)throw Unavailable(); // CB_SETCURSEL
            SendMessage(popup,0x111,GetDlgCtrlID(combo)+(1<<16),combo); // CBN_SELCHANGE
            if(SendMessage(combo,0x147,0,0)!=i)throw Unavailable();
            return;
        }
        throw Unavailable();
    }
}
