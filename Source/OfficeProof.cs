using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Audion.Print;

// Keep Office outside the UI process and the PDFium lock. One STA session per batch.
internal sealed record OfficeInfo(string Detail,int[]? Slides=null,int? SlideCount=null);
internal sealed record OfficeInput(string Format,string[] Names,Dictionary<string,string> Settings,double WidthPt,double HeightPt);
internal sealed class OfficeProof : IDisposable
{
    readonly DirectoryInfo root=Directory.CreateTempSubdirectory("Audion-Office-");
    readonly List<string> hashes=[];
    internal string Hash(int index)=>hashes[index];
    internal static string Fingerprint(string path)
    {
        using var file=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        return Convert.ToHexString(SHA256.HashData(file));
    }
    internal static void VerifySource(string path,string fingerprint)
    {
        if(!File.Exists(path) || Fingerprint(path)!=fingerprint)
            throw new IOException($"Файл изменился или недоступен · {path}. Проверь тираж заново.");
    }
    internal void Verify(string[] files,CancellationToken stop)
    {
        if(files.Length!=Info.Length || files.Length!=hashes.Count)throw new IOException("Изменился состав задания Office.");
        for(int i=0;i<files.Length;i++)
        {
            stop.ThrowIfCancellationRequested();
            VerifySource(files[i],hashes[i]);
        }
    }
    public OfficeInfo[] Info {get;private set;}=[];
    public string Pdf(int index)=>Path.Combine(root.FullName,index.ToString(),"result.pdf");
    public static bool IsOffice(string format)=>format is "Word" or "Excel" or "PowerPoint";
    public static bool Available(string format,QueueInfo? queue,bool roll)=>IsOffice(format) && queue!=null && !roll &&
        !(format=="PowerPoint" && queue.Name==PresentationPdf.Printer);

    internal static Dictionary<string,string> Options(PrintDraft draft)
    {
        var settings=new Dictionary<string,string>(draft.Settings);
        void Validate(string key,params string[] choices)
        {
            if(settings.TryGetValue(key,out var value) && !choices.Contains(value))
                throw new ArgumentException($"Проверь поле «{key}».");
        }
        if(draft.Format=="Word")
        {
            Validate("Содержимое","Документ","Документ с исправлениями");
            Validate("Разделы","Сохранить форматы разделов","Единый формат бумаги");
        }
        if(draft.Format=="Excel")
        {
            Validate("Область","Области печати книги","Используемые ячейки");
            Validate("Разбиение","Как в книге","Все столбцы на странице","Лист на странице");
        }
        if(draft.Format=="PowerPoint")
        {
            Validate("Скрытые слайды","Пропустить","Включить");
            Validate("Материал","Слайды","Страницы заметок");
            Validate("Рамка слайда","Нет","Да");
            Validate(PresentationPdf.Quality,"Включить","Выключить","Как в презентации");
            Validate("Слайдов на стороне","1","2","3","4","6","9");
            string n=settings.GetValueOrDefault("Слайдов на стороне","1");
            if(settings.GetValueOrDefault("Материал")=="Страницы заметок" && n!="1")
                throw new ArgumentException("Для заметок выбери одну страницу на сторону.");
            settings[Imposition.Layout]=n=="1"?Imposition.One:Imposition.Nup;
            settings["Страниц на стороне"]=n;
        }
        return settings;
    }

    public void Prepare(PrintDraft job,PaperArea area,CancellationToken stop)
    {
        var names=new List<string>();
        foreach(string path in job.Files)
        {
            stop.ThrowIfCancellationRequested();
            string dir=root.CreateSubdirectory(names.Count.ToString()).FullName;
            string name=Path.GetFileName(path);
            string copy=Path.Combine(dir,name);
            File.Copy(path,copy);
            File.SetAttributes(copy,FileAttributes.Normal);
            hashes.Add(Fingerprint(copy));
            names.Add(name);
        }
        var input=new OfficeInput(job.Format,names.ToArray(),job.Settings,
            area.PhysicalX*72.0/area.DpiX,area.PhysicalY*72.0/area.DpiY);
        stop.ThrowIfCancellationRequested();
        var start=new ProcessStartInfo(Environment.ProcessPath!)
        {
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,StandardOutputEncoding=Encoding.UTF8,
            RedirectStandardInput=true,StandardInputEncoding=new UTF8Encoding(false)
        };
        if(Path.GetFileNameWithoutExtension(start.FileName).Equals("dotnet",StringComparison.OrdinalIgnoreCase))
            start.ArgumentList.Add(typeof(Program).Assembly.Location);
        start.ArgumentList.Add("--office-worker");
        start.Environment["AUDION_OFFICE_BATCH"]=root.FullName;
        using var worker=Process.Start(start)??throw new IOException("Не удалось начать проверку Office.");
        var output=worker.StandardOutput.ReadToEndAsync();
        worker.StandardInput.Write(JsonSerializer.Serialize(input,Program.Json));
        worker.StandardInput.Close();
        var timer=Stopwatch.StartNew();
        while(!worker.WaitForExit(200))
        {
            if(stop.IsCancellationRequested && !File.Exists(Path.Combine(root.FullName,"stop")))
                File.WriteAllText(Path.Combine(root.FullName,"stop"),"");
            if(timer.Elapsed>TimeSpan.FromMinutes(5+job.Files.Length*2))
            {
                worker.Kill();
                worker.WaitForExit();
                throw new IOException("Office не завершил проверку вовремя. Проверь открытые диалоги приложения.");
            }
        }
        stop.ThrowIfCancellationRequested();
        var result=output.GetAwaiter().GetResult();
        if(worker.ExitCode!=0)
        {
            if(string.IsNullOrWhiteSpace(result))throw new IOException("Процесс Office завершился без ответа.");
            using var error=JsonDocument.Parse(result);
            throw new IOException(error.RootElement.GetProperty("error").GetString());
        }
        Info=JsonSerializer.Deserialize<OfficeInfo[]>(result,Program.Json)??[];
        if(Info.Length!=job.Files.Length)throw new IOException("Office подготовил неполный комплект.");
    }
    public void Dispose()
    {
        for(int i=0;;i++)
        {
            try { root.Delete(true);return; }
            catch(DirectoryNotFoundException){return;}
            catch(Exception e) when(e is IOException or UnauthorizedAccessException)
            {
                if(i>=10)throw new IOException($"Закрой временные файлы Office в {root.FullName}.",e);
                Thread.Sleep(120);
            }
        }
    }
}
