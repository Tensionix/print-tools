using System.Runtime.InteropServices;
using System.Text.Json;
namespace Audion.Print;

internal record DocumentPage(int Number, PageSize Original, Placement Output);
internal record CheckedFile(string Path, DocumentPage[] Pages,int? OriginalPages=null);
internal sealed partial class DocumentEngine : IDisposable
{
    // PDFium is not thread-safe. Keep all handles, including WIC objects, on one worker per operation.
    static readonly object Gate=new();
    readonly PrintDraft draft;
    JobIcc? icc;
    public string? ColourSummary=>icc?.Summary;
    bool Managed=>Setting("Цветовой профиль","Драйвер")!="Драйвер";
    OfficeProof? office;
    public OfficeInfo[]? Office=>office?.Info;
    readonly QueueInfo queue;
    byte[] mode;
    readonly KyoceraHalftone halftone=new();
    readonly List<FileStream> inputs=[];
    readonly List<FileStream> leases=[];
    readonly List<CheckedFile> files=[];
    readonly int dpi,brightness;
    readonly bool isPdf, viaPdf, vector, mediaBox, duplex;
    int consumed;
    readonly int? onlySide;
    public string[] Geometry()=>Sets.SelectMany((set,i)=>set.Sides.Select(side=>
    {
        string geometry=Shape(AreaFor(i),side);
        if(icc!=null)geometry=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            JsonSerializer.SerializeToUtf8Bytes(new{geometry,icc.Signature,brightness})));
        if(office==null)return geometry;
        // Tie a reprint to the original document even when the edited page has identical dimensions.
        var originals=side.Items.Select(item=>item.File).Distinct().Select(office.Hash);
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            JsonSerializer.SerializeToUtf8Bytes(new{geometry,originals})));
    })).ToArray();
    internal static string Shape(PaperArea paper,PrintedSide side)=>Convert.ToHexString(
        System.Security.Cryptography.SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new{paper,side})));
    internal static SheetSet SelectSide(SheetSet[] all,int index)
    {
        if(index>=0)foreach(var set in all)
        {
            if(index<set.Sides.Length)
            {
                var side=set.Sides[index];
                if(side.Items.Length==0)throw new IOException("Это пустая сторона. Выбери сторону с изображением.");
                return new(set.Title,[side]);
            }
            index-=set.Sides.Length;
        }
        throw new IOException("Выбранная сторона отсутствует. Проверь документ.");
    }
    public PaperArea Paper {get;private set;}
    public IReadOnlyList<CheckedFile> Files=>files;
    public string Method=>office!=null?draft.Format+" → PDF → PDFium":roll!=null?(vector?"PDFium → GDI · WIC → GDI":"PDFium · WIC → растр"):vector?"PDFium → GDI":viaPdf?"PDF без потерь → PDFium → растр":isPdf?"PDFium → растр":"WIC → GDI";
    public long Pages=>onlySide!=null?Sets.Sum(s=>s.Sides.Sum(p=>p.Items.LongLength)):files.Sum(f=>(long)f.Pages.Length)*draft.Copies;
    public SheetSet[] Sets {get;private set;}=[];
    public long Sheets=>Sets.Sum(s=>duplex?(s.Sides.LongLength+1)/2:s.Sides.LongLength)*draft.Copies;
    public int SideCount=>Sets.Sum(s=>s.Sides.Length);
    bool Collate=>Setting("Разбор по копиям","Да")=="Да";
    public long Jobs=>Sets.LongLength*(Collate?draft.Copies:1);
    long PlannedSides=>(long)SideCount*draft.Copies+(!Collate && duplex?
        Sets.LongCount(set=>set.Sides.Length%2==1)*(draft.Copies-1):0);
    public long Separators=>Setting("Прокладка плёнки","") is "Вставить чистый лист" or "Печать на подложке"?Sheets:0;
    public string DeviceSummary {get;}
    public object Report()=>new {calculationOnly=true,submitted=false,colour=icc?.Report(),ColourSummary,Office,onlySide,geometry=Geometry(),device=queue.Name,DeviceSummary,Method,Paper,draft.Copies,Pages,Sheets,files,Sets,Jobs,Separators,Collate,Feed,LoadPrompt,roll=RollReport()};
    string Setting(string name,string fallback)=>draft.Settings.GetValueOrDefault(name,fallback);
    string Pick(string name,params string[] choices)
    {
        string value=Setting(name,choices[0]);
        return choices.Contains(value)?value:throw new ArgumentException($"Параметр «{name}» пока не поддерживается. Выбери «{choices[0]}».");
    }
    internal static string FormName(Form f)=>$"{f.Name}  ·  {f.Width:0.#} × {f.Height:0.#} мм";
    public static int[] Range(string value,int count)
    {
        if(count<1) throw new InvalidDataException("Нет страниц.");
        if(DocumentType.RangeCount(value)==null) return Enumerable.Range(1,count).ToArray();
        var result=new List<int>();
        foreach(string part in value.Replace('–','-').Split(','))
        {
            var ends=part.Split('-'); int first=int.Parse(ends[0]),last=int.Parse(ends[^1]);
            if(last>count) throw new InvalidDataException($"Запрошена страница {last}, в документе всего {count}.");
            result.AddRange(Enumerable.Range(first,last-first+1));
        }
        return result.ToArray();
    }
    // Asking WIC for columns of a compressed PNG can restart decoding for every column.
    // Read consecutive rows instead. Quarter-turn each bounded tile into its final position.
    internal static void Tiles(IPageSource source,Placement p,int brightness,CancellationToken stop,Action<byte[],int,int,int,int> draw)
    {
        if(!p.Turn || source is not WicPages)
        {
            Bands(source,p,brightness,stop,(bytes,top,rows)=>draw(bytes,0,top,p.Width,rows));
            return;
        }
        var native=p with {Width=p.Height,Height=p.Width,Turn=false};
        byte[]? rotated=null;
        Bands(source,native,brightness,stop,(bytes,top,rows)=>
        {
            rotated??=new byte[bytes.Length];
            var src=MemoryMarshal.Cast<byte,int>(bytes);
            var dst=MemoryMarshal.Cast<byte,int>(rotated.AsSpan());
            for(int block=0;block<native.Width;block+=32)
                for(int y=0;y<rows;y++)
                    for(int x=block;x<Math.Min(block+32,native.Width);x++)
                        dst[x*rows+rows-1-y]=src[y*native.Width+x];
            draw(rotated,p.Width-top-rows,0,rows,native.Width);
        });
    }
    public static void Bands(IPageSource source,Placement p,int brightness,CancellationToken stop,Action<byte[],int,int> draw)
    {
        const int limit=8*1024*1024;
        int stride=checked(p.Width*4);
        if(stride>limit) throw new IOException("Строка изображения превышает 8 МиБ.");
        int step=Math.Min(p.Height,limit/stride);
        byte[] buffer=new byte[step*stride];
        for(int top=0;top<p.Height;)
        {
            stop.ThrowIfCancellationRequested();
            int rows=Math.Min(step,p.Height-top);
            source.Band(p,top,rows,buffer);
            if(brightness!=0)
                for(int i=0;i<rows*stride;i++)
                    if((i&3)!=3) buffer[i]=(byte)(buffer[i]+(brightness>0?255-buffer[i]:buffer[i])*brightness/100);
            draw(buffer,top,rows);
            top+=rows;
        }
    }

    DocumentEngine(PrintDraft item,QueueInfo q,int? part)
    {
        onlySide=part;
        if(part.HasValue && (part.Value<0 || item.Copies!=1))throw new ArgumentException("Выбери одну сторону и один экземпляр.");
        item.Validate();
        if(PlotQuality.Supported(q) && item.Media!="roll")
            throw new ArgumentException("Для плоттера HP нужен черновик с рулонной подачей.");
        var settings=item.Media=="roll"?RollFeed.Normalize(item.Settings,PlotQuality.Supported(q)):item.Settings;
        bool native=OfficeProof.IsOffice(item.Format);
        if(native && (item.Media!="sheet" || !OfficeProof.Available(item.Format,q,DocumentType.IsPlotter(q,"",""))))
            throw new ArgumentException("Для проверки Office выбери один листовой принтер. Для Microsoft Print to PDF есть отдельный режим PowerPoint.");
        if(native)settings=OfficeProof.Options(item);
        item=item with { Settings=Imposition.Effective(settings) };
        if(item.Media=="roll")item.Settings.TryAdd(RollFeed.Key,RollFeed.Auto);
        draft=item; queue=q;
        if(!q.Active || item.Device!=q.Name || !native && item.Format is not ("PDF" or "Изображения" or RollOptions.Format) || item.Media=="disc")
            throw new ArgumentException("Выбери PDF или изображения и одну доступную очередь для бумаги.");
        if(item.Profile is {} preset && (preset.Version!=q.Version || preset.Driver!=q.Driver || preset.Port!=q.Port))
            throw new IOException("Профиль от другого драйвера.");
        if(item.Format==RollOptions.Format)
        {
            var equipment=Automation.EquipmentNow();
            if(!DocumentType.IsPlotter(q,equipment.Left,equipment.Right))throw new ArgumentException("Выбери один плоттер.");
            roll=RollOptions.Read(item.Settings);
            mode=[];
            Paper=Estimated(roll.FormWidth(null),roll.Limit+16);
            mediaBox=true;
            Pick("Разбор по копиям","Да");Pick("Стороны","Односторонняя");Pick("Масштаб","100%");
            if(Pick("Размер оригинала","По DPI файла","Задать DPI")=="Задать DPI" &&
                (!int.TryParse(Setting("DPI",""),out dpi)||dpi<1))throw new ArgumentException("Проверь DPI.");
            if(!int.TryParse(Setting("Яркость","0"),out brightness)||brightness is < -100 or >100)
                throw new ArgumentException("Проверь яркость.");
            vector=item.Files.Any(IsPdfPath) && Pick("Обработка PDF","Сохранить вектор","Как изображение")=="Сохранить вектор";
            if(vector && Managed)throw new ArgumentException("Для ICC выбери обработку PDF «Как изображение».");
            if(vector && brightness!=0)throw new ArgumentException("Для векторного PDF оставь яркость 0.");
            DeviceSummary=$"{Setting(RollFeed.Key,RollFeed.Auto)} · {Setting("Бумага","По профилю")} · {Setting(PlotQuality.Label,"По профилю")} · временные форматы";
            return;
        }
        if(!PlotQuality.Supported(q))Pick("Бумага","По профилю");
        Pick("Разбор по копиям","Да","Нет");
        if(Setting("Прокладка плёнки","По профилю")!="По профилю" && Setting("Тип бумаги","По профилю")!="Прозрачная плёнка")
            throw new ArgumentException("Прокладка доступна для прозрачной плёнки.");
        if(Setting("Тип бумаги","По профилю")=="Прозрачная плёнка" && Setting("Стороны","Односторонняя")!="Односторонняя")
            throw new ArgumentException("Для прозрачной плёнки выбери одностороннюю печать.");
        Pick("Деление","Целиком"); Pick("Ширина печати","Авто"); Pick("Цветовой профиль",Colour.Names);
        Pick("Ориентация","Авто","Книжная","Альбомная");
        Pick("Режим цвета","По профилю","Цветная","Чёрно-белая");
        if(item.Media!="sheet" && Setting(Imposition.Layout,Imposition.One)!=Imposition.One)
            throw new ArgumentException("Компоновка страниц доступна на листовом принтере.");
        duplex=part==null && Pick("Стороны","Односторонняя","Дуплекс · длинный край","Дуплекс · короткий край")!="Односторонняя";
        isPdf=item.Format=="PDF" || native;
        viaPdf=!isPdf && Pick("Подготовка","PDF без потерь","Напрямую")=="PDF без потерь";
        if(!isPdf && Pick("Размер оригинала","По DPI файла","Задать DPI")=="Задать DPI" &&
           (!int.TryParse(Setting("DPI",""),out dpi)||dpi<1)) throw new ArgumentException("Проверь DPI.");
        mediaBox=isPdf && Pick("Область страницы","По рамке обрезки","Полная страница")=="Полная страница";
        if(!int.TryParse(Setting("Яркость","0"),out brightness) || brightness is < -100 or >100)
            throw new ArgumentException("Проверь яркость.");
        vector=isPdf && Pick("Обработка PDF","Сохранить вектор","Как изображение")=="Сохранить вектор";
        if(vector && Managed)throw new ArgumentException("Для ICC выбери обработку PDF «Как изображение».");
        if(vector && brightness!=0) throw new ArgumentException("Для векторного вывода укажи яркость 0. Для коррекции яркости выбери «Как изображение».");
        var options=Probe.Options(q.Name);
        if(duplex && !options.Duplex) throw new IOException("Дуплекс недоступен в этой очереди.");
        mode=new DriverProfiles(q).ForDocument(item.Profile?.Name,DriverSettings,options,halftone);
        using var dc=new DocumentGdi(q.Name,mode,Managed);
        Paper=dc.Paper;
        int Read(int offset)=>BitConverter.ToInt16(mode,offset);
        var form=options.Forms.FirstOrDefault(f=>f.Id==Read(78));
        if(form!=null && Setting("Формат бумаги","По профилю")!="По профилю")
        {
            double w=Paper.PhysicalX*25.4/Paper.DpiX,h=Paper.PhysicalY*25.4/Paper.DpiY;
            if(Math.Abs(Math.Max(w,h)-Math.Max(form.Width,form.Height))>1 ||
               Math.Abs(Math.Min(w,h)-Math.Min(form.Width,form.Height))>1)
                throw new IOException("Драйвер подменил размер бумаги.");
        }
        if(!duplex && (BitConverter.ToInt32(mode,72)&4096)!=0 && Read(94)>1)
            throw new IOException("В драйвере осталась включена двусторонняя печать.");
        var bin=options.Bins.FirstOrDefault(b=>b.Id==Read(88))?.Name ?? "по драйверу";
        if(item.Media=="roll")bin=Setting(RollFeed.Key,RollFeed.Auto);
        string color=(BitConverter.ToInt32(mode,72)&2048)==0?"Цвет по драйверу":Read(92)==2?"Цветная":"Чёрно-белая";
        DeviceSummary=$"{form?.Name ?? "Формат драйвера"}  ·  {bin}  ·  {(part!=null?"Односторонняя":Setting("Стороны","Односторонняя"))}  ·  {color}";
        if(item.Settings.TryGetValue(PlotQuality.Label,out var plotQuality))DeviceSummary+="  ·  "+plotQuality;
        if(Setting("Бумага","По профилю")!="По профилю")DeviceSummary+="  ·  "+Setting("Бумага","");
        var quality=Setting("Качество Kyocera","По профилю");
        if(quality!="По профилю")DeviceSummary+=$"  ·  Экран полутонов KX · {quality}";
    }
    public static DocumentEngine Prepare(PrintDraft item,QueueInfo q,CancellationToken stop,bool verifyForms=false,HpMedia[]? media=null,int? onlySide=null)
    {
        stop.ThrowIfCancellationRequested();
        DocumentEngine job;
        lock(Gate)job=new DocumentEngine(item,q,onlySide);
        try
        {
            job.icc=JobIcc.Create(job.draft.Settings);
            if(OfficeProof.IsOffice(item.Format))
            {
                job.office=new OfficeProof();
                job.office.Prepare(item,job.Paper,stop);
            }
            lock(Gate)
            {
                foreach(string path in item.Files)
                {
                    stop.ThrowIfCancellationRequested();
                    try { job.Add(path,stop); }
                    catch(Exception ex) when(ex is not OperationCanceledException)
                    { throw new IOException($"{Path.GetFileName(path)} · {ex.Message}",ex); }
                }
                stop.ThrowIfCancellationRequested();
                if(job.roll!=null)job.BuildRoll(verifyForms,stop,media??[]);
                else
                {
                    job.Sets=Imposition.Make(job.Paper,job.files,job.draft.Settings,!job.isPdf);
                    if(onlySide is int n)job.Sets=[SelectSide(job.Sets,n)];
                    job.ChooseRoll(media??[]);
                }
                return job;
            }
        }
        catch { job.Dispose(); throw; }
    }
    static bool IsPdfPath(string path)=>Path.GetExtension(path).Equals(".pdf",StringComparison.OrdinalIgnoreCase);
    IPageSource Open(int index)=> isPdf || viaPdf || roll!=null && IsPdfPath(inputs[index].Name) ? new PdfPages(inputs[index],mediaBox,viaPdf?null:icc) : new WicPages(inputs[index].Name,dpi,icc);
    void Add(string path,CancellationToken stop)
    {
        var original=File.Open(office?.Pdf(files.Count)??path,FileMode.Open,FileAccess.Read,FileShare.Read);
        leases.Add(original);
        string range=Setting("Страницы","");
        int[] order;
        int originalPages;
        if(viaPdf)
        {
            using var wic=new WicPages(path,dpi,icc);
            originalPages=wic.Count;
            order=Range(range,originalPages);
            var temp=new FileStream(Path.Combine(Path.GetTempPath(),$"Audion-{Guid.NewGuid():N}.pdf"),
                FileMode.CreateNew,FileAccess.ReadWrite,FileShare.Read,65536,FileOptions.DeleteOnClose);
            leases.Add(temp);
            ImagePdf.Write(temp,original,wic,order,stop);
            inputs.Add(temp);
        }
        else { inputs.Add(original); order=[]; originalPages=0; }
        using var pages=Open(files.Count);
        if(office?.Info[files.Count] is {Slides:{} slides} info)
        {
            if(info.SlideCount!=pages.Count)throw new IOException("Число слайдов и страниц PowerPoint не совпало.");
            originalPages=pages.Count;
            order=slides;
        }
        else if(!viaPdf){originalPages=pages.Count;order=Range(range,originalPages);}
        else if(order.Length!=pages.Count) throw new InvalidDataException("Число страниц в промежуточном PDF изменилось.");
        var result=new List<DocumentPage>();
        foreach(int number in order)
        {
            stop.ThrowIfCancellationRequested();
            var size=pages.Select(viaPdf?result.Count+1:number);
            var p=Paper.Fit(size,"Вписать",false);
            // Check decodability of each selected page, not just its file header.
            var test=Thumbnail(p,160);
            Tiles(pages,test,0,stop,(_,_,_,_,_)=>{});
            result.Add(new(number,size,p));
        }
        files.Add(new(Path.GetFullPath(path),result.ToArray(),originalPages));
    }
    static Placement Thumbnail(Placement p,int side)
    {
        double k=side/(double)Math.Max(p.Width,p.Height);
        return new(0,0,Math.Max(1,(int)Math.Round(p.Width*k)),Math.Max(1,(int)Math.Round(p.Height*k)),p.Turn,k);
    }
    internal static void CheckPdf(string path,int expected)
    {
        lock(Gate)
        {
            using var file=File.OpenRead(path);
            using var pdf=new PdfPages(file,true);
            if(pdf.Count!=expected)throw new IOException($"В PDF {pdf.Count} стр., ожидалось {expected}.");
            for(int n=1;n<=pdf.Count;n++)pdf.Select(n);
        }
    }

    public static async Task<object> Proof(string path,bool verifyForms=false,int? onlySide=null)
    {
        var input=JsonSerializer.Deserialize<PrintDraft>(await File.ReadAllTextAsync(path),Program.Json)
            ?? throw new ArgumentException("Пустой черновик.");
        var q=(await QueueInfo.Read()).FirstOrDefault(x=>x.Name==input.Device && x.Active)
            ?? throw new IOException("Укажи конкретную доступную очередь.");
        if(onlySide.HasValue)input=input with {Copies=1};
        using var job=Prepare(input,q,default,verifyForms,await RollFeed.Read(input,q),onlySide);
        return job.Report();
    }
    void VerifyMode(DriverProfiles driver)
    {
        var current=driver.ForDocument(draft.Profile?.Name,DriverSettings,Probe.Options(queue.Name),halftone);
        if(!current.SequenceEqual(mode)) throw new IOException("Настройки изменились. Повтори проверку.");
    }

    internal static IEnumerable<(int Set,int Copy)> JobOrder(int sets,int copies,bool completeKits)
    {
        if(completeKits)
        {
            for(int copy=1;copy<=copies;copy++)
                for(int set=0;set<sets;set++) yield return (set,copy);
        }
        else
        {
            for(int set=0;set<sets;set++)
                for(int copy=1;copy<=copies;copy++) yield return (set,copy);
        }
    }

    // Sending is only reachable from the confirmation dialog, never from a draft or CLI proof.
    public Task<int[]> Send(CancellationToken stop,IProgress<string> progress)
    {
        var journal=Path.Combine(Program.Local,"document-jobs",Guid.NewGuid().ToString("N")+".json");
        return Dispatch(stop,progress,
            f=>new DocumentGdi(queue.Name,roll==null?mode:rollModes[f].Mode,Managed),
            entry=>Materials.Save(journal,entry,compact:true));
    }

    async Task<int[]> Dispatch(CancellationToken stop,IProgress<string> progress,
        Func<int,IDocumentOutput> open,Action<object> save)
    {
        if(Interlocked.Exchange(ref consumed,1)!=0)
            throw new InvalidOperationException("Для повторной печати заново проверь тираж.");
        stop.ThrowIfCancellationRequested();
        if(OfficeProof.IsOffice(draft.Format))
        {
            var batch=office??throw new InvalidOperationException("Временный PDF уже закрыт.");
            await Task.Run(()=>batch.Verify(draft.Files,stop),stop);
        }
        var driver=new DriverProfiles(queue);
        await driver.CheckQueue();
        await RecheckFeed();
        return await Task.Run(()=>
        {
            lock(Gate)
            {
                icc?.Verify();
                if(roll!=null)CheckRollModes(driver);else VerifyMode(driver);
                stop.ThrowIfCancellationRequested();
                var jobs=new List<int>();
                var at=DateTime.Now;
                var sources=files.Select((f,index)=>{
                    var numbers=onlySide==null?f.Pages.Select(p=>p.Number).ToArray():
                        Sets[0].Sides[0].Items.Where(p=>p.File==index).Select(p=>p.Number).Distinct().ToArray();
                    return new {f.OriginalPages,selected=numbers.Length,range=JournalReport.PageRange(numbers),
                        officeDetail=office?.Info[index].Detail,sourceHash=office?.Hash(index)};
                }).ToArray();
                var request=draft with {Files=files.Select(f=>f.Path).ToArray()};
                var geometry=Geometry();
                var rollInfo=RollReport(true);
                var sets=Sets.Select(s=>s.Sides.SelectMany(side=>side.Items).Select(item=>item.File).Distinct().ToArray()).ToArray();
                var sentSets=new List<int>();
                long sentSides=0;
                int? activeSet=null;
                void Record(string state,int? active=null)=>save(new{schema=2,at,updated=DateTime.Now,state,active,activeSet,jobs,
                    draft=request,colour=icc?.Report(),ColourSummary,sources,geometry,onlySide,sets,sentSets,Pages,Sheets,plannedSides=PlannedSides,sentSides,
                    queue.Driver,queue.Version,DeviceSummary,Method,Paper,Feed,roll=rollInfo});
                int? pending=null;
                try
                {
                    Record("Подтверждено");
                    foreach(var (f,copy) in JobOrder(Sets.Length,Collate?draft.Copies:1,roll!=null))
                    {
                        stop.ThrowIfCancellationRequested();
                        var file=Sets[f];
                        using var dc=open(f);
                        if(dc.Paper!=AreaFor(f)) throw new IOException("Изменилась печатная область.");
                        var indices=sets[f];
                        var name=indices.Length==0?file.Title:Path.GetFileName(files[indices[0]].Path);
                        if(indices.Length>1)name+=$" +{indices.Length-1}";
                        if(roll!=null)name+=$" · лента {(onlySide??f)+1}";
                        stop.ThrowIfCancellationRequested();
                        pending=dc.Begin(name);activeSet=f;
                        if(Feed?.Selected is {} stock)PaperAdvice.Track(queue.Name,pending.Value,name,stock);
                        if(temporary!=null)temporary.Submitted=true;
                        Record("Передача",pending);
                        int written=0;
                        foreach(var side in Collate?file.Sides:Imposition.RepeatSheets(file.Sides,draft.Copies,duplex))
                        {
                            stop.ThrowIfCancellationRequested();
                            progress.Report($"{name} · {(Collate?copy:draft.Copies)}/{draft.Copies} · {side.Caption}");
                            dc.Page(dcHandle=>Visit(side,stop,(source,p)=>DocumentGdi.Render(dcHandle,source,p,vector && source is PdfPages,brightness,stop,roll!=null),
                                (x,y,u,v)=>DocumentGdi.Mark(dcHandle,x,y,u,v)),stop);
                            written++;
                        }
                        stop.ThrowIfCancellationRequested();
                        dc.Finish();
                        sentSides+=written;
                        jobs.Add(pending.Value); sentSets.Add(f); pending=null; activeSet=null;
                        Record("Передано в Windows");
                    }
                    return jobs.ToArray();
                }
                catch(Exception ex)
                {
                    try { Record("Остановлено. Проверить очередь",pending); } catch(IOException) { }
                    throw new IOException($"{ex.Message} Передано в Windows заданий — {jobs.Count}. Проверь очередь перед повтором.",ex);
                }
            }
        });
    }
    public void Dispose()
    {
        lock(Gate)
        {
            foreach(var stream in leases) stream.Dispose();
            leases.Clear();
            icc?.Dispose();icc=null;
            temporary?.Dispose(); temporary=null;
        }
        office?.Dispose();office=null;
    }
}
