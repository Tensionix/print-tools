using System.Net;
using System.Text.RegularExpressions;
namespace Audion.Print;

internal record PrinterJob(string Id,string Document,string Status,int? Pages,int? Copies,string Date)
{
    internal static bool Finished(string status)=>status is "printed" or "completed" or "cancelled" or "canceled" or
        "deleted" or "aborted" or "finished" or "done" or "successfully printed" ||
        status.StartsWith("cancelled by ") || status.StartsWith("canceled by ") || status.StartsWith("printed with ");
    public string Label=>Status switch {
        "printing"=>"Печать","paused"=>"Пауза","pending"=>"Ожидание",
        "processing"=>"Обработка","receiving"=>"Приём","waiting to print"=>"Ожидает печати","on hold"=>"Приостановлено",
        "on hold for paper"=>"Ожидает бумагу","error"=>"Ошибка",_=>Status};
}
internal record DeviceQueue(string Name,DateTime At,string? State,long? Lifetime,string? Unit,PrinterJob[]? Jobs,string? Note)
{
    static readonly TimeSpan Limit=TimeSpan.FromSeconds(1);
    static readonly Regex Rows=new(@"<tr\b[^>]*>(.*?)</tr>",RegexOptions.Singleline|RegexOptions.IgnoreCase,Limit);
    static readonly Regex Cells=new(@"<td\b[^>]*>(.*?)</td>",RegexOptions.Singleline|RegexOptions.IgnoreCase,Limit);
    static readonly Regex Headers=new(@"<th\b[^>]*>(.*?)</th>",RegexOptions.Singleline|RegexOptions.IgnoreCase,Limit);
    static string Clean(string s)=>Regex.Replace(WebUtility.HtmlDecode(Regex.Replace(s,"<[^>]*>","",RegexOptions.None,Limit)),
        @"\s+"," ",RegexOptions.None,Limit).Trim();
    internal static PrinterJob[] ParseHP(string html)
    {
        var header=Headers.Matches(html).Select(m=>Clean(m.Groups[1].Value)).ToArray();
        if(!string.Join("|",header).Contains("File name|Status|Pages|Copies|Date",StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("HP не вернул таблицу заданий.");
        List<PrinterJob> jobs=[];
        int recognized=0;
        foreach(Match row in Rows.Matches(html))
        {
            var cells=Cells.Matches(row.Groups[1].Value);
            if(cells.Count!=8)continue;
            var input=cells[0].Value;
            if(!input.Contains("selectedJobId",StringComparison.OrdinalIgnoreCase))continue;
            var id=Regex.Match(input,@"\bvalue\s*=\s*[""'](\d+)[""']",RegexOptions.IgnoreCase,Limit).Groups[1].Value;
            string Cell(int i)=>Clean(cells[i].Groups[1].Value);
            int? Count(int i)=>int.TryParse(Cell(i),out int n)?n:null;
            string status=Cell(3).ToLowerInvariant();
            recognized++;
            // HP returns the current queue and completed work in one table.
            // Discard finished rows before extracting document names.
            if(PrinterJob.Finished(status))continue;
            if(status.Length==0)status="Нет данных";
            jobs.Add(new(id,Cell(2),status,Count(4),Count(5),Cell(6)));
        }
        if(recognized==0 && html.Contains("selectedJobId_pos",StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Не удалось разобрать строки HP.");
        return jobs.ToArray();
    }
    static (string?,long?,string?) Counters(IPAddress address)
    {
        if(!OperatingSystem.IsWindows())return default;
        var type=Type.GetTypeFromProgID("OlePrn.OleSNMP");
        if(type==null)return default;
        dynamic? agent=null;
        try
        {
            agent=Activator.CreateInstance(type)!;
            agent.Open(address.ToString(),"public",1,650);
            long? Read(string oid)
            {
                try{return long.TryParse(Convert.ToString((object)agent.Get(oid)),out long n)?n:null;}
                catch(Exception){return null;}
            }
            string? state=Read(".1.3.6.1.2.1.25.3.5.1.1.1") switch {
                3=>"Ожидание",4=>"Печатает",5=>"Прогрев",_=>null};
            string? unit=Read(".1.3.6.1.2.1.43.10.2.1.3.1.1") switch {7=>"оттисков",8=>"листов",_=>null};
            var value=unit==null?null:Read(".1.3.6.1.2.1.43.10.2.1.4.1.1");
            return (state,value,unit);
        }
        catch(Exception){return default;}
        finally
        {
            if(agent!=null)
            {
                try {agent.Close();}catch(Exception){}
                System.Runtime.InteropServices.Marshal.FinalReleaseComObject((object)agent);
            }
        }
    }
    static readonly HttpClient Client=new(new HttpClientHandler{UseProxy=false,UseCookies=false,AllowAutoRedirect=false})
        {Timeout=TimeSpan.FromSeconds(19),MaxResponseContentBufferSize=4*1024*1024};
    // Only registered local Windows queues, never an IP supplied by a draft or by the catalog.
    public static async Task<DeviceQueue> Read(QueueInfo q)
    {
        if(!q.Active || !IPAddress.TryParse(q.Ip,out var address) || address.AddressFamily!=System.Net.Sockets.AddressFamily.InterNetwork)
            return new(q.Name,DateTime.Now,null,null,null,null,"Нет доступного сетевого адреса устройства.");
        var (state,count,unit)=await Task.Run(()=>Counters(address));
        PrinterJob[]? jobs=null;
        string? note=null;
        if(q.Driver.Contains("DesignJet",StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                using var request=new HttpRequestMessage(HttpMethod.Get,$"http://{address}/hp/device/webAccess/index.htm?content=job_queue");
                request.Headers.AcceptLanguage.ParseAdd("en-US");
                request.Headers.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AudionPrintTools/0.10");
                using var response=await Client.SendAsync(request);
                response.EnsureSuccessStatusCode();
                jobs=ParseHP(await response.Content.ReadAsStringAsync());
            }
            catch(Exception ex){note=ex is InvalidDataException?ex.Message:"HP не ответил на запрос очереди.";}
        }
        else note="Нет данных о внутренних заданиях.";
        return new(q.Name,DateTime.Now,state,count,unit,jobs,note);
    }
    public static async Task<DeviceQueue[]> All(QueueInfo[] local)=>await Task.WhenAll(
        local.Where(PrinterPath.Physical).Where(q=>q.Active && q.Ip!=null)
            .DistinctBy(q=>q.Ip).Select(Read));
}
