namespace Audion.Print;

internal sealed record MapReceipt(string Id,DateTime At,string Path,string Hash,int Report,int Copy,
    int Part,int Count,string Queue,string Title,Box Region,string Status,int? WindowsJob,bool Interactive,
    decimal Width,decimal Height,decimal[] Margins,string? Error=null,MapHistoryCut? SavedCut=null,string? RepeatOf=null)
{
    internal static MapReceipt Start(string id,StripProof proof,bool interactive)
    {
        var job=proof.Job;
        return new(id,DateTime.Now,job.Source.File,job.Source.Sha256,job.Source.Layout,
            job.Copy,job.Part,job.Count,job.Queue,job.Title,job.Region,"Начата передача",null,interactive,
            proof.PageWidth,proof.PageHeight,proof.Margins,SavedCut:MapHistoryCut.Capture(proof),RepeatOf:job.RepeatOf);
    }
}

internal static partial class MapRun
{
    internal static string Receipts=>Path.Combine(Root,"receipts");
    static async Task<int?> Track(string queue,string token,CancellationToken done)
    {
        int remaining=6;
        while(remaining>0)
        {
            var q=(await QueueInfo.Read()).Single(x=>x.Name==queue);
            var matching=q.Jobs.Where(j=>j.Title?.Contains(token,StringComparison.Ordinal)==true).ToArray();
            if(matching.Length>0)return matching.Length==1?matching[0].Id:null;
            if(done.IsCancellationRequested)remaining--;
            await Task.Delay(450);
        }
        return null;
    }

    internal static string? StockIssue(MapStrip job,HpMedia[] live)
    {
        int nominal=Roll.Physical(job.Cut.Roll);
        var candidates=live.Where(r=>Math.Abs(r.WidthMm-nominal)<25 &&
            (job.Cut.SlotNumber==null || job.Cut.SlotNumber==r.Slot)).ToArray();
        if(!candidates.Any())return $"Нет рулона {nominal} мм в выбранной подаче.";
        candidates=candidates.Where(r=>Roll.DriverName(r.Paper)==Roll.DriverName(job.Paper)).ToArray();
        if(candidates.Length==0)return $"Проверь бумагу в гнезде. По плану нужна «{job.Paper}».";
        var required=job.Across+2*job.Edge;
        candidates=candidates.Where(r=>r.WidthMm>=FormSize(job).Width).ToArray();
        if(!candidates.Any(r=>r.MaxMm>=required))
            return $"Проверь новый замер. Требуется {required:0.###} мм с резервами.";
        var length=FormSize(job).Length;
        if(!candidates.Any(r=>r.MaxMm>=required && r.Metres*1000>=length))
            return $"Для полосы нужно {length} мм с полями подачи. Проверь остаток.";
        return null;
    }

    // Only the modal GUI confirmation can release a checked set. There is no CLI submit verb.
    internal static async Task SendConfirmed(Guid batch,StripProof[] proofs,bool interactive,
        HashSet<int> claimed,CancellationToken stop,IProgress<string> progress)
    {
        if(proofs.Any(x=>x.Job.RepeatOf!=null) && (proofs.Length!=1 || proofs[0].Job.Number!=1))
            throw new IOException("Для допечатки допускается одна полоса в одном экземпляре.");
        if(batch==Guid.Empty || proofs.Length==0 || proofs.Any(x=>x.Session.Returned || x.StockWarning!=null || x.Job.NeedsDialog && !interactive))
            throw new IOException("Для выбранных параметров нужен диалог печати MapInfo.");
        Directory.CreateDirectory(Receipts);
        using var gate=new FileStream(Path.Combine(Root,"dispatch.lock"),FileMode.OpenOrCreate,FileAccess.Write,FileShare.None);
        foreach(var proof in proofs)
        {
            stop.ThrowIfCancellationRequested();
            var job=proof.Job;
            if(claimed.Contains(job.Number))throw new IOException("Полоса уже передавалась. Сначала проверь очередь.");
            string id=$"{batch:N}-{job.Number}";
            string path=Path.Combine(Receipts,id+".json");
            string token=$"APT-{batch.ToString("N")[..10]}-{job.Number}";
            var row=MapReceipt.Start(id,proof,interactive);
            progress.Report($"Подготовка · {job.Title} · {job.Queue}");
            async Task<QueueInfo> Current()
            {
                var q=(await QueueInfo.Read()).Single(x=>x.Name==job.Queue);
                if(!q.Active || q.Unavailable || q.Status!="Normal")throw new IOException($"Проверь {q.Name} · {q.Status}");
                if(StockIssue(job,await HpMedia.Read(q)) is {} issue)throw new IOException(q.Name+" · "+issue);
                return q;
            }
            var queue=await Current();
            using var tracking=new CancellationTokenSource(TimeSpan.FromMinutes(30));
            Task<int?>? watch=null;
            async Task Reserve()
            {
                var current=await Current();
                if(current.Driver!=queue.Driver || current.Port!=queue.Port || current.Version!=queue.Version)
                    throw new IOException("Очередь или драйвер изменились.");
                stop.ThrowIfCancellationRequested();
                ControlA1.Claim(path+".once",id);
                claimed.Add(job.Number);
                Materials.Save(path,row,true);
                progress.Report($"{job.Queue} · {job.Title}"+(interactive?" · Проверь параметры в MapInfo.":""));
                watch=Track(queue.Name,token,tracking.Token);
            }
            try
            {
                var sent=await Process(job,queue,stop,proof,Reserve,interactive,token);
                if(!sent.Session.Returned)throw new IOException("Нет ответа от MapInfo.");
                tracking.Cancel();
                int? spool=await watch!;
                row=row with {WindowsJob=spool,Status=spool.HasValue?"Принято Windows":"Ответ MapInfo без подтверждения Windows"};
                Materials.Save(path,row,true);
                if(!spool.HasValue)throw new IOException("Передача не подтверждена. Проверь очередь и бумагу.");
                progress.Report($"{job.Title} · {job.Queue} · Windows № {spool}");
            }
            catch(Exception ex) when(claimed.Contains(job.Number))
            {
                tracking.Cancel();
                Materials.Save(path,row with {Status="Статус неизвестен",Error=ex.Message},true);
                throw new IOException($"Остановка на полосе № {job.Number}. {ex.Message} Автоповтор отключён.",ex);
            }
        }
    }
    internal static IEnumerable<JournalReport.Submission> History(string? directory=null)
    {
        directory??=Receipts;
        if(!Directory.Exists(directory))yield break;
        foreach(string file in Directory.EnumerateFiles(directory,"*.json"))
        {
            if(Materials.Read<MapReceipt?>(file,null) is not {} r)continue;
            yield return new(r.Id,r.At,r.Status,r.WindowsJob is int n?[n]:[],null,r.Queue,"MapInfo",1,1,null,
                [new(r.Path,null,1,$"Отчёт {r.Report} · экземпляр {r.Copy} · полоса {r.Part} из {r.Count}")],
                Pages:1,Sheets:1,SentSides:r.WindowsJob.HasValue?1:null,Description:r.Title)
                {MapJob=r,RepeatOf=r.RepeatOf,CanRepeatStrip=r.SavedCut!=null && r.WindowsJob is >0};
        }
    }
}
