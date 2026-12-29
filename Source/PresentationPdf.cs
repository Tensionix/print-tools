using System.Diagnostics;
using System.Text;
namespace Audion.Print;

// This route always uses a verified local virtual printer. It cannot submit
// a physical print job, change Windows defaults or modify the source file.
internal static class PresentationPdf
{
    internal const string Printer="Microsoft Print to PDF";
    internal const string Quality="Высокое качество макета";
    internal static bool Supports(QueueInfo? q)=>q is {Active:true,Name:Printer} &&
        string.Equals(q.Driver,Printer,StringComparison.OrdinalIgnoreCase) && q.Port=="PORTPROMPT:";
    internal static (int First,int Last) Validate(PrintDraft job)
    {
        job.Validate();
        if(job.Format!="PowerPoint" || job.Device!=Printer || job.Media!="sheet" || job.Copies!=1)
            throw new ArgumentException("Выбери PowerPoint, Microsoft Print to PDF и один экземпляр.");
        foreach(var (key,value) in job.Settings)
        {
            bool allowed=key switch
            {
                Quality=>value is "Включить" or "Выключить" or "Как в презентации",
                "Слайды"=>true,
                "Скрытые слайды"=>value is "Пропустить" or "Включить",
                "Слайдов на стороне"=>value=="1",
                "Масштаб"=>value=="Вписать",
                "Ориентация"=>value=="Авто",
                "Лоток"=>value=="Автоподача",
                "Формат бумаги" or "Тип бумаги" or "Режим цвета"=>value=="По профилю",
                "Цветовой профиль"=>value=="Драйвер",
                "Яркость"=>value=="0",
                _=>false
            };
            if(!allowed)throw new ArgumentException($"Параметр «{key}» недоступен при выводе презентации в PDF.");
        }
        string range=job.Settings.GetValueOrDefault("Слайды","");
        if(DocumentType.RangeCount(range)==null)return (1,0);
        if(range.Contains(','))throw new ArgumentException("Для PDF укажи один диапазон слайдов, например 2–5.");
        var ends=range.Replace('–','-').Split('-');
        return (int.Parse(ends[0]),int.Parse(ends[^1]));
    }

    internal static async Task<string[]> Export(PrintDraft job,string folder)
    {
        var (first,last)=Validate(job);
        var q=(await QueueInfo.Read()).SingleOrDefault(Supports)
            ??throw new IOException("Нужен локальный Microsoft Print to PDF с портом PORTPROMPT:.");
        if(job.Profile is {} profile && (profile.Driver!=q.Driver || profile.Version!=q.Version ||
            profile.Port!=q.Port || !new DriverProfiles(q).Read().Presets.ContainsKey(profile.Name)))
            throw new IOException("Профиль недоступен. Проверь драйвер и пресет.");
        var dir=Path.GetFullPath(folder);
        if(!Directory.Exists(dir))throw new DirectoryNotFoundException("Выбери существующую выходную папку.");
        var targets=job.Files.Select(f=>Path.Combine(dir,Path.GetFileNameWithoutExtension(f)+".pdf")).ToArray();
        if(targets.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=targets.Length)
            throw new IOException("У презентаций совпадают имена. Раздели их по папкам вывода.");
        foreach(string path in targets)
            if(File.Exists(path) || Directory.Exists(path))throw new IOException($"Уже существует {path}. Выбери другую папку.");
        foreach(string file in job.Files)
            if(!File.Exists(file))throw new FileNotFoundException($"Не найдена презентация {file}.");
        using var stream=typeof(PresentationPdf).Assembly.GetManifestResourceStream("PresentationPdf.ps1")!;
        using var reader=new StreamReader(stream);
        string script=Convert.ToBase64String(Encoding.Unicode.GetBytes(await reader.ReadToEndAsync()));
        for(int i=0;i<targets.Length;i++)
        {
            string partial=Path.Combine(dir,$".audion-{Guid.NewGuid():N}.part.pdf");
            try
            {
                var psi=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe"))
                {
                    CreateNoWindow=true,UseShellExecute=false,RedirectStandardError=true,RedirectStandardOutput=true,
                    StandardErrorEncoding=Encoding.UTF8,StandardOutputEncoding=Encoding.UTF8
                };
                foreach(string arg in new[]{"-NoProfile","-NonInteractive","-STA","-EncodedCommand",script})
                    psi.ArgumentList.Add(arg);
                psi.Environment["AUDION_PPT_SOURCE"]=job.Files[i];
                psi.Environment["AUDION_PPT_PDF"]=partial;
                psi.Environment["AUDION_PPT_FIRST"]=first.ToString();
                psi.Environment["AUDION_PPT_LAST"]=last.ToString();
                psi.Environment["AUDION_PPT_HIDDEN"]=job.Settings.GetValueOrDefault("Скрытые слайды")=="Включить"?"1":"0";
                psi.Environment["AUDION_PPT_HQ"]=job.Settings.GetValueOrDefault(Quality) switch{
                    "Включить"=>"-1","Выключить"=>"0",_=>"keep"};
                using var process=Process.Start(psi)??throw new IOException("Не удалось запустить обработку PowerPoint.");
                var stdout=process.StandardOutput.ReadToEndAsync();
                var stderr=process.StandardError.ReadToEndAsync();
                using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(10));
                try
                {
                    await process.WaitForExitAsync(timeout.Token);
                    var answer=await stdout;
                    var error=await stderr;
                    if(process.ExitCode!=0 || !int.TryParse(answer,out int pages) || pages<1)
                        throw new IOException(string.IsNullOrWhiteSpace(error)?"PowerPoint не подтвердил вывод PDF.":error.Trim());
                    await WaitForFile(partial,pages,timeout.Token);
                }
                catch(OperationCanceledException)
                {
                    if(!process.HasExited)process.Kill(); // Our helper only, never the user's PowerPoint.
                    throw new IOException("Время ожидания PDF истекло. Проверь очередь Microsoft Print to PDF.");
                }
                File.Move(partial,targets[i],false);
            }
            catch(Exception e)
            {
                throw new IOException($"{Path.GetFileName(job.Files[i])} · {e.Message} Готово файлов — {i} из {targets.Length}.",e);
            }
        }
        return targets;
    }

    static async Task WaitForFile(string path,int expected,CancellationToken stop)
    {
        long previous=-1;
        while(true)
        {
            await Task.Delay(400,stop);
            long size;
            try
            {
                using var file=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.None);
                size=file.Length;
            }
            catch(IOException e) when(e is FileNotFoundException || (e.HResult & 0xffff) is 32 or 33){continue;}
            if(size>0 && size==previous)break;
            previous=size;
        }
        await Task.Run(()=>DocumentEngine.CheckPdf(path,expected),stop);
    }
}
