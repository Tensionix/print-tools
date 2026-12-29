namespace Audion.Print;

// Stable driver names are saved in drafts. Live labels are for display only.
internal sealed record RollFeed(string Requested,HpMedia? Selected,decimal MinWidthMm,decimal PrintableMm,
    decimal LengthM,string? Problem)
{
    public const string Key="Рулон",Auto="Автоматически",Profile="По профилю";
    public const string Tip="Автоматически выбираем подходящий рулон с наибольшим остатком на весь тираж. Для другого режима бумаги укажи номер рулона вручную.";
    public static string BinName(HpMedia r)=>$"Рулон {r.Slot}";
    public static string Caption(HpMedia r)=>$"№ {r.Slot} · {r.WidthMm:0} мм · {r.Paper} · {r.Remaining}"+(r.Active?" · активен":"");
    public string Summary=>Problem ?? (Selected is {} r ? (Requested==Auto?"Авто → ":"")+Caption(r) : "Автовыбор драйвера");
    public static string[] Choices(PrinterOptions? options,bool hp)
    {
        var bins=(options?.Bins??[]).Select(b=>b.Name).Where(n=>n.Length>0 && n!=Auto && n!=Profile).Distinct();
        return hp ? [Auto,..bins.Where(b=>b.StartsWith("Рулон "))] : [Auto,..bins,Profile];
    }
    public static Dictionary<string,string> Normalize(Dictionary<string,string> settings,bool hp)
    {
        var next=new Dictionary<string,string>(settings);
        if(next.Remove("Лоток",out var old))
        {
            if(next.TryGetValue(Key,out var current) && current!=old)
                throw new ArgumentException("Заданы разные значения «Лоток» и «Рулон». Оставь одно.");
            next[Key]=old;
        }
        if(hp && next.GetValueOrDefault(Key) is Profile or "Использ. настр. принтер" or "Автоподача")next[Key]=Auto;
        return next;
    }
    public static RollFeed Pick(Dictionary<string,string> settings,HpMedia[] media,PrinterOptions options,
        decimal width,decimal printable,decimal length)
    {
        string request=settings.GetValueOrDefault(Key,Auto);
        string paper=settings.GetValueOrDefault("Бумага",Profile);
        string quality=settings.GetValueOrDefault(PlotQuality.Label,PlotQuality.Best);
        bool auto=request==Auto;
        var candidates=media.Where(r=>options.Bins.Any(b=>b.Name==BinName(r)) && (auto || request==BinName(r))).ToArray();
        RollFeed Fail(string reason)=>new(request,null,width,printable,length,reason);
        if(candidates.Length==0)return Fail(auto?"Нет сведений о загруженных рулонах HP. Проверь связь и подачу.":
            $"«{request}» не указывает на загруженный рулон. Выбери «Автоматически» или номер.");
        if(auto && paper!=Profile)
        {
            candidates=candidates.Where(r=>Roll.DriverName(r.Paper)==Roll.DriverName(paper)).ToArray();
            if(candidates.Length==0)return Fail($"Нет рулона «{paper}». Чтобы печатать в этом режиме на другой бумаге, выбери рулон вручную.");
        }
        candidates=candidates.Where(r=>PlotQuality.Choices(paper==Profile?r.Paper:paper).Contains(quality)).ToArray();
        if(candidates.Length==0)return Fail($"Для загруженной бумаги недоступно качество «{quality}».");
        candidates=candidates.Where(r=>r.WidthMm>=width && (r.MaxMm??Roll.Printable(r.WidthMm,10.08m))>=printable).ToArray();
        if(candidates.Length==0)return Fail($"Не хватает ширины. Нужна бумага от {width:0.#} мм и область печати {printable:0.##} мм.");
        var best=candidates.Where(r=>r.Metres>=length && r.Metres>0)
            .OrderByDescending(r=>r.Metres).ThenByDescending(r=>r.Active).ThenBy(r=>r.Slot).FirstOrDefault();
        if(best==null)return Fail($"На весь тираж нужно {length:0.###} м. Подходящие остатки не подтверждены или недостаточны. "+
            string.Join(", ",candidates.Select(r=>$"№ {r.Slot} · {r.Remaining}")));
        return new(request,best,width,printable,length,null);
    }
    public static async Task<HpMedia[]> Read(PrintDraft draft,QueueInfo q)
    {
        if(draft.Media!="roll" || !PlotQuality.Supported(q))return [];
        try {return await HpMedia.Read(q);}
        catch(Exception ex) when(ex is HttpRequestException or IOException or TaskCanceledException or TimeoutException){return [];}
    }
}

internal sealed partial class DocumentEngine
{
    public RollFeed? Feed {get;private set;}
    public string? LoadPrompt {get;private set;}
    Dictionary<string,string> DriverSettings=>onlySide!=null && draft.Media=="sheet"?new(draft.Settings){["Стороны"]="Односторонняя"}:Feed?.Selected is {} r
        ? new(draft.Settings){[RollFeed.Key]=RollFeed.BinName(r)} : draft.Settings;
    void ChooseRoll(HpMedia[] media)
    {
        if(draft.Media!="roll" || !PlotQuality.Supported(queue))return;
        var options=Probe.Options(queue.Name);
        decimal physical=roll==null?Math.Round(Paper.PhysicalX*25.4m/Paper.DpiX,1):roll.Width+11;
        decimal printable=roll==null?(decimal)Math.Floor(Paper.MmX):strips.Max(s=>s.Width)/100m;
        decimal length=roll==null?Math.Round(Paper.PhysicalY*25.4m/Paper.DpiY,1)*Sheets/1000:TotalMm/1000m;
        Feed=RollFeed.Pick(draft.Settings,media,options,physical,printable,length);
        LoadPrompt=PaperAdvice.Before(queue.Name,draft.Settings,media,Feed,roll?.Width)?.Prompt(queue);
        if(roll!=null || Feed.Selected==null)return;
        var selected=new DriverProfiles(queue).ForDocument(draft.Profile?.Name,DriverSettings,options,halftone);
        using var dc=new DocumentGdi(queue.Name,selected,Managed);
        if(dc.Paper!=Paper)throw new IOException("При выборе рулона изменилась область печати. Проверь формат бумаги.");
        mode=selected;
    }
    async Task RecheckFeed()
    {
        if(Feed==null)return;
        if(Feed.Selected is not {} prior)throw new IOException(Feed.Problem);
        // Verify the slot the operator saw. Never silently redirect a confirmed job.
        var media=await HpMedia.Read(queue);
        var check=RollFeed.Pick(DriverSettings,media,Probe.Options(queue.Name),
            roll==null?Feed.MinWidthMm:formWidth,Feed.PrintableMm,Feed.LengthM);
        if(check.Selected is not {} actual)throw new IOException(check.Problem);
        if(actual.Paper!=prior.Paper || actual.WidthMm!=prior.WidthMm)
            throw new IOException("Бумага в выбранном гнезде изменилась. Повтори проверку.");
    }
}
