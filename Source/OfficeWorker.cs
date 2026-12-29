using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace Audion.Print;

// No PrintOut, ActivePrinter, printer preferences or spooler calls in this process.
internal static class OfficeWorker
{
    internal static OfficeInfo[] Run()
    {
        if(!OperatingSystem.IsWindows())throw new PlatformNotSupportedException("Для Office нужна Windows.");
        string root=Environment.GetEnvironmentVariable("AUDION_OFFICE_BATCH")??throw new IOException("Нет пакета Office.");
        if(!Path.GetFileName(root).StartsWith("Audion-Office-") || Path.GetDirectoryName(root)!=Path.TrimEndingDirectorySeparator(Path.GetTempPath()))
            throw new IOException("Неверная рабочая папка Office.");
        Console.InputEncoding=Encoding.UTF8;
        var batch=JsonSerializer.Deserialize<OfficeInput>(Console.In.ReadToEnd(),Program.Json)!;
        var (prog,exe)=batch.Format switch {
            "Word"=>("Word.Application","WINWORD"),
            "Excel"=>("Excel.Application","EXCEL"),
            "PowerPoint"=>("PowerPoint.Application","POWERPNT"),
            _=>throw new ArgumentException("Неверный формат Office.")
        };
        var type=Type.GetTypeFromProgID(prog)??throw new IOException($"Для проверки установи {batch.Format}.");
        var fmt=DocumentType.All.Single(f=>f.Name==batch.Format);
        var results=new List<OfficeInfo>();
        // PowerPoint may return an existing application. Do not close it or change its active printer.
        bool owned=Process.GetProcessesByName(exe).Length==0;
        dynamic app=Activator.CreateInstance(type)!;
        int? security=null;
        try
        {
            security=(int)app.AutomationSecurity;
            app.AutomationSecurity=3;
            if((int)app.AutomationSecurity!=3)throw new IOException("Office не подтвердил отключение макросов.");
            if(batch.Format=="Word")app.DisplayAlerts=0;
            if(batch.Format=="Excel"){app.DisplayAlerts=false;app.EnableEvents=false;}
            for(int i=0;i<batch.Names.Length;i++)
            {
                if(File.Exists(Path.Combine(root,"stop")))break;
                string name=batch.Names[i];
                if(name!=Path.GetFileName(name) || !fmt.Accepts(name))throw new IOException("Неверное имя файла Office.");
                string folder=Path.Combine(root,i.ToString());
                string source=Path.Combine(folder,name),target=Path.Combine(folder,"result.pdf");
                if(File.Exists(target))throw new IOException("PDF уже существует.");
                try
                {
                    OfficeInfo info=batch.Format switch {
                        "Word"=>Word(app,source,target,batch),
                        "Excel"=>Excel(app,source,target,batch.Settings),
                        _=>Slides(app,source,target,batch.Settings)
                    };
                    if(!File.Exists(target) || new FileInfo(target).Length==0)throw new IOException("Office не создал PDF.");
                    results.Add(info);
                }
                catch(Exception ex){throw new IOException($"{name} · {ex.Message}",ex);}
            }
        }
        finally
        {
            // Release temporary COM objects such as PageSetup and Names before asking Excel to exit.
            // Collection is confined to the dedicated worker, never the interactive application.
            try
            {
                if(security.HasValue)app.AutomationSecurity=security.Value;
            }
            finally
            {
                try
                {
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    if(batch.Format=="Word" && app.Documents.Count==0 ||
                       batch.Format=="Excel" && !app.UserControl && app.Workbooks.Count==0 ||
                       batch.Format=="PowerPoint" && owned && app.Presentations.Count==0)app.Quit();
                }
                finally
                {
                    Marshal.FinalReleaseComObject((object)app);
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                }
            }
        }
        return results.ToArray();
    }

    static OfficeInfo Word(dynamic app,string source,string target,OfficeInput job)
    {
        dynamic doc=app.Documents.Open(FileName:source,ConfirmConversions:false,ReadOnly:true,AddToRecentFiles:false,
            PasswordDocument:"",WritePasswordDocument:"",Visible:false,NoEncodingDialog:true);
        try
        {
            bool markup=job.Settings.GetValueOrDefault("Содержимое")=="Документ с исправлениями";
            bool unified=job.Settings.GetValueOrDefault("Разделы")=="Единый формат бумаги";
            int sections=doc.Sections.Count;
            if(unified)
            {
                for(int n=1;n<=sections;n++)
                {
                    dynamic page=doc.Sections[n].PageSetup;
                    page.Orientation=job.WidthPt>job.HeightPt?1:0;
                    page.PageWidth=(float)job.WidthPt;
                    page.PageHeight=(float)job.HeightPt;
                    if(Math.Abs((double)page.PageWidth-job.WidthPt)>1 || Math.Abs((double)page.PageHeight-job.HeightPt)>1)
                        throw new IOException($"Word изменил размер бумаги в разделе {n}.");
                }
            }
            doc.Repaginate();
            doc.ExportAsFixedFormat(OutputFileName:target,ExportFormat:17,OpenAfterExport:false,
                OptimizeFor:0,Range:0,Item:markup?7:0,IncludeDocProps:false);
            return new($"Разделов Word — {sections} · "+(unified?"единый формат":"исходные форматы")+
                (markup?" · с исправлениями":" · без разметки"));
        }
        finally { doc.Close(0); }
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    static OfficeInfo Excel(dynamic app,string source,string target,Dictionary<string,string> settings)
    {
        dynamic book=app.Workbooks.Open(Filename:source,UpdateLinks:0,ReadOnly:true,Password:"",WriteResPassword:"",
            IgnoreReadOnlyRecommended:true,Notify:false,AddToMru:false);
        try
        {
            string range=settings.GetValueOrDefault("Листы книги","");
            bool all=string.IsNullOrWhiteSpace(range);
            int count=book.Sheets.Count;
            int[] selected;
            try {selected=DocumentEngine.Range(range,count);}
            catch(InvalidDataException){throw new IOException($"Проверь номера вкладок. В книге листов — {count}.");}
            if(!selected.SequenceEqual(selected.Order()))throw new IOException("Укажи номера листов по порядку вкладок книги.");
            var names=new List<string>();
            bool used=settings.GetValueOrDefault("Область")=="Используемые ячейки";
            string fit=settings.GetValueOrDefault("Разбиение","Как в книге");
            for(int i=1;i<=count;i++)
            {
                dynamic sheet=book.Sheets[i];
                if(!selected.Contains(i))continue;
                if((int)sheet.Visible!=-1)
                {
                    if(!all)throw new IOException($"Лист {i} скрыт. Выбери видимые листы.");
                    continue;
                }
                if((int)sheet.Type!=-4167)throw new IOException($"Вкладка {i} не является рабочим листом.");
                dynamic setup=sheet.PageSetup;
                if(used)setup.PrintArea=sheet.UsedRange.Address;
                else if(string.IsNullOrEmpty((string?)setup.PrintArea))
                {
                    // Excel may expose the invariant Print_Area name but leave the localized PageSetup empty.
                    for(int n=1;n<=sheet.Names.Count;n++)
                    {
                        dynamic defined=sheet.Names.Item(n);
                        if(!((string)defined.Name).EndsWith("!Print_Area",StringComparison.OrdinalIgnoreCase))continue;
                        dynamic cells=defined.RefersToRange;
                        if((string)cells.Parent.Name!=(string)sheet.Name)
                            throw new IOException($"Область печати вкладки {i} ссылается на другой лист.");
                        setup.PrintArea=cells.Address;
                        if(string.IsNullOrEmpty((string?)setup.PrintArea))throw new IOException($"Не подтверждена область печати вкладки {i}.");
                        break;
                    }
                }
                if(fit!="Как в книге")
                {
                    setup.Zoom=false;
                    setup.FitToPagesWide=1;
                    setup.FitToPagesTall=fit=="Лист на странице"?(object)1:false;
                }
                string area=setup.PrintArea;
                names.Add($"{i}. {sheet.Name}"+(string.IsNullOrEmpty(area)?"":" "+area));
            }
            if(names.Count==0)throw new IOException("Нет видимых листов для экспорта.");
            for(int i=1;i<=count;i++)
                if(!selected.Contains(i) && (int)book.Sheets[i].Visible==-1)book.Sheets[i].Visible=0;
            book.ExportAsFixedFormat(0,target,0,false,false,OpenAfterPublish:false);
            return new("Excel · "+string.Join(" · ",names)+" · "+fit);
        }
        finally { book.Close(false);Marshal.FinalReleaseComObject((object)book); }
    }

    static OfficeInfo Slides(dynamic app,string source,string target,Dictionary<string,string> settings)
    {
        dynamic deck=app.Presentations.Open(source,-1,-1,0);
        try
        {
            int count=deck.Slides.Count;
            bool hidden=settings.GetValueOrDefault("Скрытые слайды")=="Включить";
            int[] selected;
            try {selected=DocumentEngine.Range(settings.GetValueOrDefault("Слайды",""),count);}
            catch(InvalidDataException){throw new IOException($"Проверь номера слайдов. В презентации слайдов — {count}.");}
            var order=selected.Where(n=>hidden || (int)deck.Slides[n].SlideShowTransition.Hidden==0).ToArray();
            if(order.Length==0)throw new IOException("В диапазоне нет видимых слайдов.");
            dynamic options=deck.PrintOptions;
            string quality=settings.GetValueOrDefault(PresentationPdf.Quality,"Как в презентации");
            if(quality!="Как в презентации")options.HighQuality=quality=="Включить"?-1:0;
            bool high=(int)options.HighQuality!=0;
            if(quality!="Как в презентации" && high!=(quality=="Включить"))
                throw new IOException("PowerPoint не подтвердил качество макета.");
            // Preserve slide indices including hidden ones. The PDF reader selects only the requested pages.
            options.Ranges.ClearAll();
            dynamic range=options.Ranges.Add(1,count);
            string material=settings.GetValueOrDefault("Материал","Слайды");
            int frame=settings.GetValueOrDefault("Рамка слайда")=="Да"?-1:0;
            deck.ExportAsFixedFormat(target,2,high?2:1,frame,1,material=="Страницы заметок"?5:1,-1,range,1);
            return new($"{material} · {JournalReport.PageRange(order)} из {count} · "+(high?"высокое качество":"экранное качество"),order,count);
        }
        finally { deck.Saved=-1;deck.Close(); }
    }
}
