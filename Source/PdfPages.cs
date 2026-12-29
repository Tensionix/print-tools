using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;

namespace Audion.Print;

internal readonly record struct PageSize(double MmX, double MmY, int PixelsX = 0, int PixelsY = 0);
internal readonly record struct Placement(int X, int Y, int Width, int Height, bool Turn, double Scale);

internal interface IPageSource : IDisposable
{
    int Count { get; }
    PageSize Select(int number);
    // Destination is a top-down BGRA band of the full target rectangle.
    void Band(Placement target, int top, int rows, byte[] buffer);
}

internal sealed class PdfPages : IPageSource
{
    const string Dll = "pdfium.dll";
    const int Print = 0x801; // FPDF_PRINTING | FPDF_ANNOT
    [DllImport(Dll)] static extern void FPDF_InitLibrary();
    [DllImport(Dll)] static extern nint FPDF_LoadMemDocument64(nint bytes, nuint length, nint password);
    [DllImport(Dll)] static extern void FPDF_CloseDocument(nint pdf);
    [DllImport(Dll)] static extern int FPDF_GetPageCount(nint pdf);
    [DllImport(Dll)] static extern uint FPDF_GetDocPermissions(nint pdf);
    [DllImport(Dll)] static extern int FPDF_GetSecurityHandlerRevision(nint pdf);
    [DllImport(Dll)] static extern uint FPDF_GetLastError();
    [DllImport(Dll)] static extern nint FPDF_LoadPage(nint pdf, int index);
    [DllImport(Dll)] static extern void FPDF_ClosePage(nint page);
    [DllImport(Dll)] static extern float FPDF_GetPageWidthF(nint page);
    [DllImport(Dll)] static extern float FPDF_GetPageHeightF(nint page);
    [DllImport(Dll)] static extern int FPDFPage_GetMediaBox(nint page, out float l,out float b,out float r,out float t);
    [DllImport(Dll)] static extern void FPDFPage_SetCropBox(nint page,float l,float b,float r,float t);
    [DllImport(Dll)] static extern nint FPDFBitmap_CreateEx(int width,int height,int format, nint buffer,int stride);
    [DllImport(Dll)] static extern void FPDFBitmap_Destroy(nint bitmap);
    [DllImport(Dll)] static extern void FPDF_RenderPageBitmap(nint bitmap,nint page,int x,int y,int w,int h,int rotate,int flags);
    [DllImport(Dll)] static extern int FPDF_RenderPage(nint dc,nint page,int x,int y,int w,int h,int rotate,int flags);

    // All native actions, including disposal, run under the document engine lock.
    static PdfPages() => FPDF_InitLibrary();
    readonly MemoryMappedFile? map;
    readonly MemoryMappedViewAccessor? view;
    readonly bool full;
    nint doc, page;
    public int Count { get; }

    readonly JobIcc.Pipe? pipe;
    public PdfPages(FileStream stream, bool mediaBox, JobIcc? icc=null)
    {
        full = mediaBox;
        pipe=icc?.Bind(pdf:true);
        try
        {
            if (stream.Length == 0) throw new InvalidDataException("Пустой PDF.");
            map = MemoryMappedFile.CreateFromFile(stream,null,0,MemoryMappedFileAccess.Read,HandleInheritability.None,true);
            view = map.CreateViewAccessor(0,0,MemoryMappedFileAccess.Read);
            doc = FPDF_LoadMemDocument64(view.SafeMemoryMappedViewHandle.DangerousGetHandle(),(nuint)stream.Length,0);
            if (doc==0) throw new InvalidDataException(FPDF_GetLastError()==4 ? "PDF защищён паролем." : "PDFium не смог открыть PDF.");
            uint rights = FPDF_GetDocPermissions(doc);
            if ((rights & 4)==0 || (FPDF_GetSecurityHandlerRevision(doc)>=3 && (rights & 2048)==0))
                throw new InvalidDataException("PDF ограничивает печать. Для этого режима нужен документ без ограничений печати.");
            Count=FPDF_GetPageCount(doc);
            if (Count<=0) throw new InvalidDataException("В PDF нет страниц.");
        }
        catch { Dispose(); throw; }
    }
    public PageSize Select(int number)
    {
        if(page!=0) FPDF_ClosePage(page);
        page=FPDF_LoadPage(doc,number-1);
        if(page==0) throw new InvalidDataException($"Ошибка чтения страницы PDF {number}.");
        if(full)
        {
            if(FPDFPage_GetMediaBox(page,out float l,out float b,out float r,out float t)==0)
                throw new InvalidDataException($"Не определён MediaBox страницы {number}.");
            FPDFPage_SetCropBox(page,l,b,r,t);
        }
        return new(FPDF_GetPageWidthF(page)*25.4/72, FPDF_GetPageHeightF(page)*25.4/72);
    }
    public void ToGdi(nint dc, Placement p)
    {
        if(FPDF_RenderPage(dc,page,p.X,p.Y,p.Width,p.Height,p.Turn?1:0,Print)==0)
            throw new IOException("PDFium не смог вывести страницу через GDI.");
    }
    public void Band(Placement p,int top,int rows,byte[] buffer)
    {
        Array.Fill(buffer,(byte)255,0,checked(rows*p.Width*4));
        var pin=GCHandle.Alloc(buffer,GCHandleType.Pinned);
        try
        {
            nint bmp=FPDFBitmap_CreateEx(p.Width,rows,3,pin.AddrOfPinnedObject(),p.Width*4);
            if(bmp==0) throw new IOException("PDFium не создал буфер вывода.");
            try { FPDF_RenderPageBitmap(bmp,page,0,-top,p.Width,p.Height,p.Turn?1:0,Print); }
            finally { FPDFBitmap_Destroy(bmp); }
        }
        finally { pin.Free(); }
        pipe?.Apply(buffer,checked(p.Width*rows));
    }
    public void Dispose()
    {
        if(page!=0) FPDF_ClosePage(page);
        if(doc!=0) FPDF_CloseDocument(doc);
        page=doc=0;
        view?.Dispose(); map?.Dispose();
    }
}
