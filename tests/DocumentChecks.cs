using System.Runtime.InteropServices;
using SkiaSharp;

namespace Audion.Print;

// A memory DC is deliberately used instead of a spooler or a virtual printer.
static class DocumentChecks
{
    [DllImport("gdi32")] static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32")] static extern bool DeleteDC(nint dc);
    [DllImport("gdi32")] static extern nint CreateDIBSection(nint dc,int[] info,int use,out nint pixels,nint file,int offset);
    [DllImport("gdi32")] static extern bool DeleteObject(nint handle);
    [DllImport("gdi32")] static extern nint SelectObject(nint dc,nint handle);
    [DllImport("gdi32")] static extern bool GdiFlush();

    static int Pixel(IPageSource source,bool vector,bool clip=false)
    {
        nint dc=CreateCompatibleDC(0);
        nint bitmap=CreateDIBSection(dc,[40,256,-256,0x00200001,0,0,0,0,0,0],0,out var data,0,0);
        if(dc==0 || bitmap==0 || data==0) throw new IOException("Memory DC unavailable.");
        var old=SelectObject(dc,bitmap);
        try
        {
            DocumentGdi.Render(dc,source,clip?new(40,40,175,175,true,1):new(0,0,256,256,false,1),vector,0,default,clip);
            GdiFlush();
            if(clip)
            {
                for(int y=0;y<256;y++)
                for(int x=0;x<256;x++)
                    if((x<40 || y<40 || x>=215 || y>=215) && (Marshal.ReadInt32(data,(y*256+x)*4)&0xffffff)!=0)
                        throw new IOException($"Drawing outside placement {x},{y}");
            }
            return Marshal.ReadInt32(data,(128*256+128)*4)&0xffffff;
        }
        finally { SelectObject(dc,old); DeleteObject(bitmap); DeleteDC(dc); }
    }
    static void CheckRoll(Action<bool,string> test)
    {
        test(DocumentEngine.JobOrder(2,2,true).SequenceEqual([(0,1),(1,1),(0,2),(1,2)]),"separate complete roll kits");
        test(DocumentEngine.JobOrder(2,2,false).SequenceEqual([(0,1),(0,2),(1,1),(1,2)]),"ordinary document order");
        var settings=new RollOptions(1050,2000,0,true);
        CheckedFile Pages(params (double W,double H)[] sizes)=>new("example.pdf",
            sizes.Select((s,i)=>new DocumentPage(i+1,new(s.W,s.H),default)).ToArray());
        var figures=Pages((350,750),(500,800),(350,600),(600,350),(350,600),(350,750),(500,800));
        var strip=RollPacking.Solve([figures],settings,default).Single();
        test(strip.Width==105000 && strip.Length==200000 && strip.FormHeight==2016 &&
            strip.Items.Length==7 && strip.Items.All(p=>!p.Turn),"figures on one 1050 x 2000 strip");
        test(settings.FormWidth(1066.8m)==1066 && settings.FormWidth(1063.9m)==1063 &&
            settings.FormWidth(914)==1061,"allow for real stock without reducing pages");
        var paper=new PaperArea(24943,47384,600,600,25182,47623,119,119);
        var placed=DocumentEngine.Place(strip,paper);
        bool Safe(PlacedPage[] pages)=>pages.All(p=>p.Area.Scale==1 && p.Area.X>=0 && p.Area.Y>=0 &&
            p.Area.X+p.Area.Width<=paper.Width && p.Area.Y+p.Area.Height<=paper.Height &&
            pages.All(b=>b==p || p.Area.X+p.Area.Width<=b.Area.X || b.Area.X+b.Area.Width<=p.Area.X ||
                p.Area.Y+p.Area.Height<=b.Area.Y || b.Area.Y+b.Area.Height<=p.Area.Y));
        test(Safe(placed) && placed.Select(p=>p.Number).Order().SequenceEqual([1,2,3,4,5,6,7]),"no overlap on printer pixel grid");
        var touching=placed.Where(p=>p.Area.Y==placed.Single(x=>x.Number==1).Area.Y).OrderBy(p=>p.Area.X).ToArray();
        test(touching.Length==3 && touching[0].Area.X+touching[0].Area.Width==touching[1].Area.X &&
            touching[1].Area.X+touching[1].Area.Width==touching[2].Area.X,"shared edges without gutters");
        var extra=RollPacking.Solve([Pages((1050,2000),(1050,2000)),Pages((1050,500))],settings,default);
        test(extra.Length==3 && extra.Sum(s=>s.Items.Length)==3 && extra[^1].FormHeight==516,"full strips and short tail");
        test(RollPacking.Solve([Pages((1100,400))],settings,default).Single().Items.Single().Turn,"rotation required");
        test(RollPacking.Solve([Pages((525,1500),(525,1500))],settings with {Gap=1},default).Length==2,"gap prevents overlap");
        void Reject(Action f,string label)
        {
            bool failed=false;
            try {f();} catch(Exception e)when(e is IOException or ArgumentException or InvalidDataException){failed=true;}
            test(failed,label);
        }
        Reject(()=>RollPacking.Solve([Pages((1100,400))],settings with {Rotate=false},default),"rotation disabled");
        Reject(()=>RollPacking.Solve([Pages((1100,1100))],settings,default),"no fit instead of shrinking");
        Reject(()=>DocumentEngine.Place(strip,paper with {Width=24000}),"no clipping at driver boundary");
        Reject(()=>RollOptions.Read(new(){[RollOptions.GapKey]="-1"}),"negative gap");
        var rng=new Random(1234);
        var random=Enumerable.Range(0,60).Select(i=>Pages((rng.Next(80,1000),rng.Next(90,1200)))).ToArray();
        var plan=RollPacking.Solve(random,settings with {Gap=2},default);
        test(plan.All(s=>Safe(DocumentEngine.Place(s,paper))) &&
            plan.SelectMany(s=>s.Items).Select(p=>p.Piece.File).Order().SequenceEqual(Enumerable.Range(0,60)),
            "60 mixed sizes, one placement per page");
    }
    static void CheckImposition(Action<bool,string> test)
    {
        var wide=new PaperArea(2800,1900,254,254,2970,2100,70,115);
        CheckedFile FileWith(int n)=>new("test",Enumerable.Range(1,n).Select(i=>new DocumentPage(i,new(90,120),default)).ToArray());
        SheetSet[] Plan(int n, Dictionary<string,string> values)=>Imposition.Make(wide,[FileWith(n)],Imposition.Effective(values),false);
        void Deny(Action run,string name)
        {
            bool refused=false;
            try{run();}catch(Exception e)when(e is InvalidDataException or ArgumentException){refused=true;}
            test(refused,name);
        }
        var book=Plan(8,new(){[Imposition.Layout]=Imposition.Book})[0];
        test(book.Sides.Length==4 && book.Sides.SelectMany(s=>s.Items.Select(i=>i.Number)).SequenceEqual([8,1,2,7,6,3,4,5]),"booklet signatures");
        test(book.Sides.Select(s=>s.Back).SequenceEqual([false,true,false,true]),"booklet sides");
        var repaired=DocumentEngine.SelectSide([book],1);
        test(repaired.Sides.Length==1 && repaired.Sides[0].Back && repaired.Sides[0].Items.Select(i=>i.Number).SequenceEqual([2,7]),"repair only booklet reverse side");
        test(DocumentEngine.Shape(wide,repaired.Sides[0])==DocumentEngine.Shape(wide,book.Sides[1]) &&
            DocumentEngine.Shape(wide with {Width=wide.Width-1},repaired.Sides[0])!=DocumentEngine.Shape(wide,book.Sides[1]),"repair pins placement and printable area");
        test(DocumentEngine.SelectSide([book,book],4).Sides.Single()==book.Sides[0],"side number across files");
        bool refusedRepair=false;
        try{DocumentEngine.SelectSide([book],4);}catch(IOException){refusedRepair=true;}
        test(refusedRepair,"invalid side cannot fall back to full document");
        var padded=Plan(9,new(){[Imposition.Layout]=Imposition.Book})[0];
        test(padded.Sides.Length==6 && padded.Sides[0].Items.Single().Area.X>=1400 && padded.Sides.Sum(s=>s.Items.Length)==9,"blank back cover");
        test(Plan(1,new(){[Imposition.Layout]=Imposition.Book})[0].Sides[1].Items.Length==0,"empty booklet back");
        foreach(var n in new[]{2,4,6,9,16})
        {
            var grid=Plan(n+1,new(){[Imposition.Layout]=Imposition.Nup,["Страниц на стороне"]=n.ToString()})[0];
            test(grid.Sides.Length==2 && grid.Sides[0].Items.Length==n && grid.Sides[1].Items.Single().Number==n+1
                && grid.Sides[0].Items.All(i=>i.Area.X>=0 && i.Area.Y>=0 && i.Area.X+i.Area.Width<=wide.Width && i.Area.Y+i.Area.Height<=wide.Height),"grid "+n);
        }
        var reverse=Plan(5,new(){["Стороны"]="Дуплекс · длинный край",["Порядок листов"]="Обратный"})[0];
        test(reverse.Sides.Select(s=>s.Items.FirstOrDefault()?.Number??0).SequenceEqual([5,0,3,4,1,2]),"reverse duplex pairs");
        var repeated=Imposition.RepeatSheets(Plan(3,new(){["Стороны"]="Дуплекс · длинный край"})[0].Sides,2,true);
        test(repeated.Select(s=>s.Items.FirstOrDefault()?.Number??0).SequenceEqual([1,2,1,2,3,0,3]),"uncollated duplex blank");
        test(Imposition.Scale("92,5")==Imposition.Scale("92.5") && Math.Abs(Imposition.Scale("92,5")-.925)<1e-8,"tenths percent");
        Deny(()=>Imposition.Scale("14.33"),"precision limit");
        Deny(()=>Plan(1,new(){["Масштаб"]=Imposition.Custom,[Imposition.Percent]="900"}),"block crop on custom scale");
        var tiles=new Dictionary<string,string>{[Imposition.Layout]=Imposition.Repeat,["Поля, мм"]="3",["Зазор, мм"]="2",["Метки реза"]="Да"};
        var layout=Imposition.Make(wide,[FileWith(1)],tiles,true);
        test(layout.Single().Sides.Single().Items.Length==9 && layout[0].Sides[0].Marks,"repeat 3 x 3");
        tiles[Imposition.Layout]=Imposition.Mix;
        var mix=Imposition.Make(wide,[FileWith(3),FileWith(7)],tiles,true).Single();
        test(mix.Sides.Length==2 && mix.Sides[0].Items[3].File==1 && mix.Sides[1].Items[0].Number==7,"fill grid across files");
        tiles["Зазор, мм"]="0";
        Deny(()=>Imposition.Make(wide,[FileWith(1)],tiles,true),"protect neighbours from trim marks");
        var stored=new DriverBook(new()).SaveJob("A",[1,2],"PDF",new(){["Страницы"]="2",["Масштаб"]="100%"}).Prefer("A");
        var renamed=stored.Rename("A","B");
        test(renamed.Preferred=="B" && renamed.Job("B","PDF")?.Count==1 && renamed.Job("B","PDF")?["Масштаб"]=="100%" &&
            renamed.Job("B","Изображения")==null && stored.Presets.ContainsKey("A"),"driver preset without file selection");
    }
    public static void Run(Action<bool,string> test)
    {
        ColourChecks.Run(test);
        CheckImposition(test);
        CheckRoll(test);
        var screen=new KyoceraHalftone();
        int opened=0;
        byte[] SelectScreen(byte[] input,string option="Gradation")=>screen.Select(input,new(option,false),(bytes,_)=>{
            opened++;
            bytes[0]=42;
            return bytes;
        });
        byte[] baseline=[1,2,3];
        SelectScreen(baseline)[0]=0;
        test(baseline[0]==1 && SelectScreen(baseline)[0]==42 && opened==1,"KX job keeps an isolated driver response");
        bool RejectScreen(byte[] data,string option)
        {
            try { SelectScreen(data,option); return false; }
            catch(IOException){ return true; }
        }
        test(RejectScreen([1,2,4],"Gradation"),"KX rejects changed input before send");
        test(RejectScreen(baseline,"Normal") && opened==1,"KX rejects changed screen before send");
        bool ecoChanged=false;
        try { screen.Select(baseline,new("Gradation",true),(bytes,_)=>bytes); }
        catch(IOException){ecoChanged=true;}
        test(ecoChanged,"KX does not reuse a proof after an EcoPrint change");
        var paper=new PaperArea(1000,2000,254,254,1100,2100);
        test(paper.Fit(new(180,90),"100%",true)==new Placement(50,100,900,1800,true,1),"rotate without resizing");
        test(paper.Fit(new(50,50),"Уменьшить только крупные",true).Width==500,"never enlarge");
        test(paper.Fit(new(50,50),"Вписать",false).Width==1000,"fit usable area");
        bool denied=false;
        try { paper.Fit(new(100.2,200),"100%",false); } catch(InvalidDataException){denied=true;}
        test(denied,"block clipping at original scale");
        test(DocumentEngine.Range("3,1–2",3).SequenceEqual([3,1,2]),"page order");
        denied=false;
        try { DocumentEngine.Range("1,4",3); } catch(InvalidDataException){denied=true;}
        test(denied,"reject missing page");
        string temp=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"));
        string sample=temp+".docx";
        try
        {
            File.WriteAllBytes(sample,[1,2,3]);
            var fingerprint=OfficeProof.Fingerprint(sample);
            OfficeProof.VerifySource(sample,fingerprint);
            File.WriteAllBytes(sample,[3,2,1]);
            denied=false;
            try { OfficeProof.VerifySource(sample,fingerprint); } catch(IOException){denied=true;}
            test(denied,"Office document changed after proof, same length");
            denied=false;
            try { OfficeProof.VerifySource(sample+".missing",fingerprint); } catch(IOException){denied=true;}
            test(denied,"Office document unavailable after proof");
        }
        finally { File.Delete(sample); }
        using var image=new SKBitmap(256,256);
        foreach(var format in new[]{SKEncodedImageFormat.Png,SKEncodedImageFormat.Jpeg})
        {
            bool jpeg=format==SKEncodedImageFormat.Jpeg;
            image.Erase(SKColors.Red);
            if(!jpeg) image.SetPixel(0,0,SKColors.Transparent);
            string file=temp+(jpeg?".jpg":".png");
            try
            {
                using var encoded=image.Encode(format,100);
                var original=encoded.ToArray();
                File.WriteAllBytes(file,original);
                using var input=File.OpenRead(file);
                using var wic=new WicPages(file,256);
                var size=wic.Select(1);
                using var colour=JobIcc.Create(new(){["Цветовой профиль"]="sRGB"});
                using var managed=new WicPages(file,256,colour);
                managed.Select(1);
                test((Pixel(managed,false,true)&0xff0000)>=0xfa0000,"ICC WIC GDI rotated "+format);
                test(size.MmX==25.4 && size.MmY==25.4,"physical size "+format);
                test((Pixel(wic,false,true)&0xff0000)>=0xfa0000,"roll rotated clipped WIC "+format);
                test((Pixel(wic,false)&0xff0000)>=0xfa0000,"WIC GDI "+format);
                if(!jpeg)
                {
                    int start=2500, tiles=0;
                    DocumentEngine.Tiles(wic,new(0,0,2500,2000,true,1),0,default,(buf,x,y,width,height)=>
                    {
                        if(y!=0 || height!=2000 || x+width!=start || buf[2]!=255)
                            throw new IOException("WIC rotation gap.");
                        start=x; tiles++;
                    });
                    test(tiles==3 && start==0,"rotated WIC tiles cover image once");
                    DocumentEngine.Tiles(wic,new(0,0,256,256,true,1),0,default,(buf,_,_,_,_)=>
                        test(buf[0]==0 && buf[255*4]==255 && buf[255*4+1]==255,"white corner moves clockwise"));
                }
                using var pdf=new FileStream(file+".pdf",FileMode.CreateNew,FileAccess.ReadWrite,FileShare.Read,4096,FileOptions.DeleteOnClose);
                ImagePdf.Write(pdf,input,wic,[1],default);
                if(jpeg)
                {
                    byte[] all=new byte[pdf.Length]; pdf.ReadExactly(all); pdf.Position=0;
                    test(all.AsSpan().IndexOf(original)>=0,"preserve JPEG bytes");
                }
                using var doc=new PdfPages(pdf,false);
                test(doc.Count==1 && Math.Abs(doc.Select(1).MmX-25.4)<0.001,"PDF page and size "+format);
                test((Pixel(doc,false)&0xff0000)>=0xfa0000,"PDF raster GDI "+format);
                test((Pixel(doc,true,true)&0xff0000)>=0xfa0000,"roll rotated clipped PDF "+format);
                test((Pixel(doc,true)&0xff0000)>=0xfa0000,"PDF native GDI "+format);
                if(!jpeg)
                {
                    byte[] first=new byte[1024];
                    doc.Band(new(0,0,256,256,false,1),0,1,first);
                    test(first.Take(3).All(c=>c==255) && first[4]==0 && first[6]==255,"transparent print background");
                    int end=0, bands=0;
                    DocumentEngine.Bands(doc,new(0,0,2000,2500,false,1),0,default,(buf,y,rows)=>
                    {
                        if(y!=end || buf[2]<250 || buf[(rows*2000-1)*4+2]<250) throw new IOException("Band gap.");
                        end+=rows; bands++;
                    });
                    test(end==2500 && bands==3,"PDF band coverage");
                }
            }
            finally { File.Delete(file); }
        }
    }
}
