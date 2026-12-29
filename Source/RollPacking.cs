namespace Audion.Print;

// Geometry in hundredths of a millimetre. One item is always a complete page.
internal record RollOptions(int Width,int Limit,int Gap,bool Rotate)
{
    public const string Format="Раскладка на рулоне", WidthKey="Ширина раскладки, мм",
        LengthKey="Макс. длина ленты, мм", GapKey="Зазор, мм", RotateKey="Поворот на 90°";
    public static RollOptions Read(Dictionary<string,string> settings)
    {
        int Mm(string key,int initial,int min,int max)
        {
            if(!int.TryParse(settings.GetValueOrDefault(key,initial.ToString()),out int n)||n<min||n>max)
                throw new ArgumentException($"{key} — целое число от {min} до {max}.");
            return n;
        }
        return new(Mm(WidthKey,1050,100,1600),Mm(LengthKey,2000,100,3200),Mm(GapKey,0,0,100),
            settings.GetValueOrDefault(RotateKey,"Разрешить") switch {
                "Разрешить"=>true,"Запретить"=>false,_=>throw new ArgumentException(RotateKey) });
    }
    public int FormWidth(decimal? loaded)
    {
        int nominal=Width switch {595=>609,900=>914,1050=>1066,_=>Width+11};
        return loaded is decimal w ? Math.Clamp((int)Math.Floor(w),Width+11,nominal) : nominal;
    }
}
internal record RollPiece(int File,int Index,int Page,int W,int H);
internal record RollPosition(RollPiece Piece,int X,int Y,bool Turn)
{
    public int W=>Turn?Piece.H:Piece.W;
    public int H=>Turn?Piece.W:Piece.H;
}
internal record RollStrip(RollPosition[] Items)
{
    public int Width=>Items.Max(p=>p.X+p.W);
    public int Length=>Items.Max(p=>p.Y+p.H);
    public int FormHeight=>Math.Max(210,(Length+99)/100+16);
}

internal static class RollPacking
{
    readonly record struct Box(int X,int Y,int R,int B)
    {
        public bool Contains(Box b)=>X<=b.X && Y<=b.Y && R>=b.R && B>=b.B;
        public bool Separate(Box b)=>R<=b.X || B<=b.Y || b.R<=X || b.B<=Y;
    }
    sealed class Bin(int width,int height)
    {
        public List<Box> Free=[new(0,0,width,height)];
        public List<RollPosition> Items=[];
        public int Bottom;
        public void Add(RollPosition p,int gap)
        {
            Items.Add(p);
            Bottom=Math.Max(Bottom,p.Y+p.H);
            var used=new Box(p.X,p.Y,p.X+p.W+gap,p.Y+p.H+gap);
            // MaxRects: subtract the occupied area from EVERY intersecting free rectangle.
            List<Box> next=[];
            foreach(var b in Free)
            {
                if(b.Separate(used)){next.Add(b);continue;}
                if(used.X>b.X)next.Add(b with {R=used.X});
                if(used.Y>b.Y)next.Add(b with {B=used.Y});
                if(used.R<b.R)next.Add(b with {X=used.R});
                if(used.B<b.B)next.Add(b with {Y=used.B});
            }
            Free=[];
            foreach(var b in next)
            {
                if(Free.Any(a=>a.Contains(b)))continue;
                Free.RemoveAll(a=>b.Contains(a));
                Free.Add(b);
            }
        }
    }
    static RollStrip[] Pack(IEnumerable<RollPiece> order,RollOptions options,int strategy,CancellationToken stop)
    {
        int gap=options.Gap*100;
        List<Bin> bins=[];
        foreach(var piece in order)
        {
            stop.ThrowIfCancellationRequested();
            for(int i=0;i<=bins.Count;i++)
            {
                bool fresh=i==bins.Count;
                var bin=fresh?new Bin(options.Width*100+gap,options.Limit*100+gap):bins[i];
                RollPosition? best=null;
                (int,int,int,int) score=default;
                foreach(var box in bin.Free)
                for(int r=0;r<=(options.Rotate && piece.W!=piece.H?1:0);r++)
                {
                    var p=new RollPosition(piece,box.X,box.Y,r==1);
                    int dx=box.R-p.X-p.W-gap,dy=box.B-p.Y-p.H-gap;
                    if(dx<0||dy<0)continue;
                    var key=strategy switch {
                        0=>(p.Y,p.X,r,0),
                        1=>(Math.Max(bin.Bottom,p.Y+p.H),p.Y,p.X,r),
                        2=>(Math.Min(dx,dy),Math.Max(dx,dy),p.Y,r),
                        _=>(p.Y+p.H,p.X,dx,r) };
                    if(best==null || key.CompareTo(score)<0){ best=p;score=key; }
                }
                if(best!=null)
                {
                    if(fresh)bins.Add(bin);
                    bin.Add(best,gap);
                    break;
                }
                if(fresh)throw new InvalidDataException("Страница не помещается в заданный формат.");
            }
        }
        return bins.Select(b=>new RollStrip(b.Items.ToArray())).ToArray();
    }
    public static RollStrip[] Solve(IReadOnlyList<CheckedFile> files,RollOptions options,CancellationToken stop)
    {
        var pieces=new List<RollPiece>();
        for(int f=0;f<files.Count;f++)
        for(int i=0;i<files[f].Pages.Length;i++)
        {
            var page=files[f].Pages[i];
            int w=checked((int)Math.Round(page.Original.MmX*100)),h=checked((int)Math.Round(page.Original.MmY*100));
            bool Fits(int x,int y)=>x>0 && y>0 && x<=options.Width*100 && y<=options.Limit*100;
            if(!Fits(w,h) && !(options.Rotate && Fits(h,w)))
                throw new InvalidDataException($"{Path.GetFileName(files[f].Path)} · стр. {page.Number} · {w/100d:0.##} × {h/100d:0.##} мм. Целиком не помещается в {options.Width} × {options.Limit} мм. Проверь ширину, длину, поворот и DPI.");
            pieces.Add(new(f,i,page.Number,w,h));
        }
        if(pieces.Count==0)throw new ArgumentException("Нет листов для раскладки.");
        IEnumerable<RollPiece>[] orders=[
            pieces.OrderByDescending(p=>p.H).ThenByDescending(p=>p.W),
            pieces.OrderByDescending(p=>(long)p.W*p.H),
            pieces.OrderByDescending(p=>Math.Max(p.W,p.H)).ThenByDescending(p=>p.H),
            pieces.OrderByDescending(p=>p.W).ThenByDescending(p=>p.H),pieces];
        RollStrip[]? best=null;
        (long,int,int) score=default;
        foreach(var order in orders)
        for(int method=0;method<4;method++)
        {
            var result=Pack(order,options,method,stop);
            var key=(result.Sum(s=>(long)s.FormHeight),result.Length,result.Sum(s=>s.Items.Count(p=>p.Turn)));
            if(best==null || key.CompareTo(score)<0){best=result;score=key;}
        }
        var pending=pieces.ToHashSet();
        foreach(var strip in best!)
        {
            stop.ThrowIfCancellationRequested();
            List<Box> used=[];
            foreach(var p in strip.Items)
            {
                var area=new Box(p.X,p.Y,p.X+p.W+options.Gap*100,p.Y+p.H+options.Gap*100);
                if(!pending.Remove(p.Piece)||p.X<0||p.Y<0||p.X+p.W>options.Width*100||
                    p.Y+p.H>options.Limit*100||used.Any(other=>!area.Separate(other)))
                    throw new IOException("Ошибка проверки границ или пересечение листов.");
                used.Add(area);
            }
        }
        if(pending.Count!=0)throw new IOException("В раскладке пропущен лист.");
        return best!;
    }
}
