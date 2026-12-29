using System.Runtime.InteropServices;
namespace Audion.Print;

internal interface IDocumentOutput : IDisposable
{
    PaperArea Paper {get;}
    int Begin(string title);
    void Page(Action<nint> render,CancellationToken stop);
    void Finish();
}

internal sealed class DocumentGdi : IDocumentOutput
{
    const string Gdi="gdi32.dll";
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct Doc { public int Size; public string Name; public nint Output, Type; public int Flags; }
    [DllImport(Gdi,CharSet=CharSet.Unicode)] static extern nint CreateDC(string driver,string queue,string? output,byte[] mode);
    [DllImport(Gdi)] static extern bool DeleteDC(nint dc);
    [DllImport(Gdi)] static extern int GetDeviceCaps(nint dc,int index);
    [DllImport(Gdi,CharSet=CharSet.Unicode)] static extern int StartDoc(nint dc,ref Doc doc);
    [DllImport(Gdi)] static extern int StartPage(nint dc);
    [DllImport(Gdi)] static extern int EndPage(nint dc);
    [DllImport(Gdi)] static extern int EndDoc(nint dc);
    [DllImport(Gdi)] static extern int AbortDoc(nint dc);
    [DllImport(Gdi)] static extern int StretchDIBits(nint dc,int x,int y,int w,int h,int sx,int sy,int sw,int sh,
        byte[] pixels,int[] header,int usage,int rop);
    readonly nint dc;
    public PaperArea Paper {get;}
    bool started;
    [DllImport(Gdi)] static extern int SetICMMode(nint dc,int mode);
    readonly bool managed;
    void PreventSecondPass()
    {
        if(managed && (SetICMMode(dc,1)==0 || SetICMMode(dc,3)!=1))
            throw new IOException("Не удалось отключить повторную ICM-коррекцию GDI. Выбери профиль «Драйвер».");
    }
    public DocumentGdi(string queue,byte[] mode,bool managed=false)
    {
        // DEVMODEW.dmICMMethod is meaningful only with DM_ICMMETHOD set.
        if(managed && mode.Length>=192 && BitConverter.ToUInt16(mode,68)>=192 &&
            (BitConverter.ToInt32(mode,72)&0x00800000)!=0 && BitConverter.ToInt32(mode,188)>1)
            throw new IOException("Драйвер уже выполняет цветокоррекцию ICM. Отключи её в пресете или выбери «Драйвер».");
        dc=CreateDC("WINSPOOL",queue,null,mode);
        if(dc==0) throw new IOException("Нет контекста выбранного принтера.");
        this.managed=managed;
        try { PreventSecondPass(); }
        catch { DeleteDC(dc); throw; }
        int Cap(int n)=>GetDeviceCaps(dc,n);
        Paper=new(Cap(8),Cap(10),Cap(88),Cap(90),Cap(110),Cap(111),Cap(112),Cap(113));
        if(Paper.Width<=0 || Paper.Height<=0 || Paper.DpiX<=0 || Paper.DpiY<=0 ||
           Paper.Width>Paper.PhysicalX || Paper.Height>Paper.PhysicalY)
        {
            DeleteDC(dc);
            throw new IOException("Драйвер не сообщил область печати.");
        }
    }
    public int Begin(string title)
    {
        var doc=new Doc { Size=Marshal.SizeOf<Doc>(), Name=title };
        int id=StartDoc(dc,ref doc);
        if(id<=0) throw new IOException("Windows не подтвердила создание задания.");
        started=true;
        return id;
    }
    [DllImport(Gdi)] static extern bool MoveToEx(nint dc,int x,int y,nint old);
    [DllImport(Gdi)] static extern bool LineTo(nint dc,int x,int y);
    public void Page(Action<nint> render,CancellationToken stop)
    {
        if(!started || StartPage(dc)<=0) throw new IOException("Не удалось открыть страницу.");
        PreventSecondPass();
        render(dc);
        stop.ThrowIfCancellationRequested();
        if(EndPage(dc)<=0) throw new IOException("Драйвер не принял страницу.");
    }
    [DllImport(Gdi)] static extern nint CreateRectRgn(int left,int top,int right,int bottom);
    [DllImport(Gdi)] static extern bool DeleteObject(nint obj);
    [DllImport(Gdi)] static extern int GetClipRgn(nint dc,nint region);
    [DllImport(Gdi)] static extern int SelectClipRgn(nint dc,nint region);
    [DllImport(Gdi)] static extern int IntersectClipRect(nint dc,int x,int y,int right,int bottom);
    internal static void Render(nint destination,IPageSource pages,Placement target,bool vector,int brightness,CancellationToken stop,bool clip=false)
    {
        if(!clip){Draw(destination,pages,target,vector,brightness,stop);return;}
        // PDFium manages its own DC stack. Preserve the caller's region independently.
        var region=CreateRectRgn(0,0,0,0);
        if(region==0)throw new IOException("GDI не создал область листа.");
        int saved=GetClipRgn(destination,region);
        try
        {
            if(saved<0 || IntersectClipRect(destination,target.X,target.Y,target.X+target.Width,target.Y+target.Height)<=1)
                throw new IOException("GDI не подтвердил границы листа.");
            Draw(destination,pages,target,vector,brightness,stop);
        }
        finally
        {
            int restored=saved<0?0:SelectClipRgn(destination,saved==1?region:0);
            DeleteObject(region);
            if(restored==0)throw new IOException("Ошибка восстановления области GDI.");
        }
    }
    static void Draw(nint destination,IPageSource pages,Placement target,bool vector,int brightness,CancellationToken stop)
    {
        if(vector) { ((PdfPages)pages).ToGdi(destination,target); return; }
        DocumentEngine.Tiles(pages,target,brightness,stop,(bytes,left,top,w,rows)=>
        {
            int[] header=[40,w,-rows,0x00200001,0,0,0,0,0,0];
            int drawn=StretchDIBits(destination,target.X+left,target.Y+top,w,rows,0,0,w,rows,bytes,header,0,0x00cc0020);
            if(drawn<=0) throw new IOException("GDI не принял полосу изображения.");
        });
    }
    internal static void Mark(nint dc,int x1,int y1,int x2,int y2)
    {
        if(!MoveToEx(dc,x1,y1,0) || !LineTo(dc,x2,y2)) throw new IOException("Ошибка вывода меток реза.");
    }
    public void Finish()
    {
        if(!started || EndDoc(dc)<=0) throw new IOException("Windows не подтвердила завершение. Проверь очередь.");
        started=false;
    }
    public void Dispose()
    {
        if(started) AbortDoc(dc);
        DeleteDC(dc);
    }
}

internal record PaperArea(int Width,int Height,int DpiX,int DpiY,int PhysicalX,int PhysicalY,int OffsetX=0,int OffsetY=0)
{
    public double MmX=>Width*25.4/DpiX;
    public double MmY=>Height*25.4/DpiY;
    public string Description=>$"{PhysicalX*25.4/DpiX:0.#} × {PhysicalY*25.4/DpiY:0.#} мм  ·  печать {MmX:0.#} × {MmY:0.#} мм  ·  {DpiX} × {DpiY} DPI";
    public Placement Fit(PageSize size,string scale,bool auto,double custom=1)
    {
        double w=size.MmX,h=size.MmY;
        if(!(w>0 && h>0 && double.IsFinite(w+h))) throw new InvalidDataException("Неизвестные размеры страницы.");
        double ratio=Math.Min(MmX/w,MmY/h);
        double rotated=Math.Min(MmY/w,MmX/h);
        bool turn=auto && rotated>ratio && (scale=="Вписать" || ratio<(scale==Imposition.Custom?custom:1));
        if(turn) { (w,h)=(h,w); ratio=rotated; }
        double factor=scale switch {
            "Вписать"=>ratio, "Уменьшить только крупные"=>Math.Min(ratio,1), "100%"=>1,Imposition.Custom=>custom,
            _=>throw new InvalidDataException("Неизвестный масштаб.") };
        int x=checked((int)Math.Round(w*factor*DpiX/25.4)),y=checked((int)Math.Round(h*factor*DpiY/25.4));
        if(x>Width || y>Height) throw new InvalidDataException($"В масштабе {factor*100:0.#}% лист не помещается в {MmX:0.#} × {MmY:0.#} мм. Проверь ориентацию и формат.");
        if(x<1 || y<1) throw new InvalidDataException("Размер страницы меньше пикселя.");
        return new((Width-x)/2,(Height-y)/2,x,y,turn,factor);
    }
}
