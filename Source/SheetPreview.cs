using System.Runtime.InteropServices;
using SkiaSharp;
namespace Audion.Print;

internal sealed partial class DocumentEngine
{
    public (int Set,int Index) Locate(int side)
    {
        if(side>=0) for(int i=0;i<Sets.Length;i++)
        {
            if(side<Sets[i].Sides.Length) return (i,side);
            side-=Sets[i].Sides.Length;
        }
        throw new ArgumentOutOfRangeException(nameof(side));
    }

    public string Label(int set,int index)
    {
        var side=Sets[set].Sides[index];
        var items=side.Items;
        if(roll!=null)return $"{Sets[set].Title} · {items.Length} стр. · 100%";
        string detail="";
        if(items.Length>0)
        {
            var p=items[0].Area;
            double min=items.Min(x=>x.Area.Scale)*100,max=items.Max(x=>x.Area.Scale)*100;
            detail=min==max?$" · {min:0.#}%":$" · {min:0.#}–{max:0.#}%";
            if(items.Length==1) detail+=$" · {p.Width*25.4/Paper.DpiX:0.#} × {p.Height*25.4/Paper.DpiY:0.#} мм"+(p.Turn?" · 90°":"");
        }
        if(!isPdf && items.Length>1)
        {
            bool repeat=items.All(i=>i.File==items[0].File && i.Index==items[0].Index);
            return $"Лист {side.Sheet} · {(side.Back?"оборот":"лицо")} · {(repeat?"повторов":"изображений")} {items.Length}"+detail;
        }
        return side.Caption+detail;
    }

    void Visit(PrintedSide side,CancellationToken stop,Action<IPageSource,Placement> draw,Action<int,int,int,int> line,JobIcc? compare=null,bool comparing=false)
    {
        foreach(var group in side.Items.GroupBy(i=>i.File))
        {
            stop.ThrowIfCancellationRequested();
            using IPageSource source=!comparing?Open(group.Key):
                viaPdf?new WicPages(files[group.Key].Path,dpi,compare):
                isPdf || roll!=null && IsPdfPath(inputs[group.Key].Name)?new PdfPages(inputs[group.Key],mediaBox,compare):
                new WicPages(inputs[group.Key].Name,dpi,compare);
            int last=-1;
            foreach(var item in group)
            {
                stop.ThrowIfCancellationRequested();
                if(last!=item.Index) source.Select(viaPdf && !comparing?item.Index+1:item.Number);
                last=item.Index;
                draw(source,item.Area);
            }
        }
        if(!side.Marks) return;
        int dx=Math.Max(1,Paper.DpiX/32),dy=Math.Max(1,Paper.DpiY/32);
        foreach(var item in side.Items)
        {
            var p=item.Area;
            foreach(int a in new[]{-1,1}) foreach(int b in new[]{-1,1})
            {
                int x=p.X+(a==1?p.Width:0),y=p.Y+(b==1?p.Height:0);
                if(x+a*dx>=0 && x+a*dx<Paper.Width && y<Paper.Height) line(x,y,x+a*dx,y);
                if(y+b*dy>=0 && y+b*dy<Paper.Height && x<Paper.Width) line(x,y,x,y+b*dy);
            }
        }
    }

    internal record Sample(string Title,byte[]? Image,string? Error,string? SameAs=null);
    public Sample[] CompareColour(int side,CancellationToken stop)
    {
        var (set,index)=Locate(side);
        var list=new List<Sample>();
        foreach(string profile in new[]{"Драйвер","sRGB","CMYK","CMYK · FOGRA39"})
        {
            stop.ThrowIfCancellationRequested();
            string title=profile switch{"Драйвер"=>"Без ICC Audion","CMYK"=>"CMYK · U.S. Web Coated (SWOP) v2",_=>profile};
            try
            {
                using var comparison=JobIcc.Create(new(draft.Settings){["Цветовой профиль"]=profile});
                var png=Preview(set,index,stop,comparison,true);
                var same=list.FirstOrDefault(x=>x.Image!=null && x.Image.AsSpan().SequenceEqual(png));
                list.Add(new(title,png,null,same?.Title));
            }
            catch(Exception e) when(e is IOException or InvalidDataException or ArgumentException)
            { list.Add(new(title,null,e.Message)); }
        }
        return list.ToArray();
    }
    public byte[] Preview(int set,int index,CancellationToken stop=default)=>Preview(set,index,stop,null,false);
    byte[] Preview(int set,int index,CancellationToken stop,JobIcc? comparison,bool compare)
    {
        lock(Gate)
        {
            stop.ThrowIfCancellationRequested();
            var side=Sets[set].Sides[index];
            var Paper=AreaFor(set);
            double k=900d/Math.Max(Paper.PhysicalX/(double)Paper.DpiX,Paper.PhysicalY/(double)Paper.DpiY);
            int X(int n)=>(int)Math.Round(n*k/Paper.DpiX);
            int Y(int n)=>(int)Math.Round(n*k/Paper.DpiY);
            int left=Math.Clamp(Paper.OffsetX,0,Paper.PhysicalX-Paper.Width);
            int top=Math.Clamp(Paper.OffsetY,0,Paper.PhysicalY-Paper.Height);
            using var bmp=new SKBitmap(Math.Max(1,X(Paper.PhysicalX)),Math.Max(1,Y(Paper.PhysicalY)),
                SKColorType.Bgra8888,SKAlphaType.Opaque);
            using var canvas=new SKCanvas(bmp);
            using var paint=new SKPaint { Color=SKColors.White };
            canvas.Clear(new SKColor(205,213,223));
            canvas.DrawRect(X(left),Y(top),X(Paper.Width),Y(Paper.Height),paint);
            canvas.Flush();
            paint.Color=SKColors.Black;
            Visit(side,stop,(source,p)=>
            {
                int x=Math.Clamp(X(p.X+left),0,bmp.Width-1),y=Math.Clamp(Y(p.Y+top),0,bmp.Height-1);
                var t=new Placement(x,y,Math.Clamp(X(p.X+left+p.Width)-x,1,bmp.Width-x),Math.Clamp(Y(p.Y+top+p.Height)-y,1,bmp.Height-y),p.Turn,1);
                Tiles(source,t,brightness,stop,(buf,l,r,w,h)=>
                {
                    for(int i=0;i<h;i++)
                        Marshal.Copy(buf,i*w*4,bmp.GetPixels()+(i+r+y)*bmp.RowBytes+(x+l)*4,w*4);
                });
            },(x,y,u,v)=>canvas.DrawLine(X(x+left),Y(y+top),X(u+left),Y(v+top),paint),comparison,compare);
            canvas.Flush();
            using var png=bmp.Encode(SKEncodedImageFormat.Png,100);
            return png.ToArray();
        }
    }
}