using System.Text.Json;
namespace Audion.Print;

internal static class AutomationChecks
{
    public static void Run(Action<bool,string> test)
    {
        var queue=new QueueInfo("KX","Normal",0,[],false,"Kyocera KX","1","port",null);
        var opts=new PrinterOptions([new(8,"A3",297,420)],[new(1,"Tray")],true,true);
        var route=new Route(queue.Name,null,false,[],queue,["Элитный"],"Элитный",opts);
        var canon=route with {Queue=queue with {Driver="Canon iP7200 series"}};
        var group=Automation.Resolve("both",new("L1","R1",Roll.Standard(),new()),[]);
        var pdf=DocumentType.All.Single(f=>f.Name=="PDF");
        var img=DocumentType.All.Single(f=>f.Name=="Изображения");
        var hp=route with {Roll=true,Queue=queue with {Driver="HP DesignJet HPGL2 Driver"}};
        test(Make(hp,pdf,new()).Settings[PlotQuality.Label]==PlotQuality.Best &&
            Make(hp,img,new()).Settings[PlotQuality.Label]==PlotQuality.Best,"HP quality defaults on PDF and images");
        test(!Make(route,pdf,new()).Settings.ContainsKey(PlotQuality.Label),"no HP slider on office devices");
        Reject(()=>Make(hp,pdf,new(){["Бумага"]="Матовая фотобумага",[PlotQuality.Label]=PlotQuality.Normal}),"matte quality unavailable in CLI");
        test(Make(hp,img,new(){["Бумага"]="Матовая фотобумага",[PlotQuality.Label]=PlotQuality.Fast}).Settings[PlotQuality.Label]==PlotQuality.Fast,"fast matte draft");

        PrintDraft Make(Route r,DocumentType f,Dictionary<string,string> settings)
        {
            var input=new JobInput(1,r.Name,f.Name,Copies:2,Settings:settings);
            return r.Draft(f,[Path.GetFullPath("test"+f.Extensions[0])],input);
        }
        void Reject(Action action,string label)
        {
            try { action(); }
            catch(ArgumentException) { test(true,label);return; }
            test(false,label);
        }
        var rollOpts=opts with {Bins=[new(257,"Рулон 1"),new(258,"Рулон 2"),new(259,"Рулон 3")]};
        var hpRoll=hp with {Options=rollOpts};
        foreach(var type in new[]{DocumentType.Packed,pdf,img})
        {
            var values=Make(hpRoll,type,new()).Settings;
            test(values[RollFeed.Key]==RollFeed.Auto && !values.ContainsKey("Лоток"),"auto roll default "+type.Name);
        }
        var legacy=Make(hpRoll,pdf,new(){["Лоток"]="Рулон 2"});
        test(legacy.Settings[RollFeed.Key]=="Рулон 2","legacy roll name");
        Reject(()=>Make(hpRoll,pdf,new(){["Лоток"]="Рулон 2",["Рулон"]="Рулон 1"}),"conflicting roll fields");
        test(Make(route,pdf,new()).Settings.ContainsKey("Лоток") && !Make(route,pdf,new()).Settings.ContainsKey("Рулон"),"tray label for office");
        var oldBook=new DriverBook(new()).SaveJob("Элитный",[1],"PDF",new(){["Лоток"]="Рулон 3"});
        test(Make(hpRoll with {Book=oldBook},pdf,new()).Settings[RollFeed.Key]=="Рулон 3","old HP preset");
        var one=new HpMedia(1,1063.7m,"Бумага с покрытием",19.66m,true,10.08m);
        var two=one with {Slot=2,WidthMm=1066.8m,Active=true,Metres=6};
        var three=one with {Slot=3,WidthMm=914m,Metres=40};
        RollFeed Pick(string source,string paper,params HpMedia[] rolls)=>RollFeed.Pick(
            new(){["Рулон"]=source,["Бумага"]=paper},rolls,rollOpts,1061,1050,4.032m);
        const string auto="Автоматически",profile="По профилю",matte="Матовая фотобумага";
        test(Pick(auto,profile,two,three,one).Selected==one,"fullest suitable before active or wider");
        test(Pick(auto,profile,one with {Metres=6},two).Selected==two,"active at equal length");
        test(Pick(auto,profile,two with {Metres=4.031m},one with {Metres=null}).Problem!=null,"require enough stock for all copies");
        test(Pick(auto,matte,one,two with {Paper=matte}).Selected?.Slot==2,"auto requires actual paper");
        test(Pick(auto,matte,one,two).Problem!=null,"no silent substitution");
        test(Pick("Рулон 2",matte,one,two).Selected==two,"manual material override");
        test(Pick("Рулон 2",profile,one,two with {Metres=.13m}).Problem!=null,"no manual rerouting");
        test(Pick(auto,profile,one with {MarginsMm=16}).Problem!=null,"verify printable width");
        test(Pick(auto,profile,one with {Slot=4}).Problem!=null,"driver must expose slot");
        test(Pick(auto,profile).Problem!=null,"sensor outage");
        var missing=Pick(auto,matte,one,two);
        var ask=new Dictionary<string,string>{["Бумага"]=matte};
        var advice=PaperAdvice.Before("HP",ask,[one,two],missing);
        var ready=queue with {Name="HP",Driver="HP DesignJet HPGL2 Driver"};
        test(advice is {WidthMm:1067,Metres:4.032m,Paper:matte} && advice.Prompt(ready).Contains("Загрузи рулон"),"load correct media on selected plotter");
        var job=new JobInfo(173,"Audion test","Printing",1,0,50,null,1);
        var printing=ready with {Jobs=[job],Count=1};
        test(advice!.Prompt(printing).Contains("дождись") && !advice.Prompt(printing).Contains("Загрузи"),"prepare only for busy printer");
        test(PaperAdvice.Before("HP",ask,[one],layoutWidth:900)?.WidthMm==914,"before files are selected");
        test(PaperAdvice.Before("HP",ask,null,missing)==null,"no load instructions when offline");
        test(PaperAdvice.Before("HP",ask,[one with {Paper=matte}],missing)==null,"loaded paper clears notice");
        test(PaperAdvice.Before("HP",new(){["Рулон"]="Рулон 1",["Бумага"]=matte},[one],Pick("Рулон 1",matte,one))==null,
            "intentional material override respected");
        test(PaperAdvice.Before("HP",new(),[one with {Metres=2}],Pick(auto,profile,one with {Metres=2}))?.Paper==one.Paper,
            "known shortage requests replacement");
        test(PaperAdvice.Before("HP",new(),[one with {Metres=null}],Pick(auto,profile,one with {Metres=null}))==null,
            "unknown length does not imply replacement");
        PaperAdvice.Track(ready.Name,job.Id,job.Title!,one);
        test(PaperAdvice.Running(printing,[one])==null,"no warning while stocked");
        test(PaperAdvice.Running(printing,[one with {Low=true}])!.Contains(one.Paper),"low paper in current job");
        test(PaperAdvice.Running(printing with {Status="PaperOut"},[])!.Contains(one.Paper),"paper out during monitored job");
        test(!PaperAdvice.Running(printing with {Status="PaperOut",Jobs=[job with {Title="external"}]},[])!.Contains(one.Paper),
            "do not guess external job material");
        var deck=DocumentType.All.Single(f=>f.Name=="PowerPoint");
        const string hq="Высокое качество макета",edge="Дуплекс · короткий край";
        var deckBook=new DriverBook(new()).SaveJob("Элитный",[1],deck.Name,new(){
            [hq]="Включить",["Стороны"]=edge,["Тип бумаги"]="Обычная",["Слайды"]="5"});
        var deckRoute=route with {Book=deckBook};
        var deckDraft=Make(deckRoute,deck,new());
        test(deckRoute.Proof(deck) && deckDraft.Settings[hq]=="Включить" &&
            deckDraft.Settings["Стороны"]==edge && deckDraft.Settings["Тип бумаги"]=="Обычная" &&
            deckDraft.Settings["Слайды"]=="","PowerPoint preset keeps quality and duplex without a slide range");
        test(Make(deckRoute,deck,new(){[hq]="Выключить"}).Settings[hq]=="Выключить" &&
            Make(route,deck,new()).Settings[hq]=="Как в презентации","PowerPoint job override and unchanged default");
        var word=DocumentType.All.Single(f=>f.Name=="Word");
        var excel=DocumentType.All.Single(f=>f.Name=="Excel");
        test(route.Proof(word) && route.Proof(excel) && !group.Proof(excel) && !hp.Proof(deck),
            "Office requires a single sheet queue");
        var sheetPreset=deckBook.SaveJob("Элитный",[1],"Excel",new(){["Листы книги"]="2",["Разбиение"]="Лист на странице"});
        test(!sheetPreset.Job("Элитный","Excel")!.ContainsKey("Листы книги"),"do not retain worksheet numbers between books");
        var tripleDeck=Make(route,deck,new(){["Слайдов на стороне"]="3",["Слайды"]="3,1-2"});
        var nup=OfficeProof.Options(tripleDeck);
        test(nup[Imposition.Layout]==Imposition.Nup && Imposition.PerSide(nup["Страниц на стороне"])==3 &&
             !tripleDeck.Settings.ContainsKey(Imposition.Layout),"three slides per side, original draft preserved");
        var notes=Make(route,deck,new(){["Материал"]="Страницы заметок"});
        test(!notes.Settings.ContainsKey("Слайдов на стороне") && OfficeProof.Options(notes)[Imposition.Layout]==Imposition.One,
            "speaker notes are single pages");
        Reject(()=>OfficeProof.Options(tripleDeck with {Settings=new(){["Слайдов на стороне"]="5"}}),"unsupported PowerPoint grid");
        Reject(()=>OfficeProof.Options(tripleDeck with {Format="Excel",Settings=new(){["Разбиение"]="invalid"}}),"invalid worksheet scaling");
        Reject(()=>Make(deckRoute,pdf,new(){[hq]="Включить"}),"PowerPoint quality stays out of PDF");
        var virtualQueue=queue with {Name=PresentationPdf.Printer,Driver="Microsoft Print To PDF",Port="PORTPROMPT:"};
        test(PresentationPdf.Supports(virtualQueue) && !PresentationPdf.Supports(virtualQueue with {Port="USB001"}) &&
            !PresentationPdf.Supports(virtualQueue with {Driver="Kyocera KX"}) && !PresentationPdf.Supports(queue),"PDF printer identity");
        test(!OfficeProof.Available("PowerPoint",virtualQueue,false),"keep the separate virtual printer route");
        var slides=new PrintDraft(virtualQueue.Name,"PowerPoint","sheet",null,1,[Path.GetFullPath("test.pptx")],
            new(){["Слайды"]="2–4",[PresentationPdf.Quality]="Включить"});
        test(PresentationPdf.Validate(slides)==(2,4),"PPT to PDF range");
        Reject(()=>PresentationPdf.Validate(slides with {Device=queue.Name}),"PPT to PDF rejects hardware");
        Reject(()=>PresentationPdf.Validate(slides with {Copies=2}),"PPT to PDF rejects duplicate output");
        Reject(()=>PresentationPdf.Validate(slides with {Settings=new(){["Слайды"]="1,3"}}),"PPT to PDF rejects discontinuous selection");
        Reject(()=>Make(route,DocumentType.Packed,new()),"roll only on a plotter");
        Reject(()=>Make(group,DocumentType.Packed,new()),"roll requires one queue");
        var packed=Make(hp,DocumentType.Packed,new());
        test(packed.Validate()==DocumentType.Packed && hp.Proof(DocumentType.Packed) &&
            RollOptions.Read(packed.Settings)==new RollOptions(1050,2000,0,true) &&
            !packed.Settings.ContainsKey("Масштаб"),"roll automation 1:1");
        foreach(var f in DocumentType.All.Where(f=>f!=DocumentType.Packed))
        {
            var item=Make(route,f,new());
            var saved=JsonSerializer.Deserialize<PrintDraft>(JsonSerializer.Serialize(item,Program.Json),Program.Json)!;
            test(saved.Validate()==f && saved.Profile?.Name=="Элитный" && saved.Settings["Яркость"]=="0" &&
                saved.Settings["Лоток"]==(route.Proof(f)?"По профилю":"Автоподача") &&
                !saved.Settings.ContainsKey("Файл ICC"),"automation defaults "+f.Name);
        }
        var draft=Make(route,pdf,new(){["Страницы"]="3, 1–2",["Стороны"]="Дуплекс · длинный край"});
        test(DraftCatalog.Estimate(pdf,false,draft.Settings,draft.Files,2)==4,"automation odd duplex sets");
        test(Make(canon,img,new(){["Носитель"]="CD/DVD"}).Media=="disc","automation Canon disc");
        test(!Make(canon,pdf,new(){["Носитель"]="CD/DVD"}).Settings.ContainsKey("Масштаб"),"disc hides paper fields");
        test(group.Layout(DocumentType.Types[0])&&!group.Proof(pdf)&&group.Widths.Length==3,"plotter group routes");
        test(Make(group,img,new(){["Деление"]="Полосами"}).Settings["Нахлёст, мм"]=="0","roll defaults");
        test(Make(route,img,new(){["Размер оригинала"]="Задать DPI"}).Settings["DPI"]=="300","custom DPI");
        test(route.Profile("")==null,"explicit driver default");
        var pref=new DriverBook(new()).SaveJob("Элитный",[1],"PDF",new(){["Масштаб"]="100%",["Страницы"]="2"});
        var named=route with {Book=pref};
        test(Make(named,pdf,new()).Settings["Масштаб"]=="100%" && Make(named,pdf,new()).Settings["Страницы"]=="","preset application settings");
        test(Make(named,pdf,new(){["Масштаб"]="Вписать"}).Settings["Масштаб"]=="Вписать","explicit scale wins");
        var book=Make(route,pdf,new(){[Imposition.Layout]=Imposition.Book,["Страницы"]="1-9"});
        test(book.Settings["Ориентация"]=="Альбомная" && book.Settings["Стороны"]=="Дуплекс · короткий край" &&
            DraftCatalog.Estimate(pdf,false,book.Settings,book.Files,2)==6,"booklet estimate");
        Reject(()=>Make(route,pdf,new(){[Imposition.Layout]=Imposition.Repeat}),"image only mode");
        Reject(()=>Make(route,pdf,new(){[Imposition.Percent]="17.2"}),"hidden percentage");
        Reject(()=>route.Profile("unknown"),"unknown profile");
        Reject(()=>Make(route,pdf,new(){["Слайды"]="1"}),"foreign field");
        Reject(()=>Make(route,img,new(){["DPI"]="80"}),"hidden field");
        Reject(()=>Make(route,pdf,new(){["Формат бумаги"]="A0"}),"missing form");
        Reject(()=>Make(route,pdf,new(){["Носитель"]="CD/DVD"}),"disc on office printer");
        Reject(()=>JournalReport.Run(["stats","2026-12-22","2026-12-21"]),"dates in order");
        Reject(()=>Automation.Resolve("KX",new("L","R",[],new()),[queue with {Status="Offline"}]),"offline device");
        test(Automation.Resolve("auto",new("L","R",[],new()),[]).Target=="auto","automatic route");
        var roll=new Usage(900,2,4300,null,"test");
        var entry=new LogEntry(new(2026,12,22,23,59,59),"Test",[roll],new([]),2,false);
        var stats=JsonSerializer.SerializeToElement(JournalReport.Totals(Materials.Period([entry,entry with {Actual=true}],entry.Date,entry.Date,false)),Program.Json);
        test(stats.GetProperty("count").GetInt32()==1 && stats.GetProperty("widths")[0].GetProperty("meanMetres").GetDecimal()==2.2m,"journal split and rounded mean");
    }
}
