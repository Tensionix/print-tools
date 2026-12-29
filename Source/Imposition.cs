namespace Audion.Print;

internal record PlacedPage(int File,int Index,int Number,Placement Area);
internal record PrintedSide(PlacedPage[] Items, bool Back, int Sheet, bool Marks)
{
    public string Caption => $"Лист {Sheet} · {(Back?"оборот":"лицо")} · " +
        (Items.Length==0?"пустая сторона":Items.Length>8?$"{Items.Length} позиций":"стр. "+string.Join(", ",Items.Select(x=>x.Number)));
}
internal record SheetSet(string Title,PrintedSide[] Sides);

internal static class Imposition
{
    public const string Layout="Размещение",One="Одна страница",Nup="Несколько страниц",Book="Брошюра",
        Repeat="Повторить изображение",Mix="Разные изображения",Custom="Заказной",Percent="Масштаб, %";
    public static bool Tiling(string? mode)=>mode is Repeat or Mix;
    public static double Scale(string value)
    {
        decimal n=Program.Number(value);
        if(n is <0.1m or >1000 || decimal.Round(n,1)!=n)
            throw new ArgumentException("Задай масштаб от 0,1 до 1000% с шагом 0,1%.");
        return (double)n/100;
    }
    public static int PerSide(string? value)=>value switch {
        "2"=>2,"3"=>3,"4"=>4,"6"=>6,"9"=>9,"16"=>16,_=>throw new ArgumentException("Проверь число страниц на стороне.") };
    public static Dictionary<string,string> Effective(Dictionary<string,string> input)
    {
        var values=new Dictionary<string,string>(input);
        if(values.GetValueOrDefault(Layout)==Book)
        {
            values["Ориентация"]="Альбомная";
            values["Разбор по копиям"]="Да";
            values["Стороны"]="Дуплекс · короткий край";
        }
        return values;
    }

    public static IEnumerable<PrintedSide> RepeatSheets(PrintedSide[] sides,int copies,bool duplex)
    {
        foreach(var pair in sides.Chunk(duplex?2:1))
        for(int i=0;i<copies;i++)
        {
            foreach(var side in pair)yield return side;
            if(duplex && pair.Length==1 && i+1<copies) yield return new([],true,pair[0].Sheet,false);
        }
    }

    public static SheetSet[] Make(PaperArea paper,IReadOnlyList<CheckedFile> docs,Dictionary<string,string> settings,bool images)
    {
        string Get(string k,string initial)=>settings.GetValueOrDefault(k,initial);
        string mode=Get(Layout,One);
        bool book=mode==Book, tile=Tiling(mode), landscape=paper.MmX>paper.MmY;
        if(mode is not (One or Nup or Book or Repeat or Mix) || tile && !images)
            throw new ArgumentException("Проверь размещение и формат документов.");
        if(book && (!landscape || Get("Стороны","")!="Дуплекс · короткий край"))
            throw new ArgumentException("Для брошюры нужен альбомный лист с дуплексом по короткому краю.");
        bool duplex=Get("Стороны","Односторонняя")!="Односторонняя";
        bool auto=Get("Ориентация","Авто")=="Авто";
        string scale=Get("Масштаб","Вписать");
        double factor=scale==Custom?Scale(Get(Percent,"100")):1;
        int count=book?2:mode==Nup?PerSide(Get("Страниц на стороне","2")):1;
        int cols=count switch {2=>1,4 or 6=>2,9=>3,16=>4,_=>1},rows=count/cols;
        if(landscape) (cols,rows)=(rows,cols);
        int gapX=0,gapY=0,marginX=0,marginY=0;
        int width=paper.Width/cols,height=paper.Height/rows;
        bool marks=tile && Get("Метки реза","Нет")=="Да";
        if(tile)
        {
            double Mm(string key,string initial)
            {
                decimal n=Program.Number(Get(key,initial));
                if(n<0 || n>5000) throw new ArgumentException("Проверь поле «"+key+"».");
                return (double)n;
            }
            int X(double mm)=>checked((int)Math.Round(mm*paper.DpiX/25.4));
            int Y(double mm)=>checked((int)Math.Round(mm*paper.DpiY/25.4));
            double margin=Mm("Поля, мм","3"), gap=Mm("Зазор, мм","2");
            width=X(Mm("Ширина ячейки, мм","90"));height=Y(Mm("Высота ячейки, мм","50"));
            if(marks && (margin<1 || gap<2)) throw new ArgumentException("Для меток реза задай поля от 1 мм и зазор от 2 мм.");
            if(width<1 || height<1) throw new ArgumentException("Укажи положительные размеры ячейки.");
            gapX=X(gap);gapY=Y(gap);
            cols=(paper.Width-2*X(margin)+gapX)/(width+gapX);
            rows=(paper.Height-2*Y(margin)+gapY)/(height+gapY);
            if(cols<1 || rows<1) throw new ArgumentException("Ячейка с полями не помещается в область печати.");
            if((long)cols*rows>1000) throw new ArgumentException("Более 1000 ячеек на стороне. Увеличь размер ячейки.");
            count=cols*rows;
            marginX=(paper.Width-cols*width-(cols-1)*gapX)/2;
            marginY=(paper.Height-rows*height-(rows-1)*gapY)/2;
        }
        var box=paper with { Width=width,Height=height };
        var sets=new List<SheetSet>();
        for(int f=0;f<docs.Count;f++)
        {
            for(int j=0;j<docs[f].Pages.Length;j++)
            {
                var page=docs[f].Pages[j];
                try
                {
                    var p=box.Fit(page.Original,scale,auto,factor);
                    docs[f].Pages[j]=page with { Output=p };
                }
                catch(InvalidDataException ex)
                { throw new InvalidDataException($"{Path.GetFileName(docs[f].Path)} · стр. {page.Number} · {ex.Message}",ex); }
            }
        }
        var all=Enumerable.Range(0,docs.Count);
        foreach(var files in mode==Mix?new[]{all}:all.Select(f=>(IEnumerable<int>)new[]{f}))
        {
            var pages=files.SelectMany(f=>docs[f].Pages.Select((_,j)=>(f,j))).ToArray();
            var sides=new List<PrintedSide>();
            void Side(IEnumerable<int> indices)
            {
                var items=new List<PlacedPage>();
                int cell=0;
                foreach(int n in indices)
                {
                    int x=marginX+cell%cols*(width+gapX), y=marginY+cell/cols*(height+gapY);
                    cell++;
                    if(n>=pages.Length) continue;
                    var (file,j)=pages[n];
                    var page=docs[file].Pages[j];
                    var p=page.Output;
                    items.Add(new(file,j,page.Number,p with { X=x+p.X,Y=y+p.Y }));
                }
                sides.Add(new(items.ToArray(),duplex && sides.Count%2==1,sides.Count/(duplex?2:1)+1,marks));
            }
            if(book)
            {
                int padded=(pages.Length+3)/4*4;
                for(int i=0;i<padded/2;i+=2)
                {
                    Side([padded-1-i,i]);
                    Side([i+1,padded-2-i]);
                }
            }
            else if(mode==Repeat)
                for(int i=0;i<pages.Length;i++) Side(Enumerable.Repeat(i,count));
            else
                for(int i=0;i<pages.Length;i+=count) Side(Enumerable.Range(i,Math.Min(count,pages.Length-i)));
            if(!book && Get("Порядок листов","Прямой")=="Обратный")
            {
                sides=sides.Chunk(duplex?2:1).Reverse().SelectMany(pair=>
                    duplex && pair.Length==1?new[]{pair[0],new PrintedSide([],true,pair[0].Sheet,false)}:pair).ToList();
            }
            sets.Add(new(mode==Mix?"Комплект изображений":Path.GetFileName(docs[files.First()].Path),sides.ToArray()));
        }
        return sets.ToArray();
    }
}