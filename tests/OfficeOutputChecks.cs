using System.Runtime.InteropServices;
using System.Text.Json;
namespace Audion.Print;

// Integration test: use the production dispatcher but supply only an in-memory
// GDI bitmap and an in-memory receipt. There is no Windows print job here.
internal sealed partial class DocumentEngine
{
    sealed class MemoryPage : IDocumentOutput
    {
        [DllImport("gdi32")] static extern nint CreateCompatibleDC(nint dc);
        [DllImport("gdi32")] static extern bool DeleteDC(nint dc);
        [DllImport("gdi32")] static extern nint CreateDIBSection(nint dc,int[] info,int use,out nint pixels,nint file,int offset);
        [DllImport("gdi32")] static extern bool DeleteObject(nint handle);
        [DllImport("gdi32")] static extern nint SelectObject(nint dc,nint handle);
        [DllImport("gdi32")] static extern bool GdiFlush();
        readonly nint dc,bitmap,previous;
        readonly List<string> names;
        public PaperArea Paper {get;}
        public int Rendered {get;private set;}
        public bool Finished {get;private set;}
        public MemoryPage(PaperArea paper,List<string> names)
        {
            Paper=paper;
            this.names=names;
            if((long)paper.Width*paper.Height>50000000)throw new IOException("Тест в памяти рассчитан на A4/A3 при 600 DPI.");
            dc=CreateCompatibleDC(0);
            if(dc==0)throw new IOException("Нет контекста GDI в памяти.");
            bitmap=CreateDIBSection(dc,[40,paper.Width,-paper.Height,0x00200001,0,0,0,0,0,0],0,out _,0,0);
            if(bitmap!=0)previous=SelectObject(dc,bitmap);
            if(previous==0){Dispose();throw new IOException("Нет места для тестового листа.");}
        }
        public int Begin(string title){names.Add(title);return names.Count;}
        public void Page(Action<nint> render,CancellationToken stop)
        {
            stop.ThrowIfCancellationRequested();
            render(dc);
            if(!GdiFlush())throw new IOException("Ошибка отрисовки тестового листа.");
            Rendered++;
        }
        public void Finish()=>Finished=true;
        public void Dispose()
        {
            if(previous!=0)SelectObject(dc,previous);
            if(bitmap!=0)DeleteObject(bitmap);
            DeleteDC(dc);
        }
    }

    internal static async Task<object> CheckOfficeOutput(string path,int? side=null)
    {
        var draft=Materials.Read<PrintDraft?>(path,null)??throw new IOException("Нет черновика.");
        if(!OfficeProof.IsOffice(draft.Format))throw new ArgumentException("Тест предназначен для Office.");
        if(side.HasValue)draft=draft with {Copies=1};
        var q=(await QueueInfo.Read()).Single(x=>x.Name==draft.Device && x.Active);
        using var proof=Prepare(draft,q,default,onlySide:side);
        var names=new List<string>();
        var outputs=new List<MemoryPage>();
        var states=new List<string>();
        JsonElement receipt=default;
        void Save(object entry)
        {
            receipt=JsonSerializer.SerializeToElement(entry,Program.Json);
            states.Add(receipt.GetProperty("state").GetString()!);
        }
        IDocumentOutput Open(int f)
        {
            var page=new MemoryPage(proof.AreaFor(f),names);
            outputs.Add(page);
            return page;
        }
        if(proof.ColourSummary!=null && proof.CompareColour(0,default).Take(2).Any(x=>x.Image==null))
            throw new IOException("Не удалось сравнить цвет Office.");
        var ids=await proof.Dispatch(default,new Progress<string>(),Open,Save);
        var log=JournalReport.Document("test",receipt);
        bool doubleBlocked=false;
        try {await proof.Dispatch(default,new Progress<string>(),Open,Save);}
        catch(InvalidOperationException){doubleBlocked=true;}
        long rendered=outputs.Sum(x=>(long)x.Rendered);
        var actual=log.Sources.Select(s=>s.Path);
        if(!doubleBlocked || ids.Length!=proof.Jobs || outputs.Count!=ids.Length || outputs.Any(x=>!x.Finished) ||
           rendered!=receipt.GetProperty("plannedSides").GetInt64() ||
           receipt.GetProperty("sources").EnumerateArray().Any(x=>x.GetProperty("sourceHash").GetString()?.Length!=64) ||
           !actual.SequenceEqual(draft.Files) || log.Replay?.Format!=draft.Format || log.OnlySide!=side ||
           !log.Geometry.SequenceEqual(proof.Geometry()) || log.Active!=null || log.Jobs.Length!=ids.Length ||
           states.Count!=1+2*ids.Length || states[^1]!="Передано в Windows" ||
           names.Any(name=>!draft.Files.Any(file=>Path.GetFileName(file)==name)) || rendered!=log.SentSides)
            throw new IOException("Ошибка контрольного вывода Office в память.");
        return new {submitted=false,output="memory",doubleBlocked,names,rendered,proof.Pages,proof.Sheets,
            proof.DeviceSummary,log.Sources,log.OnlySide};
    }
}
