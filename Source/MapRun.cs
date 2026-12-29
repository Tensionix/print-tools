using System.Security.Cryptography;
using System.Text.Json;

namespace Audion.Print;

internal record StripSettings(string Queue,int Orientation,decimal[] Margins,int Tables,bool Interactive=false);
internal record StripProof(MapStrip Job,string SourceHash,string DeviceHash,decimal PageWidth,decimal PageHeight,
    decimal[] Margins,MapReport Session,string? StockWarning=null);
internal static partial class MapRun
{
    internal static string Root=>Path.Combine(Program.Local,"mapinfo-jobs");
    public static (decimal Width,int Length) FormSize(MapStrip job)
    {
        if(job.Across<=0 || job.Along<=0 || job.Edge<0 || job.Feed<0)throw new IOException("Пустая область полосы.");
        decimal image=job.Across+2*job.Edge;
        // A whole-mm form can exceed a freshly measured 1066.8 mm roll.
        decimal w=image>job.Cut.Roll?Math.Ceiling(image)+10.1m:Math.Max(210,Math.Ceiling(image+10.08m));
        int h=Math.Max(210,(int)Math.Ceiling(job.Cut.Length+10.08m));
        if(w>Roll.Physical(job.Cut.Roll))throw new IOException("Формат с полями шире рулона.");
        return (w,h);
    }
    internal static decimal[] Margins(MapStrip job,decimal[] area)
    {
        decimal left=area[4]+(job.Rotated?0:job.Edge);
        decimal top=area[5]+(job.Rotated?job.Edge:0);
        decimal right=area[0]-left-job.Region.Width;
        decimal bottom=area[1]-top-job.Region.Height;
        if(right<area[0]-area[2]-area[4]+(job.Rotated?0:job.Edge) || bottom<area[1]-area[3]-area[5]+(job.Rotated?job.Edge:0))
            throw new IOException($"Полоса не помещается в область {area[2]} × {area[3]} мм.");
        return [left,right,top,bottom];
    }
    internal static int[] PickNumbers(string? selection,int count)
    {
        if(selection==null)return Enumerable.Range(1,count).ToArray();
        var numbers=selection.Split(',').Select(int.Parse).ToArray();
        if(numbers.Any(n=>n<1||n>count) || numbers.Distinct().Count()!=numbers.Length)
            throw new ArgumentException($"Укажи номера полос от 1 до {count} без повторов.");
        return numbers;
    }
    static string Stamp(QueueInfo q,MapStrip job,decimal[] area)=>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new {q.Name,q.Driver,q.Port,q.Version,job=job with {Number=0,Copy=0},area,mode=new DriverProfiles(q).SettingsStamp()})));
    internal static async Task<StripProof> Process(MapStrip job,QueueInfo q,CancellationToken stop,StripProof? previous=null,Func<Task>? reserve=null,bool interactive=false,string? token=null)
    {
        if((previous==null)!=(reserve==null) || q.Name!=job.Queue || !q.Active || q.Unavailable || !q.Driver.Contains("HP DesignJet"))
            throw new IOException("Очередь HP недоступна или изменена.");
        stop.ThrowIfCancellationRequested();
        var (width,length)=FormSize(job);
        var folder=Path.Combine(Root,Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        using var forms=new TemporaryForms(q.Name);
        try
        {
            string name=forms.Create(Math.Min(width,length),Math.Max(width,length));
            Form Resolve()=>Probe.Options(q.Name).Forms.SingleOrDefault(f=>f.Name==name)??throw new IOException("Нет временного формата HP.");
            var form=Resolve();
            bool landscape=(width>length)^job.Rotated;
            decimal[] Area()=>Probe.Area(q.Name,form,false,landscape).Select(x=>(decimal)x).ToArray();
            var area=Area();
            if(Math.Abs(area[0]-(job.Rotated?length:width))>.2m || Math.Abs(area[1]-(job.Rotated?width:length))>.2m)
                throw new IOException($"HP заменил формат {width} × {length} мм на {area[0]} × {area[1]} мм.");
            var margins=Margins(job,area);
            var source=StripSource.Capture(job,margins[0],margins[2],folder);
            source.Write(folder,job,margins[0],margins[2]);
            var stamp=Stamp(q,job,area);
            if(previous!=null && (previous.DeviceHash!=stamp || previous.SourceHash!=source.Digest))
                throw new IOException("Изменился источник, драйвер или раскладка. Повтори проверку.");
            var spec=new StripSettings(q.Name,landscape?2:1,margins,source.Tables,interactive);
            void Verify()
            {
                if(Resolve()!=form || !Area().SequenceEqual(area) || Stamp(q,job,area)!=stamp ||
                    StripSource.Capture(job,margins[0],margins[2]).Digest!=source.Digest)
                    throw new IOException("Исходные данные или формат HP изменились.");
            }
            async Task Commit()
            {
                Verify();
                stop.ThrowIfCancellationRequested();
                await reserve!();
                forms.Submitted=true;
            }
            var session=await MapInfoSession.Run(folder,form.Id,reserve==null?null:Commit,
                workspace:(token==null?"":token+" · ")+job.Title+".wor",strip:spec,stop:stop);
            if(reserve==null)Verify();
            return new(job,source.Digest,stamp,area[0],area[1],margins,session);
        }
        finally
        {
            // Only the newly created private workspace, never a path from the WOR.
            if(Guid.TryParseExact(Path.GetFileName(folder),"N",out _) && Path.GetDirectoryName(folder)==Root)
                Directory.Delete(folder,true);
        }
    }

    public static async Task<StripProof[]> Check(MapStrip[] items,CancellationToken stop=default,IProgress<string>? progress=null)
    {
        if(items.Length==0)throw new IOException("Выбери хотя бы одну полосу.");
        var queues=await QueueInfo.Read();
        var result=new List<StripProof>();
        var cache=new Dictionary<MapStrip,StripProof>();
        var stock=new Dictionary<string,HpMedia[]>();
        foreach(var item in items)
        {
            stop.ThrowIfCancellationRequested();
            progress?.Report($"Проверка {result.Count+1} из {items.Length} · {item.Title}");
            var q=queues.SingleOrDefault(x=>x.Name==item.Queue)??throw new IOException("Нет очереди "+item.Queue);
            var key=item with {Number=0,Copy=0};
            if(!cache.TryGetValue(key,out var proof))cache[key]=proof=await Process(item,q,stop);
            if(!stock.TryGetValue(q.Name,out var live))
            {
                try {live=await HpMedia.Read(q);}
                catch(Exception) {live=[];}
                stock[q.Name]=live;
            }
            result.Add(proof with {Job=item,StockWarning=live.Length==0?"Нет текущего замера рулона.":StockIssue(item,live)});
        }
        return result.ToArray();
    }
    public static async Task<object> Proof(string path,string? selection=null)
    {
        var req=Program.Load(path);
        var jobs=MapStrip.From(Layout.Solve(req,Program.Read(req)));
        var proofs=await Check(PickNumbers(selection,jobs.Length).Select(n=>jobs[n-1]).ToArray());
        return new {calculationOnly=true,submitted=false,proofs};
    }
}
