using System.Collections.Concurrent;
namespace Audion.Print;

// Describe the stock to load, never change the device or the queue.
internal sealed record PaperAdvice(string Device,string Paper,int WidthMm,decimal? Metres,string? Slot=null)
{
    public static bool Busy(QueueInfo q)=>q.Count>0 || q.Jobs.Length>0 || q.Status.Split(',',StringSplitOptions.TrimEntries)
        .Any(s=>s is "Busy" or "Printing" or "Processing" or "WarmingUp");
    static int Nominal(decimal required)
    {
        foreach(int width in new[]{610,914,1067})if(required<=width)return width;
        return (int)Math.Ceiling(required);
    }
    public string Material=>(Paper==RollFeed.Profile?"рулон":$"«{Paper}»")+(WidthMm>0?$" · {WidthMm} мм":"");
    public string Prompt(QueueInfo q)
    {
        bool busy=Busy(q);
        string action=busy?"Подготовь рулон":"Загрузи рулон";
        string width=WidthMm>0?$" {WidthMm} мм":"";
        string where=Slot==null?"":" · "+Slot;
        string length=Metres is decimal m?$"На тираж {m:0.###} м":"";
        string detail=string.Join(" · ",new[]{Paper==RollFeed.Profile?"":Paper,length}.Where(s=>s.Length>0));
        return $"{Device}{where} · {action}{width}"+(detail==""?"":"\n"+detail)+
            (busy?"\nДля следующего задания дождись свободного гнезда.":"");
    }
    public static PaperAdvice? Before(string device,Dictionary<string,string> settings,HpMedia[]? stock,
        RollFeed? feed=null,int? layoutWidth=null)
    {
        if(stock is not {Length:>0})return null;
        string request=settings.GetValueOrDefault(RollFeed.Key,RollFeed.Auto);
        string paper=settings.GetValueOrDefault("Бумага",RollFeed.Profile);
        bool auto=request==RollFeed.Auto;
        var slot=auto?null:stock.FirstOrDefault(r=>RollFeed.BinName(r)==request);
        // A manually selected paper mode can intentionally differ from the physical material.
        if(slot!=null)paper=slot.Paper;
        decimal required=feed?.MinWidthMm??(layoutWidth is int w?w+11:0);
        decimal printable=feed?.PrintableMm??layoutWidth??0;
        var matches=stock.Where(r=>auto?paper==RollFeed.Profile || Roll.DriverName(r.Paper)==Roll.DriverName(paper):
                RollFeed.BinName(r)==request)
            .Where(r=>r.WidthMm>=required && (r.MaxMm??Roll.Printable(r.WidthMm,10.08m))>=printable).ToArray();
        // Unknown counters, an unsupported quality or an inaccessible driver need checking, not replacement.
        if(matches.Length>0 && (feed==null || matches.Any(r=>r.Metres==null || r.Metres>=feed.LengthM)))return null;
        if(required>1067 || printable>1056 || feed?.LengthM>43 || required<0)return null;
        int nominal=required>0?Nominal(required):0;
        if(paper==RollFeed.Profile && matches.Length>0)paper=matches.OrderByDescending(r=>r.Metres).First().Paper;
        return new(device,paper,nominal,feed?.LengthM,auto?null:request);
    }

    // Windows identifies a running job by queue and spool ID. Verify the title too, since IDs can be reused.
    static readonly ConcurrentDictionary<(string Queue,int Id), (string Title,PaperAdvice Advice,DateTime At)> active=new();
    public static void Track(string device,int id,string title,HpMedia stock)
    {
        var width=new[]{610,914,1067}.FirstOrDefault(w=>Math.Abs(stock.WidthMm-w)<25);
        active[(device,id)]=(title,new(device,stock.Paper,width==0?(int)Math.Round(stock.WidthMm):width,
            null,RollFeed.BinName(stock)),DateTime.UtcNow);
    }
    public static void Prune(QueueInfo[] queues)
    {
        foreach(var (key,entry) in active)
        {
            if(DateTime.UtcNow-entry.At>=TimeSpan.FromHours(48)){active.TryRemove(key,out _);continue;}
            if(DateTime.UtcNow-entry.At<TimeSpan.FromMinutes(2))continue;
            var queue=queues.FirstOrDefault(q=>q.Name==key.Queue);
            if(queue is {Unavailable:false} && !queue.Live().Jobs.Any(j=>j.Id==key.Id && j.Title==entry.Title))active.TryRemove(key,out _);
        }
    }
    public static string? Running(QueueInfo q,HpMedia[]? stock)
    {
        if(!PlotQuality.Supported(q))return null;
        bool outOfPaper=q.Status.Contains("PaperOut",StringComparison.OrdinalIgnoreCase);
        var first=q.Jobs.OrderBy(j=>j.Position??int.MaxValue).FirstOrDefault();
        if(first!=null)
        {
            outOfPaper|=first.Status?.Contains("PaperOut",StringComparison.OrdinalIgnoreCase)==true;
            if(active.TryGetValue((q.Name,first.Id),out var entry) && first.Title==entry.Title)
            {
                var need=entry.Advice;
                if(outOfPaper)return $"{q.Name} · нет бумаги. По запросу плоттера загрузи {need.Material} · {need.Slot}.";
                if(stock==null)return null;
                var roll=stock.FirstOrDefault(r=>RollFeed.BinName(r)==need.Slot);
                if(roll==null || roll.Low || roll.Paper!=need.Paper)
                    return $"{q.Name} · {need.Slot} · подготовь {need.Material}. Дождись запроса плоттера или освобождения гнезда.";
            }
        }
        if(outOfPaper)return $"{q.Name} · нет бумаги. Сверь тип и ширину на панели плоттера перед загрузкой.";
        return null;
    }
}
