using System.Text.Json;
namespace Audion.Print;

// Versioned input from chat/Visualize. Output stays compatible with the native GUI files.
internal sealed record JobInput(int Schema,string Device,string Format,string[]? Files=null,string[]? Folders=null,
    int Copies=1,string? Preset=null,Dictionary<string,string>? Settings=null,LayoutInput? Layout=null);
internal sealed record LayoutInput(string Mode="scale",string Rotation="auto",int FitWidth=1050,string Crew="solo",
    decimal Overlap=0,decimal Edge=0,decimal Feed=0,bool Replenish=false,Roll[]? Rolls=null,string[]? ReportIds=null,
    Dictionary<string,Pin>? Pins=null,Dictionary<string,JobFeed>? Feeds=null,Colours? Colour=null,Dictionary<string,Rate>? Expenses=null);
internal record Route(string Name,string? Target,bool Roll,string[] Widths,QueueInfo? Queue,
    string[] Presets,string? Preferred,PrinterOptions? Options,[property:System.Text.Json.Serialization.JsonIgnore] DriverBook? Book=null)
{
    public bool Layout(DocumentType fmt)=>Target!=null && fmt.Name=="MapInfo";
    public bool Proof(DocumentType fmt)=>OfficeProof.Available(fmt.Name,Queue,Roll) || Queue!=null && (fmt.Name is ("PDF" or "Изображения") || Roll && fmt==DocumentType.Packed);
    public DraftField[] Fields(DocumentType fmt,bool disc=false)=>DraftCatalog.Fields(fmt,Queue,
        Roll && !Proof(fmt)?null:Options,Roll,Widths,disc?"CD/DVD":null);
    public PresetIntent? Profile(string? preset)
    {
        var name=preset??Preferred;
        if(name is null or "") return null;
        if(Queue==null || !Presets.Contains(name)) throw new ArgumentException("Нет пресета «"+name+"» для "+Name);
        return new(Name,Queue.Driver,Queue.Version,Queue.Port,name);
    }
    public PrintDraft Draft(DocumentType fmt,string[] paths,JobInput input)
    {
        if(fmt==DocumentType.Packed && !Proof(fmt))throw new ArgumentException("Для раскладки выбери один плоттер.");
        var settings=input.Settings??new();
        var preset=Profile(input.Preset);
        var defaults=Book?.Job(preset?.Name,fmt.Name);
        if(Roll && Proof(fmt))
        {
            settings=RollFeed.Normalize(settings,PlotQuality.Supported(Queue));
            if(defaults!=null)defaults=RollFeed.Normalize(defaults,PlotQuality.Supported(Queue));
        }
        bool disc=settings.GetValueOrDefault("Носитель")=="CD/DVD";
        Dictionary<string,string> values=new();
        foreach(var field in Fields(fmt,disc))
        {
            if(!field.Visible(values)) continue;
            string value=settings.GetValueOrDefault(field.Label,defaults?.GetValueOrDefault(field.Label)??field.Initial);
            if(value==null || field.Choices!=null && !field.Choices.Contains(value))
                throw new ArgumentException("Недоступное значение поля «"+field.Label+"». Проверь describe.");
            if(field.Label==PlotQuality.Label)PlotQuality.Code(value,values.GetValueOrDefault("Бумага"));
            values.Add(field.Label,value);
        }
        var unknown=settings.Keys.Except(values.Keys).ToArray();
        if(unknown.Length>0) throw new ArgumentException("Неизвестные или скрытые поля — "+string.Join(", ",unknown));
        var item=new PrintDraft(Name,fmt.Name,disc?"disc":Roll?"roll":"sheet",Profile(input.Preset),input.Copies,paths,Imposition.Effective(values));
        item.Validate();
        return item;
    }
}
internal static class Automation
{
    public const string Auto="Плоттеры · автоподбор",Both="Плоттеры · оба";
    public const string Commands="describe, devices, catalog, catalog-refresh, profiles, prepare, visualize, gui-draft, presentation-pdf, document-proof, document-preview, colour-proof, stats, history, plan, check, mapinfo-strips, mapinfo-repeat, mapinfo-proof, capacity, printers, widths, rolls, queue, server-queue, device-queue, supplies, paper, driver-check, gui, self-test, a1-check, a1-status";
    public static Equipment EquipmentNow()=>Materials.Read(Path.Combine(Program.Local,"equipment.json"),
        new Equipment("HP 7100 L","HP 7100 R",Roll.Standard(),new()));
    public static QueueInfo[] Queues()=>QueueInfo.Read().GetAwaiter().GetResult();
    public static Route Resolve(string id,Equipment e,QueueInfo[] devices)
    {
        var name=id switch { "L"=>e.Left,"R"=>e.Right,"auto"=>Auto,"both"=>Both,_=>id };
        QueueInfo? q=null;
        if(name is not (Auto or Both))
        {
            q=devices.SingleOrDefault(x=>x.Name.Equals(name,StringComparison.OrdinalIgnoreCase));
            if(q==null || !q.Active) throw new ArgumentException("Укажи точное имя доступной очереди из devices или L/R.");
            name=q.Name;
        }
        string? target=name==Auto?"auto":name==Both?"both":name==e.Left?"L":name==e.Right?"R":null;
        bool roll=q==null || DocumentType.IsPlotter(q,e.Left,e.Right);
        var widths=e.Rolls.Where(s=>s.Enabled && (q==null || s.Device==target)).Select(s=>s.WorkingWidth.ToString("0")+" мм").Distinct().ToArray();
        var book=q==null?new DriverBook(new()):new DriverProfiles(q).Read();
        return new(name,target,roll,widths,q,book.Presets.Keys.Order().ToArray(),book.Preferred,q==null?null:Probe.ForQueue(q),book);
    }
    // The panel only needs public choices. Never embed DEVMODE or file paths.
    static object[] PresetChoices(Route route,DocumentType format)
    {
        bool plot=route.Roll && route.Proof(format);
        if((!OfficeProof.IsOffice(format.Name) && !plot) || route.Book?.Jobs==null)return [];
        var fields=route.Fields(format);
        return route.Presets.Select(name=>(name,values:route.Book.Job(name,format.Name)))
            .Where(p=>p.values!=null)
            .Select(p=>new {p.name,values=(plot?RollFeed.Normalize(p.values!,PlotQuality.Supported(route.Queue)):p.values!).Where(pair=>fields.Any(f=>
                f.Label==pair.Key && f.Choices?.Contains(pair.Value)==true)).ToDictionary()}).ToArray();
    }
    static Dictionary<string,string> RollLabels(Route r)
    {
        if(!r.Roll || r.Queue is not {} q || !PlotQuality.Supported(q))return new();
        try {return HpMedia.Read(q).GetAwaiter().GetResult().ToDictionary(RollFeed.BinName,RollFeed.Caption);}
        catch(Exception){return new();}
    }
    static object DescribeRoute(Route r,Func<DraftField[],object> pack)=>new {
        rollLabels=RollLabels(r), paper=r.Options?.Paper,
        r.Name,r.Target,r.Roll,r.Presets,r.Preferred,warning=r.Options?.Error,
        formats=DocumentType.All.Select(f=>new {
            f.Name,kind=r.Layout(f)?"layout":r.Proof(f)?"proof":"draft",
            fields=pack(r.Layout(f)?[]:r.Fields(f)),
            presetChoices=PresetChoices(r,f),
            disc=f.CanUseDisc && r.Queue!=null && DocumentType.DiscPrinter(r.Queue.Driver)?pack(r.Fields(f,true)):null
        })
    };
    public static object Describe(string? id,bool panel=false)
    {
        var e=EquipmentNow();
        var devices=Queues();
        var names=id!=null?[id]:panel?new[]{Auto,Both}.Concat(devices.Where(q=>q.Active).Select(q=>q.Name)).ToArray():new[]{Auto,Both};
        var routes=new List<object>();
        var shared=new List<DraftField>();
        var indices=new Dictionary<string,int>();
        int Index(DraftField f)
        {
            string key=JsonSerializer.Serialize(f,Program.Json);
            if(indices.TryGetValue(key,out int i)) return i;
            indices[key]=shared.Count;
            shared.Add(f);
            return shared.Count-1;
        }
        object Pack(DraftField[] fields)=>panel?fields.Select(Index).ToArray():fields;
        foreach(string name in names)
        {
            try { routes.Add(DescribeRoute(Resolve(name,e,devices),Pack)); }
            catch(Exception ex) when(panel && id==null) { routes.Add(new { name,error=ex.Message }); }
        }
        var cache=PrinterCatalog.Read();
        return new { catalogSummary=new { cache.At, count=cache.Cards.Count(c=>!c.Archived), installed=cache.Cards.Count(c=>!c.Archived && c.Installed),
            verified=cache.Cards.Count(c=>!c.Archived && c.Identity?.Model!=null), conflicts=cache.Cards.Count(c=>!c.Archived && c.NeedsReview) }, schema=1,calculationOnly=true,version=typeof(Program).Assembly.GetName().Version?.ToString(3),
            at=DateTimeOffset.Now,formats=DocumentType.All,commands=Commands,devices=devices.Select(q=>new {
                q.Name,place=SupplyAlert.Place(q.Name),q.Active,q.Status,count=q.Live().Count,q.Driver,q.Version,side=q.Name==e.Left?"L":q.Name==e.Right?"R":null }),
            e.Left,e.Right,rolls=e.Rolls,
            rollLimits=e.Rolls.Select(r=>new {r.Device,r.Width,r.WorkingWidth,pairMm=2*r.WorkingWidth}),
            profiles=Colour.Names,papers=Roll.Papers,driverPapers=Roll.DriverPapers,
            layoutDefaults=new LayoutInput(),routes,shared };
    }
    public static object Profiles(string name)
    {
        var r=Resolve(name,EquipmentNow(),Queues());
        return new {r.Name,r.Presets,r.Preferred,r.Options};
    }
    public static string[] Expand(JobInput input,DocumentType fmt,string dir)
    {
        string Full(string p)=>string.IsNullOrWhiteSpace(p)?throw new ArgumentException("Пустой путь."):Path.GetFullPath(p,dir);
        var files=(input.Files??[]).Select(Full).Concat((input.Folders??[]).SelectMany(d=>
            Directory.EnumerateFiles(Full(d)).Where(fmt.Accepts).Order(StringComparer.OrdinalIgnoreCase)))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if(files.Length==0) throw new ArgumentException("Нет подходящих файлов.");
        foreach(var file in files)
            if(!fmt.Accepts(file) || !File.Exists(file)) throw new IOException("Файл недоступен или не соответствует формату — "+file);
        return files;
    }
    static string Save(string path,string extension,byte[] data)
    {
        path=Path.GetFullPath(path);
        if(!path.EndsWith(extension,StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("Нужен новый файл "+extension);
        using var file=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None);
        file.Write(data);
        return path;
    }
    public static object Prepare(string path,string? output)
    {
        var input=JsonSerializer.Deserialize<JobInput>(File.ReadAllText(path),Program.Json);
        if(input==null || input.Schema!=1 || input.Copies is <1 or >50) throw new ArgumentException("Нужна схема 1 и 1–50 экземпляров.");
        var fmt=DocumentType.All.SingleOrDefault(f=>f.Name==input.Format)??throw new ArgumentException("Неизвестный формат. См. describe.");
        var files=Expand(input,fmt,Path.GetDirectoryName(Path.GetFullPath(path))!);
        var e=EquipmentNow();
        var route=Resolve(input.Device,e,input.Device is "auto" or "both" or Auto or Both?[]:Queues());
        object result; object summary; string kind;
        if(route.Layout(fmt))
        {
            if(input.Settings?.Count>0) throw new ArgumentException("Для раскладки используй layout.");
            var a=input.Layout??new();
            var req=new Request { Left=e.Left,Right=e.Right,Target=route.Target!,Rolls=a.Rolls??e.Rolls,Mode=a.Mode,
                Rotation=a.Rotation,FitWidth=a.FitWidth,Overlap=a.Overlap,Edge=a.Edge,Feed=a.Feed,Crew=a.Crew,Replenish=a.Replenish,
                ReportIds=a.ReportIds,Pins=a.Pins??new(),Feeds=a.Feeds??new(),Expenses=JournalReport.Rates(a.Expenses),Colour=a.Colour??e.Colour,
                Files=files,Copies=input.Copies,Profile=route.Profile(input.Preset) };
            var sheets=Program.Read(req);
            if(sheets.Length==0) throw new ArgumentException("Нет выбранных отчётов.");
            var ids=sheets.Select(s=>s.Id).ToArray();
            if(req.Pins.Keys.Concat(req.Feeds.Keys).Except(ids).Any())
                throw new ArgumentException("Проверь назначение полос и рулонов для выбранных отчётов.");
            var plan=Layout.Solve(req with {ReportIds=ids},sheets);
            result=plan; kind="layout";
            summary=new { plan.Fits,plan.StockConfirmed,plan.WidthChecks,plan.Warnings,plan.Prepare,plan.Estimate };
        }
        else
        {
            if(input.Layout!=null) throw new ArgumentException("Раскладка требует MapInfo и назначенных плоттеров.");
            var item=route.Draft(fmt,files,input);
            var sheets=DraftCatalog.Estimate(fmt,item.Media=="disc",item.Settings,files,item.Copies);
            kind=route.Proof(fmt) && item.Media!="disc"?"proof":"draft";
            result=item; summary=new {files=files.Length,item.Copies,estimatedSheets=route.Roll?null:sheets,warning=route.Options?.Error};
        }
        string? saved=output==null?null:Save(output,".json",JsonSerializer.SerializeToUtf8Bytes(result,Program.Json));
        return new {schema=1,calculationOnly=true,kind,saved,summary,result};
    }
    public static object Preview(string path,string output,int file,int page,bool compare=false)
    {
        var item=Materials.Read<PrintDraft?>(path,null)??throw new IOException("Нет черновика.");
        var q=Queues().SingleOrDefault(x=>x.Active && x.Name==item.Device)??throw new IOException("Нет активной очереди.");
        using var job=DocumentEngine.Prepare(item,q,default,media:RollFeed.Read(item,q).GetAwaiter().GetResult());
        if(file<1 || file>job.Sets.Length || page<1 || page>job.Sets[file-1].Sides.Length)
            throw new ArgumentException("Укажи номер комплекта и стороны в раскладке с единицы.");
        if(compare)
        {
            int side=job.Sets.Take(file-1).Sum(s=>s.Sides.Length)+page-1;
            var samples=job.CompareColour(side,default);
            var targets=new[]{"original","srgb","cmyk","fogra39"}.Select(n=>output+"-"+n+".png").ToArray();
            if(targets.Any(File.Exists))throw new IOException("Цветопроба с таким именем уже есть. Выбери другое имя.");
            var proofs=samples.Select((s,i)=>new{s.Title,s.Error,
                saved=s.Image==null?null:Save(targets[i],".png",s.Image),
                identicalTo=s.SameAs}).ToArray();
            return new {calculationOnly=true,submitted=false,file,page,proofs};
        }
        return new {calculationOnly=true,file,page,original=job.Sets[file-1].Sides[page-1].Items.FirstOrDefault()?.Number,side=job.Label(file-1,page-1),
            saved=Save(output,".png",job.Preview(file-1,page-1)),proof=job.Report()};
    }
    public static object Visualize(string output,string? device)
    {
        using var stream=typeof(Program).Assembly.GetManifestResourceStream("print-panel.html")!;
        using var reader=new StreamReader(stream);
        var json=JsonSerializer.Serialize(Describe(device,true),new JsonSerializerOptions(JsonSerializerDefaults.Web){
            Encoder=System.Text.Encodings.Web.JavaScriptEncoder.Create(System.Text.Unicode.UnicodeRanges.All)
        });
        var html=reader.ReadToEnd().Replace("apt-panel-id","apt-"+Guid.NewGuid().ToString("N")).Replace("/*AUDION_DATA*/null",json);
        return new {calculationOnly=true,saved=Save(output,".html",System.Text.Encoding.UTF8.GetBytes("\uFEFF"+html))};
    }
}
