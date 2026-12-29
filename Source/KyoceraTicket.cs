using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Xml.Linq;
namespace Audion.Print;

// Work only with an in-memory PrintTicket and a private copy of the queue's DEVMODE.
internal sealed class KyoceraTicket : IDisposable
{
    const string Lib="prntvpt.dll";
    const int Job=2;
    [DllImport(Lib,CharSet=CharSet.Unicode,ExactSpelling=true)] static extern int PTOpenProvider(string printer,uint version,out nint provider);
    [DllImport(Lib)] static extern int PTCloseProvider(nint provider);
    [DllImport(Lib)] static extern int PTGetPrintCapabilities(nint provider,IStream? input,IStream result,nint error);
    [DllImport(Lib)] static extern int PTConvertDevModeToPrintTicket(nint provider,int bytes,byte[] mode,int scope,IStream result);
    [DllImport(Lib)] static extern int PTConvertPrintTicketToDevMode(nint provider,IStream input,int basis,int scope,out int size,out nint data,nint error);
    [DllImport(Lib)] static extern int PTMergeAndValidatePrintTicket(nint provider,IStream original,IStream changes,int scope,IStream result,nint error);
    [DllImport(Lib)] static extern int PTReleaseMemory(nint data);
    [DllImport("ole32.dll")] static extern int CreateStreamOnHGlobal(nint handle,[MarshalAs(UnmanagedType.Bool)]bool free,out IStream result);
    static readonly XNamespace Schema="http://schemas.microsoft.com/windows/2003/08/printing/printschemaframework";
    readonly nint provider;
    static void Check(int hr){if(hr<0) Marshal.ThrowExceptionForHR(hr);}
    public KyoceraTicket(string name)=>Check(PTOpenProvider(name,1,out provider));
    public void Dispose()=>PTCloseProvider(provider);
    static T Stream<T>(Func<IStream,T> body)
    {
        if(!OperatingSystem.IsWindows())throw new PlatformNotSupportedException();
        Check(CreateStreamOnHGlobal(0,true,out var stream));
        try{return body(stream);}
        finally{Marshal.ReleaseComObject(stream);}
    }
    XDocument Read(byte[]? mode)=>Stream(stream=>
    {
        Check(mode==null?PTGetPrintCapabilities(provider,null,stream,0):
            PTConvertDevModeToPrintTicket(provider,mode.Length,mode,Job,stream));
        return Document(stream);
    });
    static XDocument Document(IStream stream)
    {
        stream.Stat(out var stat,1);
        if(stat.cbSize is <1 or >16777216)throw new IOException("Не удалось прочитать параметры Kyocera.");
        var buffer=new byte[stat.cbSize];
        stream.Seek(0,0,0);
        stream.Read(buffer,buffer.Length,0);
        return XDocument.Load(new MemoryStream(buffer));
    }
    static void Put(IStream stream,XDocument ticket)
    {
        using var bytes=new MemoryStream();
        ticket.Save(bytes);
        stream.Write(bytes.ToArray(),checked((int)bytes.Length),0);
        stream.Seek(0,0,0);
    }
    XDocument Merge(XDocument original,XDocument change)=>Stream(a=>Stream(b=>Stream(result=>
    {
        Put(a,original);Put(b,change);
        Check(PTMergeAndValidatePrintTicket(provider,a,b,Job,result,0));
        return Document(result);
    })));
    byte[] Convert(XDocument ticket)=>Stream(stream=>
    {
        Put(stream,ticket);
        Check(PTConvertPrintTicketToDevMode(provider,stream,0,Job,out int size,out var data,0));
        try
        {
            if(size is <102 or >4194304 || data==0)throw new IOException("Ответ драйвера неполный.");
            var result=new byte[size];Marshal.Copy(data,result,0,size);
            return result;
        }
        finally{if(data!=0) PTReleaseMemory(data);}
    });
    static string Id(XElement? x)=>((string?)x?.Attribute("name")??"").Split(':')[^1];
    static XElement? Feature(XDocument doc,string id)=>doc.Root!.Elements(Schema+"Feature").FirstOrDefault(f=>Id(f)==id);
    static string Current(XDocument doc,string id)=>Id(Feature(doc,id)?.Element(Schema+"Option"));
    static readonly Dictionary<string,string> Keys=new(){
        ["Тип бумаги"]="PageMediaType",["Режим Kyocera"]="JobColorCorrection",["Качество Kyocera"]="JobScreenMode",
        ["Глянцевый режим"]="JobGlossMode",["EcoPrint"]="JobEcoPrint",["Чёрный текст"]="JobBlackText",
        ["Чёрная графика"]="JobBlackGraphics",["Серый только чёрным тонером"]="JobPrintGraysWithBlackToner",
        ["Прокладка плёнки"]="JobTransparencyInterleaving"
    };
    static string? Label(XElement opt)=>Id(opt) switch {
        "CardStock"=>"Карточки","Plain"=>"Обычная","Thick"=>"Плотная","Transparency"=>"Прозрачная плёнка","Coated"=>"С покрытием",
        "Unspecified"=>null,"AutoSelect"=>"Автовыбор","On"=>"Включить","Off"=>"Выключить",
        "NoInterleaving"=>"Без прокладки","BlankInterleaving"=>"Вставить чистый лист","PrintBacking"=>"Печать на подложке",
        "None"=>"Коррекция в приложении","ICM"=>"Системная ICM",
        _=>opt.Elements(Schema+"Property").FirstOrDefault(p=>Id(p)=="DisplayName")?.Value
    };
    public static Dictionary<string,string[]> Options(string name, Dictionary<string,int>? indices=null)
    {
        using var helper=new KyoceraTicket(name);
        var caps=helper.Read(null);
        var result=new Dictionary<string,string[]>();
        foreach(var (key,id) in Keys)
        {
            var list=Feature(caps,id)?.Elements(Schema+"Option").Select(Label)
                .OfType<string>().Where(n=>!string.IsNullOrWhiteSpace(n)).Distinct().ToArray();
            if(list is not {Length:>0})continue;
            if(key=="Тип бумаги")
            {
                list=list.OrderBy(x=>x switch{"Обычная"=>0,"Плотная"=>1,"Карточки"=>2,"Прозрачная плёнка"=>3,_=>4}).ToArray();
                if(indices!=null)
                    foreach(var o in Feature(caps,id)!.Elements(Schema+"Option"))
                        if(Label(o) is {} label && KyoceraPaper.IndexFor(Id(o)) is int index)
                            indices[label]=index;
            }
            result.Add(key,["По профилю",..list]);
        }
        return result;
    }
    public static bool IsFeature(string name)=>Keys.ContainsKey(name);
    public static bool Requested(Dictionary<string,string> settings)=>Keys.Keys.Any(k=>settings.GetValueOrDefault(k,"По профилю")!="По профилю");
    public void CheckLayout(byte[] mode)
    {
        var xml=Read(mode);
        string? n=Feature(xml,"JobNUpAllDocumentsContiguously")?.Descendants(Schema+"ScoredProperty")
            .FirstOrDefault(p=>Id(p)=="PagesPerSheet")?.Value;
        if((int.TryParse(n,out int count) && count>1) || Current(xml,"JobBindAllDocuments")=="Booklet")
            throw new IOException("В драйвере включено размещение нескольких страниц или брошюра. Выключи его в пресете, чтобы не применять раскладку дважды.");
    }
    public byte[] Apply(byte[] original,Dictionary<string,string> settings,Func<byte[],byte[]> normalize,
        Func<byte[],KxSelection,byte[]> configure)
    {
        var initial=Read(original);
        var xml=new XDocument(initial);
        var caps=Read(null);
        var expected=new Dictionary<string,string>();
        foreach(var (key,id) in Keys)
        {
            string wanted=settings.GetValueOrDefault(key,"По профилю");
            if(wanted=="По профилю") continue;
            var option=Feature(caps,id)?.Elements(Schema+"Option").FirstOrDefault(o=>Label(o)==wanted);
            var target=Feature(xml,id)?.Element(Schema+"Option");
            if(option==null || target==null) throw new IOException($"Драйвер не предлагает «{key} · {wanted}».");
            var name=option.Attribute("name")!.Value.Split(':');
            var ns=option.GetNamespaceOfPrefix(name[0])!;
            var prefix=target.GetPrefixOfNamespace(ns)??throw new IOException($"Недоступен параметр «{key}».");
            // EcoPrintLevel is valid only for On. Off must not inherit its
            // ParameterRef, otherwise the KX provider rejects the entire delta.
            if(id=="JobEcoPrint" && Id(option)=="Off")target.RemoveNodes();
            target.SetAttributeValue("name",prefix+":"+Id(option));
            expected[key]=Id(option);
        }
        // Recompute the delta from the actual mode after each driver pass.
        byte[] ApplyChanges(byte[] mode,XDocument current,bool skipScreen=false)
        {
            var changed=expected.Where(pair=>(!skipScreen || Keys[pair.Key]!="JobScreenMode") &&
                Current(current,Keys[pair.Key])!=pair.Value).Select(pair=>Feature(xml,Keys[pair.Key])).ToArray();
            if(changed.Length==0)return mode;
            var delta=new XDocument(new XElement(xml.Root!.Name,xml.Root.Attributes(),changed));
            return normalize(Convert(Merge(current,delta)));
        }
        var result=ApplyChanges(original,initial);
        var accepted=Read(result);
        const string quality="Качество Kyocera";
        bool screenChanged=expected.TryGetValue(quality,out var screen) && Current(accepted,Keys[quality])!=screen;
        bool ecoOff=expected.GetValueOrDefault("EcoPrint")=="Off" && Current(accepted,"JobEcoPrint")=="On";
        if(screenChanged || ecoOff)
        {
            var before=accepted;
            result=normalize(configure(result,new(screenChanged?settings[quality]:null,ecoOff)));
            accepted=Read(result);
            // KX can reset GlossMode while committing the graphics dialog.
            // Keep its new snapshot and reapply the rest of this job's ticket.
            if(expected.Count>1)
            {
                result=ApplyChanges(result,accepted,true);
                accepted=Read(result);
            }
            foreach(var feature in before.Root!.Elements(Schema+"Feature"))
            {
                string id=Id(feature);
                if(!expected.Keys.Any(key=>Keys[key]==id) && Current(before,id)!=Current(accepted,id))
                    throw new IOException("Драйвер KX изменил другие параметры задания. Проверь пресет.");
            }
        }
        foreach(var (key,value) in expected)
            if(Current(accepted,Keys[key])!=value)
            {
                var opt=Feature(caps,Keys[key])?.Elements(Schema+"Option").FirstOrDefault(o=>Id(o)==Current(accepted,Keys[key]));
                string offered=opt==null?"не задано":Label(opt)??"не задано";
                throw new IOException($"Драйвер не подтвердил «{key} · {settings[key]}». Получено «{offered}». Проверь лоток и совместимость настроек или выбери «По профилю».");
            }
        return result;
    }
}