using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Xml.Linq;

namespace Audion.Print;

// Per-job conversion via the native Windows PrintTicket provider. No persistent driver edits.
internal sealed class HpTicket : IDisposable
{
    const string Api = "prntvpt.dll";
    [DllImport(Api, CharSet = CharSet.Unicode)] static extern int PTOpenProvider(string printer, uint version, out IntPtr provider);
    [DllImport(Api)] static extern int PTCloseProvider(IntPtr provider);
    [DllImport(Api)] static extern int PTReleaseMemory(IntPtr memory);
    [DllImport(Api)] static extern int PTConvertDevModeToPrintTicket(IntPtr provider, uint size, byte[] mode, int scope, IStream stream);
    [DllImport(Api)] static extern int PTConvertPrintTicketToDevMode(IntPtr provider, IStream stream, int baseMode, int scope, out uint size, out IntPtr data, IntPtr error);
    [DllImport("ole32.dll")] static extern int CreateStreamOnHGlobal(IntPtr handle, bool free, out IStream stream);

    static readonly XNamespace Psf = "http://schemas.microsoft.com/windows/2003/08/printing/printschemaframework";
    static readonly XNamespace Psk = "http://schemas.microsoft.com/windows/2003/08/printing/printschemakeywords";
    static readonly XNamespace Hp = "http://schemas.hp.com/lfp/ptpc/2006/1";
    static readonly Dictionary<string,string> Names = new()
    {
        ["Использовать настройки принтера"] = "AutoSelect",
        ["Обычная бумага"] = "Plainpaper",
        ["Бумага с покрытием"] = "CoatedPaper",
        ["Плотная бумага с покрытием"] = "HeavyweightCoatedpaper",
        ["Копировальная бумага HP"] = "HPNaturalTracingPaper",
        ["Глянцевая фотобумага"] = "PhotoGlossPaper",
        [Roll.Satin] = "PhotoSemiGlossSatinPaper",
        ["Матовая фотобумага"] = "PhotoMattePaper",
        ["Прозрачный диапозитив"] = "TransparentClearFilm",
        ["Материалы для просмотра с задней подсветкой"] = "BacklitMaterial"
    };
    public static string Code(string paper) => Names.TryGetValue(Roll.DriverName(paper), out var code)
        ? code : throw new IOException($"HP не подтвердил режим «{paper}».");
    readonly IntPtr provider;
    public HpTicket(string printer) => Marshal.ThrowExceptionForHR(PTOpenProvider(printer, 1, out provider));
    public void Dispose() => PTCloseProvider(provider);
    static XName Name(XElement node)
    {
        var parts = ((string?)node.Attribute("name") ?? "").Split(':');
        if (parts.Length != 2 || node.GetNamespaceOfPrefix(parts[0]) is not XNamespace ns)
            throw new IOException("Некорректный параметр PrintTicket.");
        return ns + parts[1];
    }
    static XElement Option(XDocument doc, string key)
    {
        var id=(key=="JobDisableAutoCutter"?Hp:Psk)+key;
        return doc.Root!.Elements(Psf+"Feature").SingleOrDefault(n=>Name(n)==id)?.Element(Psf+"Option")
            ?? throw new IOException($"В драйвере HP отсутствует параметр {key}.");
    }

    XDocument Decode(byte[] mode)
    {
        Marshal.ThrowExceptionForHR(CreateStreamOnHGlobal(0,true,out var stream));
        try
        {
            Marshal.ThrowExceptionForHR(PTConvertDevModeToPrintTicket(provider,(uint)mode.Length,mode,2,stream));
            stream.Stat(out var stat,1);
            if (stat.cbSize is <= 0 or > 8388608) throw new IOException("Недопустимый размер PrintTicket.");
            byte[] data = new byte[stat.cbSize];
            stream.Seek(0,0,0);
            stream.Read(data,data.Length,0);
            return XDocument.Load(new MemoryStream(data));
        }
        finally { if (OperatingSystem.IsWindows()) Marshal.ReleaseComObject(stream); }
    }

    public void Verify(byte[] mode, int slot, int bin, string paper, int form)
    {
        var doc = Decode(mode);
        if (Name(Option(doc,"PageMediaType")) != Hp + Code(paper) ||
            Name(Option(doc,"JobInputBin")) != Hp + $"Roll{slot}" ||
            BitConverter.ToInt16(mode,88) != bin || BitConverter.ToInt16(mode,78) != form ||
            BitConverter.ToInt16(mode,76) != 1 || BitConverter.ToInt16(mode,84) != 100 ||
            BitConverter.ToInt16(mode,86) != 1 || BitConverter.ToInt16(mode,92) != 2)
            throw new IOException($"Драйвер изменил параметры. Запрошены {paper}, гнездо {slot}. Получены {Name(Option(doc,"PageMediaType")).LocalName}, {Name(Option(doc,"JobInputBin")).LocalName}, {string.Join(", ", new[]{88,78,76,84,86,92}.Select(i=>BitConverter.ToInt16(mode,i)))}.");
    }
    static void SetQuality(XDocument doc,string quality,string? paper)
    {
        doc.Root!.SetAttributeValue(XNamespace.Xmlns+"audionpsk",Psk.NamespaceName);
        Option(doc,"PageOutputQuality").ReplaceWith(new XElement(Psf+"Option",
            new XAttribute("name","audionpsk:"+PlotQuality.Code(quality,paper))));
    }
    public byte[] ForPlot(byte[] mode,string? quality,string? paper,Func<byte[],byte[]> restore)
    {
        var doc=Decode(mode);
        var media=Name(Option(doc,"PageMediaType"));
        if(paper!=null)
        {
            media=Hp+Code(paper);
            doc.Root!.SetAttributeValue(XNamespace.Xmlns+"audionhp",Hp.NamespaceName);
            Option(doc,"PageMediaType").ReplaceWith(new XElement(Psf+"Option",new XAttribute("name","audionhp:"+media.LocalName)));
        }
        if(media==Hp+"PhotoMattePaper")paper="Матовая фотобумага";
        if(quality!=null)SetQuality(doc,quality,paper);
        var result=restore(Encode(doc));
        var actual=Decode(result);
        foreach(string key in new[]{"PageMediaType","PageOutputQuality","PageScaling","JobInputBin","PageOrientation","PageOutputColor","JobDisableAutoCutter"})
            if(Name(Option(actual,key))!=Name(Option(doc,key)))
                throw new IOException($"HP изменил параметр {key}. Проверь формат, подачу и качество печати.");
        return result;
    }
    public byte[] Apply(DriverProfiles driver, byte[] mode, int slot, int bin, string paper, int form,string? quality=null)
    {
        var doc = Decode(mode);
        doc.Root!.SetAttributeValue(XNamespace.Xmlns + "audionhp", Hp.NamespaceName);
        Option(doc,"PageMediaType").ReplaceWith(new XElement(Psf+"Option",new XAttribute("name","audionhp:"+Code(paper))));
        Option(doc,"JobInputBin").ReplaceWith(new XElement(Psf+"Option",new XAttribute("name","audionhp:Roll"+slot)));
        if(quality!=null)SetQuality(doc,quality,paper);
        var result=driver.SingleA1(form,bin,Encode(doc));
        Verify(result,slot,bin,paper,form);
        if(quality!=null && Name(Option(Decode(result),"PageOutputQuality"))!=Psk+PlotQuality.Code(quality,paper))
            throw new IOException("HP изменил качество печати.");
        return result;
    }
    byte[] Encode(XDocument doc)
    {
        using var buffer = new MemoryStream();
        doc.Save(buffer);
        var bytes = buffer.ToArray();
        Marshal.ThrowExceptionForHR(CreateStreamOnHGlobal(0,true,out var stream));
        IntPtr data = 0;
        try
        {
            stream.Write(bytes,bytes.Length,0);
            stream.Seek(0,0,0);
            Marshal.ThrowExceptionForHR(PTConvertPrintTicketToDevMode(provider,stream,0,2,out uint size,out data,0));
            if (size is < 102 or > 4194304 || data == 0) throw new IOException("Недопустимый DEVMODE.");
            byte[] result = new byte[size];
            Marshal.Copy(data,result,0,result.Length);
            return result;
        }
        finally { if (data != 0) PTReleaseMemory(data); if (OperatingSystem.IsWindows()) Marshal.ReleaseComObject(stream); }
    }
}