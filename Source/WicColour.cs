using System.Runtime.InteropServices;
namespace Audion.Print;

internal sealed partial class WicPages
{
    nint raw;
    static readonly Guid Bgra32=new("6fddc324-4e03-4bfe-b185-3d77768dc90f");
    static readonly Guid Cmyk32=new("6fddc324-4e03-4bfe-b185-3d77768dc91c");
    static readonly Guid Cmyk64=new("6fddc324-4e03-4bfe-b185-3d77768dc91f");
    readonly JobIcc? icc;
    JobIcc.Pipe? pipe;
    public bool Managed=>icc!=null;

    // Windows SDK wincodec.h, IWICImagingFactory, IWICBitmapFrameDecode and IWICColorContext.
    delegate int CreateContext(nint factory,out nint context);
    delegate int GetContexts(nint frame,int count,[In,Out] nint[]? contexts,out int actual);
    delegate int ProfileBytes(nint context,int size,[Out] byte[]? buffer,out int actual);
    delegate int GetValue(nint context,out int value);
    static T Method<T>(nint obj,int slot) where T:Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(obj),slot*IntPtr.Size));
    [DllImport(Codec)] static extern int IWICBitmapSource_GetPixelFormat_Proxy(nint source,out Guid format);
    byte[]? Embedded()
    {
        var read=Method<GetContexts>(frame,9);
        int result=read(frame,0,null,out int count);
        if(result==unchecked((int)0x88982F81))return null; // WINCODEC_ERR_UNSUPPORTEDOPERATION
        Check(result);
        if(count==0)return null;
        if(count is <0 or >32)throw new InvalidDataException("Некорректное число цветовых профилей WIC.");
        var contexts=new nint[count];
        try
        {
            var create=Method<CreateContext>(factory,15);
            for(int i=0;i<count;i++)Check(create(factory,out contexts[i]));
            Check(read(frame,count,contexts,out int actual));
            foreach(var context in contexts.Take(actual))
            {
                Check(Method<GetValue>(context,6)(context,out int type));
                if(type!=1)continue;
                var bytes=Method<ProfileBytes>(context,7);
                Check(bytes(context,0,null,out int length));
                if(length is <132 or >33554432)throw new IOException("Проверь размер встроенного ICC.");
                var profile=new byte[length];
                Check(bytes(context,length,profile,out int copied));
                if(copied!=length)throw new IOException("Не удалось прочитать встроенный ICC целиком.");
                return profile;
            }
            return null;
        }
        finally { foreach(var ctx in contexts)if(ctx!=0)Marshal.Release(ctx); }
    }
    void BindColour()
    {
        if(icc==null)return;
        Check(IWICBitmapSource_GetPixelFormat_Proxy(frame,out var format));
        pipe=icc.Bind(icc.HasAssignment?null:Embedded(),format==Cmyk32 || format==Cmyk64);
    }

    [ComVisible(true),ClassInterface(ClassInterfaceType.None)]
    sealed class ColourRows(nint source,JobIcc.Pipe transform) : IBitmapRows
    {
        public int GetSize(out int width,out int height)=>IWICBitmapSource_GetSize_Proxy(source,out width,out height);
        public int GetPixelFormat(out Guid format){format=Bgra32;return 0;}
        public int GetResolution(out double x,out double y)=>IWICBitmapSource_GetResolution_Proxy(source,out x,out y);
        public int CopyPalette(nint palette)=>unchecked((int)0x88982F45);
        public int CopyPixels(nint rect,int stride,int size,nint destination)
        {
            try
            {
                int[] area=new int[4];
                if(rect!=0)Marshal.Copy(rect,area,0,4);
                else Check(GetSize(out area[2],out area[3]));
                int width=area[2],height=area[3],row=checked(width*4);
                if(width<=0 || height<=0 || row>8388608 || stride<row || (long)(height-1)*stride+row>size || destination==0)
                    return unchecked((int)0x80070057);
                int step=Math.Min(height,8388608/row);
                byte[] buffer=System.Buffers.ArrayPool<byte>.Shared.Rent(step*row);
                try
                {
                    for(int y=0;y<height;y+=step)
                    {
                        int rows=area[3]=Math.Min(step,height-y);
                        Check(IWICBitmapSource_CopyPixels_Proxy(source,area,row,rows*row,buffer));
                        transform.Apply(buffer,width*rows);
                        if(stride==row)Marshal.Copy(buffer,0,destination+y*stride,row*rows);
                        else for(int i=0;i<rows;i++)Marshal.Copy(buffer,i*row,destination+(y+i)*stride,row);
                        area[1]+=rows;
                    }
                }
                finally {System.Buffers.ArrayPool<byte>.Shared.Return(buffer);}
                return 0;
            }
            catch(Exception ex) {return Marshal.GetHRForException(ex);}
        }
    }
}

[ComVisible(true),Guid("00000120-a8f2-4877-ba0a-fd2b6645fb94"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IBitmapRows
{
    [PreserveSig] int GetSize(out int width,out int height);
    [PreserveSig] int GetPixelFormat(out Guid format);
    [PreserveSig] int GetResolution(out double x,out double y);
    [PreserveSig] int CopyPalette(nint palette);
    [PreserveSig] int CopyPixels(nint rect,int stride,int size,nint destination);
}
