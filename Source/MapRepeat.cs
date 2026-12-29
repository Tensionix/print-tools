namespace Audion.Print;

// Only the cut and the original source signature are retained, never WOR or table contents.
internal sealed record MapHistoryCut(Strip Cut,bool Rotated,decimal Edge,decimal Feed,decimal Overlap,
    string Paper,string? Quality,string SourceHash)
{
    internal static MapHistoryCut Capture(StripProof proof)
    {
        var j=proof.Job;
        return new(j.Cut,j.Rotated,j.Edge,j.Feed,j.Overlap,j.Paper,j.Quality,proof.SourceHash);
    }
}

internal static class MapRepeat
{
    // Number is local to this one-item batch. Copy and Part still identify the spoiled original.
    internal static MapStrip From(LogEntry entry,Selection selected,int index)
    {
        if(entry.Layout is not {} saved || !saved.Selected.Contains(selected))
            throw new IOException("Нет сохранённой раскладки.");
        var original=saved.Sheets.Single(s=>s.Id==selected.Id);
        var sheet=ReadSheet(original.File,original.Layout,original.Sha256);
        if(sheet.Bounds!=original.Bounds)throw new IOException("Границы исходного отчёта изменились.");
        var cut=selected.Layout.Parts[index];
        var stock=saved.Input.Active.SingleOrDefault(x=>x.Stock==cut.Stock)
            ??throw new IOException("В журнале нет исходного рулона.");
        var job=MapStrip.Create(saved.Input,sheet,selected,index,stock,1) with
            { RepeatOf=$"journal/{entry.Date.Ticks}/{sheet.Id}/{selected.Copy}/{index+1}" };
        return Validate(job);
    }

    static Sheet ReadSheet(string path,int layout,string hash)
    {
        if(!File.Exists(path))throw new IOException("Исходный WOR недоступен. Проверь путь к файлу.");
        return Workspace.Read(path).SingleOrDefault(s=>s.Layout==layout && s.Sha256==hash)
            ??throw new IOException("Исходный WOR изменился. Повтор полосы остановлен.");
    }

    internal static MapStrip From(MapReceipt row)
    {
        if(row.WindowsJob is not >0)throw new IOException("Нет подтверждения Windows. Сначала проверь очередь и отпечатки.");
        if(row.SavedCut is not {SourceHash.Length:64} data)
            throw new IOException("В старой записи нет параметров полосы. Открой сохранённую раскладку.");
        var sheet=ReadSheet(row.Path,row.Report,row.Hash);
        var job=new MapStrip(1,sheet,row.Copy,row.Part,row.Count,"",row.Region,data.Cut,data.Rotated,
            row.Queue,data.Edge,data.Feed,data.Paper)
            { RepeatOf=row.Id,ExpectedSource=data.SourceHash,Quality=data.Quality,Overlap=data.Overlap };
        return Validate(job);
    }

    static MapStrip Validate(MapStrip job)
    {
        var b=job.Source.Bounds;
        var across=job.Rotated?b.Height:b.Width;
        var cut=job.Cut;
        var part=RepairPart.From(job.Source,cut,job.Rotated,job.Part-1,job.Count,1,across);
        if(job.Queue is not ("HP 7100 L" or "HP 7100 R") || job.Copy<1 || job.Count>8 ||
           job.Region!=part.Region || job.Along!=(job.Rotated?b.Width:b.Height) ||
           (job.Part==1)!=(cut.Start==0) || (job.Part==job.Count)!=(cut.End==across) ||
           job.Overlap<0 || job.Count>1 && job.Overlap>=job.Across ||
           cut.SlotNumber is <1 or >3 || string.IsNullOrWhiteSpace(job.Paper))
            throw new IOException("Сохранённая полоса не совпадает с исходным отчётом.");
        MapRun.FormSize(job);
        return job with { Side=part.Title };
    }

    internal static object Inspect(string id,string? directory=null)
    {
        var row=MapRun.History(directory).SingleOrDefault(x=>x.Id==id)?.MapJob
            ??throw new IOException("Запись прямой отправки WOR не найдена.");
        var strip=From(row);
        var source=StripSource.Capture(strip,0,0);
        return new { calculationOnly=true,submitted=false,copies=1,strip,source.Tables };
    }
}
