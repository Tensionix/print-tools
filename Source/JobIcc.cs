using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
namespace Audion.Print;

// The final DIB is always sRGB. A press profile is a soft proof, never a CMYK printer stream.
internal sealed class JobIcc : IDisposable
{
    const string Dll="liblcms2-2.dll";
    const uint Bgra=0x44499, Cmyk=0x60021, Gray=0x30009;
    const uint RgbSpace=0x52474220,CmykSpace=0x434D594B,GraySpace=0x47524159;
    const int MaxBytes=32*1024*1024;
    internal const string Input="Входной ICC",Intent="Метод ICC",Black="Компенсация точки чёрного";
    internal static readonly string[] Intents=["Относительный колориметрический","Перцепционный","Насыщенность","Абсолютный колориметрический"];
    internal const string Swop="USWebCoatedSWOP.icc";
    [DllImport(Dll)] static extern nint cmsCreate_sRGBProfile();
    [DllImport(Dll)] static extern nint cmsOpenProfileFromMem(byte[] data,uint length);
    [DllImport(Dll)] static extern uint cmsGetColorSpace(nint profile);
    [DllImport(Dll)] static extern uint cmsGetDeviceClass(nint profile);
    [DllImport(Dll)] static extern int cmsCloseProfile(nint profile);
    [DllImport(Dll)] static extern nint cmsCreateTransform(nint src,uint format,nint dest,uint output,uint intent,uint flags);
    [DllImport(Dll)] static extern nint cmsCreateProofingTransform(nint src,uint format,nint dest,uint output,nint proof,uint intent,uint proofIntent,uint flags);
    [DllImport(Dll)] static extern void cmsDeleteTransform(nint handle);
    [DllImport(Dll)] static extern void cmsDoTransform(nint handle,[In]byte[] src,[Out]byte[] dest,uint pixels);

    readonly Dictionary<string,string> fingerprints=new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,Pipe> pipes=[];
    readonly HashSet<string> inputs=[];
    readonly string name;
    readonly uint intent,flags;
    nint srgb,proof,assigned;
    string output="",inputName="";
    public bool HasAssignment=>assigned!=0;
    public string Summary=>$"{string.Join(", ",inputs)} → {output} · GDI RGB";
    public string Signature=>string.Join("/",new[]{name,intent.ToString(),flags.ToString()}.Concat(fingerprints.Values).Concat(pipes.Keys));
    public object Report()=>new {profile=name,inputs,output,intent,blackPoint=(flags&0x2000)!=0,proof=proof!=0,
        gdi="sRGB",driverCorrectionVerified=false,profiles=fingerprints.Values};
    public static string Standard(string file)=>Path.Combine(Environment.SystemDirectory,"spool","drivers","color",file);
    public static JobIcc? Create(Dictionary<string,string> settings)
    {
        string name=settings.GetValueOrDefault("Цветовой профиль","Драйвер");
        if(!Colour.Names.Contains(name))throw new ArgumentException("Неизвестный цветовой профиль.");
        if(name=="Драйвер")return null;
        return new JobIcc(name,settings);
    }
    JobIcc(string name,Dictionary<string,string> settings)
    {
        this.name=name;
        var method=settings.GetValueOrDefault(Intent,Intents[0]);
        intent=Array.IndexOf(Intents,method) switch{0=>1u,1=>0u,2=>2u,3=>3u,_=>throw new ArgumentException("Проверь метод ICC.")};
        flags=settings.GetValueOrDefault(Black,"Да") switch{"Да" when intent!=3=>0x2000u,"Да" or "Нет"=>0u,_=>throw new ArgumentException("Проверь компенсацию точки чёрного.")};
        try
        {
            srgb=cmsCreate_sRGBProfile();
            if(srgb==0)throw new IOException("Little CMS не создал sRGB.");
            string file=name switch
            {
                "CMYK"=>Standard(Swop),
                "CMYK · FOGRA39"=>Standard("CoatedFOGRA39.icc"),
                "CMYK · FOGRA27"=>Standard("CoatedFOGRA27.icc"),
                "Adobe RGB (1998)"=>Standard("AdobeRGB1998.icc"),
                "Свой ICC"=>settings.GetValueOrDefault("Файл ICC",""),
                _=>""
            };
            if(name is "sRGB" or "Исходный")output=name=="sRGB"?"sRGB":"Исходный → sRGB";
            else
            {
                proof=Load(file);
                uint space=cmsGetColorSpace(proof);
                if(space is not (RgbSpace or CmykSpace) ||
                    name.StartsWith("CMYK") && space!=CmykSpace || name.StartsWith("Adobe") && space!=RgbSpace)
                    throw new IOException("Для цветопробы нужен совместимый выходной RGB или CMYK ICC.");
                output=$"Проба {(space==CmykSpace?"CMYK":"RGB")} · {Path.GetFileName(file)} → sRGB";
            }
            if(settings.TryGetValue(Input,out var path) && !string.IsNullOrWhiteSpace(path))
            {
                assigned=Load(path);
                inputName="Назначен "+Path.GetFileName(path);
            }
        }
        catch { Dispose();throw; }
    }
    static nint Open(byte[] data)
    {
        if(data.Length is <132 or >MaxBytes || BinaryPrimitives.ReadUInt32BigEndian(data)>data.Length ||
            !data.AsSpan(36,4).SequenceEqual("acsp"u8))throw new InvalidDataException("Повреждён ICC или размер превышает 32 МиБ.");
        nint handle=cmsOpenProfileFromMem(data,(uint)data.Length);
        if(handle==0)throw new InvalidDataException("Little CMS не открыл ICC.");
        if(cmsGetDeviceClass(handle) is 0x6D6E7472 or 0x73636E72 or 0x70727472 or 0x73706163)return handle;
        cmsCloseProfile(handle);
        throw new InvalidDataException("Для преобразования нужен профиль устройства или цветового пространства.");
    }
    nint Load(string path)
    {
        path=path.Trim().Trim('"');
        if(Path.GetExtension(path).ToLowerInvariant() is not (".icc" or ".icm") || !File.Exists(path))
            throw new FileNotFoundException($"ICC отсутствует · {path}. Укажи файл ICC/ICM или выбери другой профиль.");
        path=Path.GetFullPath(path);
        using var input=File.OpenRead(path);
        if(input.Length is <132 or >MaxBytes)throw new InvalidDataException("Размер ICC вне диапазона 132 байта – 32 МиБ.");
        var data=new byte[input.Length];
        input.ReadExactly(data);
        fingerprints[path]=Convert.ToHexString(SHA256.HashData(data));
        return Open(data);
    }
    public void Verify()
    {
        foreach(var (path,hash) in fingerprints)
        {
            using var stream=File.OpenRead(path);
            if(stream.Length>MaxBytes || Convert.ToHexString(SHA256.HashData(stream))!=hash)
                throw new IOException($"ICC изменился · {path}. Проверь задание заново.");
        }
    }
    public Pipe Bind(byte[]? embedded=null,bool cmyk=false,bool pdf=false)
    {
        if(pdf && assigned!=0)throw new IOException("Входной ICC назначается только растрам. Удали его для страниц PDF и Office.");
        if(assigned!=0)embedded=null;
        string key=(pdf?"PDF":cmyk?"CMYK":"RGB")+(embedded==null?"":Convert.ToHexString(SHA256.HashData(embedded)));
        if(pipes.TryGetValue(key,out var cached))return cached;
        if(cmyk && embedded==null && assigned==0)
            throw new IOException("CMYK без встроенного ICC. Назначь входной профиль файла или выбери «Драйвер».");
        nint src=assigned!=0?assigned:embedded==null?srgb:Open(embedded);
        try
        {
            var space=cmsGetColorSpace(src);
            if(cmyk?space!=CmykSpace:space is not(RgbSpace or GraySpace))
                throw new IOException("Входной ICC не соответствует каналам изображения.");
            uint fmt=cmyk?Cmyk:space==GraySpace?Gray:Bgra;
            var mode=flags|(fmt==Bgra?0x04000000u:0);
            nint transform=proof!=0?cmsCreateProofingTransform(src,fmt,srgb,Bgra,proof,intent,intent,mode|0x4000):
                cmsCreateTransform(src,fmt,srgb,Bgra,intent,mode);
            if(transform==0)throw new IOException("Little CMS не построил преобразование. Проверь профили и метод ICC.");
            inputs.Add(pdf?"Растр PDFium · sRGB":assigned!=0?inputName:embedded==null?"Без ICC · принят sRGB":
                "Встроенный ICC · "+(cmyk?"CMYK":fmt==Gray?"Gray":"RGB"));
            return pipes[key]=new Pipe(transform,fmt);
        }
        finally { if(embedded!=null)cmsCloseProfile(src); }
    }
    internal sealed class Pipe(nint transform,uint fmt) : IDisposable
    {
        public bool IsCmyk=>fmt==Cmyk;
        public void Apply(byte[] bytes,int count)
        {
            if(count<1 || count>bytes.Length/4)throw new ArgumentOutOfRangeException(nameof(count));
            if(fmt==Gray)
            {
                var gray=System.Buffers.ArrayPool<byte>.Shared.Rent(count);
                try
                {
                    for(int i=0;i<count;i++)gray[i]=bytes[i*4];
                    cmsDoTransform(transform,gray,bytes,(uint)count);
                }
                finally { System.Buffers.ArrayPool<byte>.Shared.Return(gray); }
            }
            else cmsDoTransform(transform,bytes,bytes,(uint)count);
            if(fmt!=Bgra)for(int i=3;i<count*4;i+=4)bytes[i]=255;
        }
        public void Dispose()=>cmsDeleteTransform(transform);
    }
    public void Dispose()
    {
        foreach(var pipe in pipes.Values)pipe.Dispose();
        pipes.Clear();
        if(assigned!=0)cmsCloseProfile(assigned);
        if(proof!=0)cmsCloseProfile(proof);
        if(srgb!=0)cmsCloseProfile(srgb);
        assigned=proof=srgb=0;
    }
}
