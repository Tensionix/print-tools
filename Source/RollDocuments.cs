namespace Audion.Print;

internal sealed partial class DocumentEngine
{
    sealed record RollMode(string Name,PaperArea Paper,byte[] Mode);
    RollOptions? roll;
    int formWidth;
    RollStrip[] strips=[];
    RollMode[] rollModes=[];
    TemporaryForms? temporary;
    public PaperArea AreaFor(int set)=>roll==null?Paper:rollModes[set].Paper;
    public string? RollSummary=>roll==null?null:
        $"Лент на комплект — {strips.Length} · {draft.Copies} экз. · {TotalMm/1000m:0.###} м с полями";
    long TotalMm=>strips.Sum(s=>(long)s.FormHeight)*draft.Copies;
    object? RollReport(bool forJournal=false)=>roll==null?null:new {
        options=roll,driverChecked=temporary!=null,totalMm=TotalMm,
        strips=strips.Select((s,i)=>new {number=i+1,widthMm=s.Width/100d,lengthMm=s.Length/100d,
            formWidthMm=formWidth,formHeightMm=s.FormHeight,paper=AreaFor(i),
            items=s.Items.Select(p=>new {path=forJournal?$"#{p.Piece.File+1}":files[p.Piece.File].Path,page=p.Piece.Page,
                xMm=p.X/100d,yMm=p.Y/100d,widthMm=p.W/100d,heightMm=p.H/100d,rotation=p.Turn?90:0})})
    };
    static PaperArea Estimated(int width,int height)
    {
        int Px(int mm)=>(int)Math.Round(mm*600/25.4);
        return new(Px(width-10),Px(height-10),600,600,Px(width),Px(height),Px(5),Px(5));
    }
    RollMode ResolveRoll(string name,int height,PrinterOptions options,DriverProfiles driver)
    {
        var form=options.Forms.SingleOrDefault(f=>f.Name==name)
            ??throw new IOException($"Драйвер не видит временный формат {formWidth} × {height} мм.");
        var settings=new Dictionary<string,string>(DriverSettings) {
            ["Формат бумаги"]=FormName(form),["Ориентация"]=formWidth>height?"Альбомная":"Книжная",["Стороны"]="Односторонняя" };
        var result=driver.ForDocument(draft.Profile?.Name,settings,options,halftone);
        using var dc=new DocumentGdi(queue.Name,result,Managed);
        var paper=dc.Paper;
        if(Math.Abs(paper.PhysicalX*25.4/paper.DpiX-formWidth)>.2 ||
           Math.Abs(paper.PhysicalY*25.4/paper.DpiY-height)>.2 ||
           ((BitConverter.ToInt32(result,72)&4096)!=0 && BitConverter.ToInt16(result,94)>1))
            throw new IOException($"Драйвер подменил формат {formWidth} × {height} мм или включил дуплекс. {paper.Description}");
        return new(name,paper,result);
    }
    internal static PlacedPage[] Place(RollStrip strip,PaperArea paper)
    {
        int X(int x)=>(int)Math.Round(x*paper.DpiX/2540d);
        int Y(int y)=>(int)Math.Round(y*paper.DpiY/2540d);
        int w=X(strip.Width),h=Y(strip.Length);
        if(w>paper.Width || h>paper.Height)
            throw new IOException($"Для {strip.Width/100d:0.##} × {strip.Length/100d:0.##} мм не хватает области печати. {paper.Description}");
        int left=(paper.Width-w)/2,top=(paper.Height-h)/2;
        return strip.Items.Select(p=>{
            // Convert both edges on the same grid so neighbouring pages share a single boundary.
            var area=new Placement(left+X(p.X),top+Y(p.Y),X(p.X+p.W)-X(p.X),Y(p.Y+p.H)-Y(p.Y),p.Turn,1);
            if(area.Width<1 || area.Height<1)throw new IOException("Размер листа меньше точки принтера.");
            return new PlacedPage(p.Piece.File,p.Piece.Index,p.Piece.Page,area);
        }).ToArray();
    }
    void BuildRoll(bool verify,CancellationToken stop,HpMedia[] media)
    {
        strips=RollPacking.Solve(files,roll!,stop);
        if(onlySide is int n)strips=n>=0 && n<strips.Length?[strips[n]]:throw new IOException("Выбранная лента отсутствует.");
        ChooseRoll(media);
        int width=formWidth=roll!.FormWidth(Feed?.Selected?.WidthMm);
        var modes=new Dictionary<int,RollMode>();
        int[] heights=strips.Select(s=>s.FormHeight).Distinct().ToArray();
        if(verify)
        {
            temporary=new(queue.Name);
            temporary.Recover();
            var names=new Dictionary<int,string>();
            foreach(int h in heights)
            {
                stop.ThrowIfCancellationRequested();
                names[h]=temporary.Create(Math.Min(width,h),Math.Max(width,h));
            }
            var options=Probe.Options(queue.Name);
            var driver=new DriverProfiles(queue);
            foreach(var (h,name) in names)
            {
                stop.ThrowIfCancellationRequested();
                modes[h]=ResolveRoll(name,h,options,driver);
            }
        }
        else foreach(int h in heights)modes[h]=new("",Estimated(width,h),[]);
        rollModes=strips.Select(s=>modes[s.FormHeight]).ToArray();
        if(verify)CheckRollModes(new DriverProfiles(queue));
        Paper=AreaFor(0);
        Sets=strips.Select((s,i)=>{
            var items=Place(s,AreaFor(i));
            foreach(var item in items)
            {
                var pages=files[item.File].Pages;
                pages[item.Index]=pages[item.Index] with {Output=item.Area};
            }
            return new SheetSet($"Лента {(onlySide??i)+1} · {s.Width/100d:0.##} × {s.Length/100d:0.##} мм",
                [new PrintedSide(items,false,(onlySide??i)+1,false)]);
        }).ToArray();
    }
    void CheckRollModes(DriverProfiles driver)
    {
        if(temporary==null)throw new IOException("Сначала проверь временные форматы.");
        var options=Probe.Options(queue.Name);
        foreach(int i in Enumerable.Range(0,strips.Length).DistinctBy(i=>strips[i].FormHeight))
        {
            var old=rollModes[i];
            var live=ResolveRoll(old.Name,strips[i].FormHeight,options,driver);
            if(live.Paper!=old.Paper || !live.Mode.SequenceEqual(old.Mode))
                throw new IOException("Параметры ленты изменились. Повтори проверку.");
        }
    }
}
