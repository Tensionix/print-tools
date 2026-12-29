using System.Runtime.InteropServices;
namespace Audion.Print;

// Windows' WIC proxies keep the native interfaces local to the processing thread.
internal sealed partial class WicPages : IPageSource
{
    const string Codec = "windowscodecs.dll";
    [DllImport("ole32")] static extern int CoInitializeEx(nint reserved,uint mode);
    [DllImport("ole32")] static extern void CoUninitialize();
    [DllImport("ole32")] static extern int PropVariantClear(ref Variant value);
    [DllImport(Codec)] static extern int WICCreateImagingFactory_Proxy(uint version,out nint factory);
    [DllImport(Codec,CharSet=CharSet.Unicode,ExactSpelling=true)] static extern int IWICImagingFactory_CreateDecoderFromFilename_Proxy(nint f,string path,nint vendor,uint access,int cache,out nint d);
    [DllImport(Codec)] static extern int IWICBitmapDecoder_GetFrameCount_Proxy(nint d,out int count);
    [DllImport(Codec)] static extern int IWICBitmapDecoder_GetFrame_Proxy(nint d,int index,out nint frame);
    [DllImport(Codec)] static extern int IWICBitmapSource_GetSize_Proxy(nint source,out int w,out int h);
    [DllImport(Codec)] static extern int IWICBitmapSource_GetResolution_Proxy(nint source,out double x,out double y);
    [DllImport(Codec)] static extern int IWICBitmapFrameDecode_GetMetadataQueryReader_Proxy(nint source,out nint reader);
    [DllImport(Codec,CharSet=CharSet.Unicode,ExactSpelling=true)] static extern int IWICMetadataQueryReader_GetMetadataByName_Proxy(nint reader,string query,out Variant value);
    [DllImport(Codec)] static extern int IWICImagingFactory_CreateBitmapFlipRotator_Proxy(nint f,out nint rotator);
    [DllImport(Codec)] static extern int IWICBitmapFlipRotator_Initialize_Proxy(nint r,nint source,int transform);
    [DllImport(Codec)] static extern int IWICImagingFactory_CreateBitmapScaler_Proxy(nint f,out nint scaler);
    [DllImport(Codec)] static extern int IWICBitmapScaler_Initialize_Proxy(nint scaler,nint source,int w,int h,int mode);
    [DllImport(Codec)] static extern int WICConvertBitmapSource(ref Guid format,nint source,out nint output);
    [DllImport(Codec)] static extern int IWICBitmapSource_CopyPixels_Proxy(nint src,int[] rect,int stride,int size,[Out] byte[] data);
    [StructLayout(LayoutKind.Explicit,Size=24)] struct Variant
    {
        [FieldOffset(0)] public ushort Type;
        [FieldOffset(8)] public ushort Value;
    }
    readonly bool initialized;
    readonly int dpi;
    nint factory,decoder,frame,pixels;
    int w,h,transform;
    Placement? active;
    public int Count { get; }
    public bool Upright => transform==0;
    static void Check(int result)
    {
        if(result<0) throw new IOException($"WIC не смог декодировать изображение (0x{result:X8}). Проверь файл и наличие кодека Windows.");
    }
    static void Free(ref nint p) { if(p!=0) Marshal.Release(p); p=0; }
    public WicPages(string file,int forceDpi,JobIcc? icc=null)
    {
        this.icc=icc;
        int hr=CoInitializeEx(0,0);
        if(hr!=unchecked((int)0x80010106)) Check(hr); // STA already initialized on CLI threads
        initialized=hr>=0;
        dpi=forceDpi;
        try
        {
            Check(WICCreateImagingFactory_Proxy(0x0236,out factory));
            Check(IWICImagingFactory_CreateDecoderFromFilename_Proxy(factory,file,0,0x80000000,0,out decoder));
            Check(IWICBitmapDecoder_GetFrameCount_Proxy(decoder,out var count));
            if(count<1) throw new InvalidDataException("В файле нет кадров.");
            Count=count;
        }
        catch { Dispose(); throw; }
    }
    int Orientation()
    {
        if(IWICBitmapFrameDecode_GetMetadataQueryReader_Proxy(frame,out var reader)<0) return 0;
        try
        {
            foreach(string tag in new[]{"/app1/ifd/{ushort=274}","/ifd/{ushort=274}","/eXIf/{ushort=274}"})
                if(IWICMetadataQueryReader_GetMetadataByName_Proxy(reader,tag,out var v)>=0)
                {
                    try
                    {
                        if(v.Type==18) return v.Value switch {2=>8,3=>2,4=>16,5=>9,6=>1,7=>17,8=>3,_=>0};
                    }
                    finally { PropVariantClear(ref v); }
                }
            return 0;
        }
        finally { Free(ref reader); }
    }
    public PageSize Select(int number)
    {
        Free(ref pixels); Free(ref raw); Free(ref frame); active=null;
        Check(IWICBitmapDecoder_GetFrame_Proxy(decoder,number-1,out frame));
        Check(IWICBitmapSource_GetSize_Proxy(frame,out w,out h));
        Check(IWICBitmapSource_GetResolution_Proxy(frame,out double x,out double y));
        if(dpi>0) x=y=dpi;
        if(!(x>0 && y>0 && w>0 && h>0)) throw new InvalidDataException("Проверь размеры изображения и задай DPI.");
        BindColour();
        transform=Orientation();
        if((transform&1)!=0) { (w,h)=(h,w); (x,y)=(y,x); }
        return new(w*25.4/x,h*25.4/y,w,h);
    }
    void Prepare(Placement p)
    {
        if(active==p) return;
        Free(ref pixels); Free(ref raw); active=null;
        var chain=new List<nint>();
        nint source=frame;
        void Rotate(int op)
        {
            if(op==0) return;
            Check(IWICImagingFactory_CreateBitmapFlipRotator_Proxy(factory,out nint r));
            chain.Add(r); Check(IWICBitmapFlipRotator_Initialize_Proxy(r,source,op)); source=r;
        }
        try
        {
            if(pipe!=null)
            {
                if(!OperatingSystem.IsWindows())throw new PlatformNotSupportedException();
                var inputFormat=pipe.IsCmyk?Cmyk32:Bgra32;
                Check(WICConvertBitmapSource(ref inputFormat,frame,out raw));
                // A WIC scaler turns CMYK into PBGRA using its own colour management.
                // Feed it already converted rows, keeping access to the original four channels.
                source=Marshal.GetComInterfaceForObject(new ColourRows(raw,pipe),typeof(IBitmapRows));
                chain.Add(source);
            }
            // Resize before rotation to avoid keeping an enlarged transposed source.
            bool swap=((transform&1)!=0)^p.Turn;
            int destW=swap?p.Height:p.Width,destH=swap?p.Width:p.Height;
            if((p.Turn?h:w)!=p.Width || (p.Turn?w:h)!=p.Height)
            {
                Check(IWICImagingFactory_CreateBitmapScaler_Proxy(factory,out nint scaler));
                chain.Add(scaler);
                Check(IWICBitmapScaler_Initialize_Proxy(scaler,source,destW,destH,3)); source=scaler;
            }
            Rotate(transform); if(p.Turn) Rotate(1);
            var format=Bgra32;
            Check(WICConvertBitmapSource(ref format,source,out pixels));
            active=p;
        }
        finally { foreach(var ptr in chain) Marshal.Release(ptr); }
    }
    public void Band(Placement p,int top,int rows,byte[] buffer)
    {
        Prepare(p);
        int size=checked(p.Width*rows*4);
        Check(IWICBitmapSource_CopyPixels_Proxy(pixels,[0,top,p.Width,rows],checked(p.Width*4),size,buffer));
        for(int i=0;i<size;i+=4)
        {
            int a=buffer[i+3];
            if(a==255) continue;
            for(int c=i;c<i+3;c++) buffer[c]=(byte)((buffer[c]*a+255*(255-a)+127)/255);
            buffer[i+3]=255;
        }
    }
    public void Dispose()
    {
        Free(ref pixels); Free(ref raw); Free(ref frame); Free(ref decoder); Free(ref factory);
        if(initialized) CoUninitialize();
    }
}
