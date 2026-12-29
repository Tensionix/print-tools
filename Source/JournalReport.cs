using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
namespace Audion.Print;

internal static class JournalReport
{
    internal record Origin(string Path,int? OriginalPages=null,int? Selected=null,string? Range=null,bool Recovered=false,string? OfficeDetail=null);
    internal record Submission(string Id,DateTime At,string? State,int[] Jobs,int? Active,string? Device,
        string? Format,int Copies,int Files,PaperArea? Paper,Origin[] Sources,long? PlannedRollMm=null,
        long? Pages=null,long? Sheets=null,long? SentSides=null,string? Description=null,string? Driver=null,
        string? Profile=null,Dictionary<string,string>? Settings=null)
    {
        public int? OnlySide {get;init;}
        [JsonIgnore] public string[] Geometry {get;init;}=[];
        [JsonIgnore] public MapReceipt? MapJob {get;init;}
        public string? RepeatOf {get;init;}
        public bool CanRepeatStrip {get;init;}
        [JsonIgnore] public PrintDraft? Replay {get;init;}
        public bool Matches(string filter)=>string.IsNullOrWhiteSpace(filter) ||
            new[]{Id,Device,Format,Description,Profile,Driver}.Concat(Sources.Select(x=>x.Path))
                .Any(x=>x?.Contains(filter.Trim(),StringComparison.OrdinalIgnoreCase)==true);
    }
    internal static string PageRange(IEnumerable<int> pages)
    {
        var result=new List<string>();
        int first=0,last=0;
        void Finish(){if(first>0)result.Add(first==last?first.ToString():$"{first}–{last}");}
        foreach(int n in pages){if(first==0 || n!=last+1){Finish();first=n;}last=n;}
        Finish();return string.Join(", ",result);
    }
    internal static Dictionary<string,Rate> Rates(Dictionary<string,Rate>? changes)
    {
        var rates=Materials.Read(Path.Combine(Program.Local,"prices.json"),new Dictionary<string,Rate>());
        if(changes!=null) foreach(var item in changes) rates[item.Key]=item.Value;
        return rates;
    }
    static DateTime Day(string s)=>DateTime.ParseExact(s,"yyyy-MM-dd",CultureInfo.InvariantCulture);
    internal static LogEntry[] Read()=>Directory.Exists(Materials.Store)
        ?Directory.GetFiles(Materials.Store,"*.json").Select(p=>Materials.Read<LogEntry?>(p,null)
            ??throw new IOException("Не читается запись журнала.")).ToArray():[];
    internal static object Totals(LogEntry[] entries)
    {
        var rolls=entries.SelectMany(a=>a.Rolls).ToArray();
        return new {
            count=entries.Length,copies=entries.Sum(x=>x.Copies),metres=rolls.Sum(r=>r.Used)/1000,
            areaM2=rolls.Sum(r=>r.AreaM2),cuts=rolls.Sum(r=>r.Cuts),
            knownCost=entries.Sum(a=>a.Cost.Known),incomplete=entries.Any(a=>a.Cost.Missing>0),
            widths=rolls.GroupBy(r=>r.Width).OrderBy(g=>g.Key).Select(g=>new {
                width=g.Key,metres=g.Sum(r=>r.Used)/1000,cuts=g.Sum(r=>r.Cuts),
                meanMetres=g.Sum(r=>r.Cuts)==0?(decimal?)null:Math.Round(g.Sum(r=>r.Used)/(1000*g.Sum(r=>r.Cuts)),1,MidpointRounding.AwayFromZero) }),
            materials=entries.SelectMany(a=>a.Cost.Items).Where(c=>c.Manual).GroupBy(c=>c.Key).Select(g=>new {
                g.Key,g.First().Name,g.First().Unit,amount=g.All(x=>x.Amount==null)?null:g.Sum(x=>x.Amount),partial=g.Any(x=>x.Amount==null) }),
            projects=entries.Select(a=>new {a.Project,a.Date,a.Copies,a.Cost.Known,a.Cost.Missing,a.Rolls})
        };
    }
    public static object Run(string[] args)
    {
        DateTime from=args.Length==3?Day(args[1]):DateTime.MinValue,until=args.Length==3?Day(args[2]):DateTime.MaxValue.Date;
        if(from>until) throw new ArgumentException("Проверь порядок дат.");
        if(args[0]=="stats")
        {
            var all=Read();
            return new {plans=Totals(Materials.Period(all,from,until,false)),actual=Totals(Materials.Period(all,from,until,true))};
        }
        var jobs=History(from,until);
        return new {confirmedConsumption=false,count=jobs.Length,submissions=jobs.Sum(x=>x.Jobs.Length),jobs};
    }
    static string? Text(JsonElement row,string name)=>row.ValueKind==JsonValueKind.Object && row.TryGetProperty(name,out var x) && x.ValueKind==JsonValueKind.String?x.GetString():null;
    static long? Number(JsonElement row,string name)=>row.ValueKind==JsonValueKind.Object && row.TryGetProperty(name,out var x) && x.ValueKind==JsonValueKind.Number && x.TryGetInt64(out long n)?n:null;
    internal static Submission Document(string id,JsonElement root)
    {
        var draft=root.GetProperty("draft");
        var paths=draft.GetProperty("files").Deserialize<string[]>()!;
        root.TryGetProperty("sources",out var sources);
        var origins=new List<Origin>();
        for(int i=0;i<paths.Length;i++)
        {
            var detail=sources.ValueKind==JsonValueKind.Array && i<sources.GetArrayLength()?sources[i]:default;
            if(string.IsNullOrWhiteSpace(paths[i]) || paths[i]=="#"+(i+1))continue;
            origins.Add(new(paths[i],(int?)Number(detail,"originalPages"),(int?)Number(detail,"selected"),Text(detail,"range"),OfficeDetail:Text(detail,"officeDetail")));
        }
        draft.TryGetProperty("profile",out var profile);
        root.TryGetProperty("roll",out var pack);
        return new(id,root.GetProperty("at").GetDateTime(),Text(root,"state"),
            root.GetProperty("jobs").Deserialize<int[]>()!,(int?)Number(root,"active"),Text(draft,"device"),Text(draft,"format"),
            draft.GetProperty("copies").GetInt32(),paths.Length,root.GetProperty("paper").Deserialize<PaperArea>(Program.Json),
            origins.ToArray(),Number(pack,"totalMm"),Number(root,"pages"),Number(root,"sheets"),Number(root,"sentSides"),
            Text(root,"deviceSummary")+(Text(root,"colourSummary") is {} summary?" · "+summary:""),Text(root,"driver"),Text(profile,"name"),
            draft.TryGetProperty("settings",out var settings)?settings.Deserialize<Dictionary<string,string>>():null)
        {
            OnlySide=(int?)Number(root,"onlySide"),
            Geometry=root.TryGetProperty("geometry",out var keys)?keys.Deserialize<string[]>()??[]:[],
            Replay=origins.Count==paths.Length && draft.TryGetProperty("media",out _)?draft.Deserialize<PrintDraft>(Program.Json):null,
        };
    }
    // Older right-hand A1 receipts have only a digest. Show a path only if all
    // archived checks with this digest identify the same original workspace.
    static string? RecoverPath(string folder,string[] folders)
    {
        var check=Path.Combine(folder,"right.json");
        if(!File.Exists(check))return null;
        using var original=JsonDocument.Parse(File.ReadAllText(check));
        var digest=Text(original.RootElement,"digest");
        if(string.IsNullOrWhiteSpace(digest))return null;
        var paths=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var other in folders)
        {
            var file=Path.Combine(other,"check.json");
            if(!File.Exists(file))continue;
            using var receipt=JsonDocument.Parse(File.ReadAllText(file));
            if(receipt.RootElement.TryGetProperty("source",out var source) && Text(source,"digest")==digest &&
                Text(source,"pathName") is string path)paths.Add(path);
        }
        return paths.Count==1?paths.Single():null;
    }
    static IEnumerable<Submission> MapJobs()
    {
        if(!Directory.Exists(ControlA1.Root))yield break;
        var folders=Directory.GetDirectories(ControlA1.Root).Where(d=>Guid.TryParseExact(Path.GetFileName(d),"N",out _)).ToArray();
        foreach(var dir in folders)
        foreach(var filename in new[]{"send.json","right-output.json"})
        {
            var path=Path.Combine(dir,filename);
            if(!File.Exists(path))continue;
            using var doc=JsonDocument.Parse(File.ReadAllText(path));
            var row=doc.RootElement;
            var right=filename=="right-output.json";
            var data=row.GetProperty(right?"proof":"source");
            var source=Text(data,"pathName");
            bool recovered=source==null && right;
            if(recovered)source=RecoverPath(dir,folders);
            var job=(int?)Number(row,right?"job":"jobId");
            bool accepted=right?Text(row,"state")=="Передано в Windows":job.HasValue;
            yield return new(Path.GetFileName(dir),row.GetProperty("at").GetDateTime(),Text(row,"state"),
                accepted && job.HasValue?[job.Value]:[],accepted?null:job,Text(right?data:row,"queue"),"MapInfo",1,1,null,
                source==null?[]:[new(source,null,1,"Отчёт "+(Number(data,"layout")??1),recovered)],
                Pages:1,Sheets:1,SentSides:accepted?1:null,Description:"A1 · "+(Text(data,"paperMode")??"По настройкам плоттера"));
        }
    }
    internal static Submission[] History(DateTime from,DateTime until)
    {
        if(from.Date>until.Date)throw new ArgumentException("Проверь порядок дат.");
        var dir=Path.Combine(Program.Local,"document-jobs");
        var documents=(Directory.Exists(dir)?Directory.GetFiles(dir,"*.json"):[]).Select(p=>{
            using var doc=JsonDocument.Parse(File.ReadAllText(p));
            return Document(Path.GetFileNameWithoutExtension(p),doc.RootElement);
        });
        return documents.Concat(MapJobs()).Concat(MapRun.History()).Where(x=>x.At.Date>=from.Date && x.At.Date<=until.Date)
            .OrderByDescending(x=>x.At).ToArray();
    }
}
