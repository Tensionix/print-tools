using System.Net;
using System.Text.Json;
namespace Audion.Print;

internal record PrinterPath(string Name,string Driver,string Source,string? Port=null,string? Ip=null,
    string? Version=null,string? Status=null,int? Jobs=null,bool Installed=false,bool Current=true,bool Published=false)
{
    public static string? Address(string? host,string? port)
    {
        foreach(var input in new[]{host,port})
        {
            if(!IPAddress.TryParse(input,out var ip))continue;
            if(ip.IsIPv4MappedToIPv6)ip=ip.MapToIPv4();
            if(ip.AddressFamily==System.Net.Sockets.AddressFamily.InterNetwork && ip.GetAddressBytes()[0]>=224)continue;
            if(IPAddress.IsLoopback(ip)||ip.Equals(IPAddress.Any)||ip.Equals(IPAddress.IPv6Any)||
               ip.Equals(IPAddress.Broadcast)||ip.IsIPv6Multicast)continue;
            if(ip.AddressFamily==System.Net.Sockets.AddressFamily.InterNetwork && input!.Split('.').Length!=4)continue;
            return ip.ToString();
        }
        return null;
    }
    public static bool Physical(QueueInfo q)=>q.Ip!=null || q.Name.StartsWith(@"\\") ||
        q.Port?.StartsWith("USB",StringComparison.OrdinalIgnoreCase)==true ||
        q.Port?.StartsWith("WSD",StringComparison.OrdinalIgnoreCase)==true ||
        q.Port?.StartsWith("CNBJNP_",StringComparison.OrdinalIgnoreCase)==true;
    public static PrinterPath Local(QueueInfo q)=>new(q.Name,q.Driver,"Windows",q.Port,q.Ip,q.Version,q.Status,q.Count,true);
}
internal record PrinterCard(string Id,PrinterPath[] Paths,bool Archived,PrinterIdentity? Identity=null)
{
    public bool Installed=>Paths.Any(p=>p.Installed);
    public bool DifferentDrivers=>Paths.Where(p=>p.Current).Select(p=>p.Driver).Distinct(StringComparer.OrdinalIgnoreCase).Skip(1).Any();
    public string Name=>(Installed?Paths[0].Name:ModelQueue??Paths[0].Name).Split('\\').Last();
    public string? ModelQueue
    {
        get
        {
            if(!DifferentDrivers || Identity?.Model==null)return null;
            var matched=Paths.Where(p=>p.Current && p.Source!="Directory" && Identity.Matches(p.Driver)).ToArray();
            return matched.Length==1?matched[0].Name:null;
        }
    }
    public bool NeedsReview=>DifferentDrivers && ModelQueue==null;
    public bool CanDisconnect(PrinterPath path,string primary)=>!Archived && path.Current && path.Installed && path.Jobs==0 &&
        path.Name.StartsWith(@"\\") && !StringComparer.OrdinalIgnoreCase.Equals(path.Name,primary) && Paths.Contains(path);
    public bool CanConnect(PrinterPath path)=>!Installed && !Archived && (!DifferentDrivers || ModelQueue==path.Name) && path is {Current:true,Source:"Server"}
        && (path.Ip!=null || System.Text.RegularExpressions.Regex.IsMatch(path.Port??"","(?i)^CNBJNP_[0-9a-f]{12}$"))
        && !path.Name.EndsWith("$") && path.Name.StartsWith(@"\\") && Paths.Contains(path);
}
internal record CatalogScan(PrinterPath[] Entries,string[] Warnings);
internal record PrinterCatalog(DateTime At,PrinterCard[] Cards,string[] Warnings)
{
    static readonly StringComparer Eq=StringComparer.OrdinalIgnoreCase;
    static string FileName=>Path.Combine(Program.Local,"printer-catalog.json");
    static readonly SemaphoreSlim Update=new(1);
    public static PrinterCatalog Read()=>Materials.Read(FileName,new PrinterCatalog(default,[],[]));
    public static PrinterCatalog Merge(PrinterCatalog previous,IEnumerable<PrinterPath> found,string[] warnings)
    {
        var archive=previous.Cards.Where(c=>c.Archived).Select(c=>c.Id).ToHashSet(Eq);
        var old=previous.Cards.SelectMany(c=>c.Paths).ToArray();
        string Route(PrinterPath p)
        {
            var domain=Environment.GetEnvironmentVariable("USERDNSDOMAIN");
            if(string.IsNullOrWhiteSpace(domain) || !p.Name.StartsWith(@"\\") || p.Name[2..].Split('\\') is not [var server,var share] ||
                server.Contains('.'))return p.Name;
            return $@"\\{server}.{domain}\{share}";
        }
        var candidates=found.Concat(old.Select(x=>x with {Installed=false,Current=false,Jobs=null,Status=null}));
        // One Windows connection and the corresponding UNC share describe the same route.
        // Machine-local USB port names and printer models are NOT global identities.
        var paths=candidates.GroupBy(Route,Eq).Select(g=>{
            var current=g.Where(x=>x.Current).ToArray();
            if(current.Length==0)return g.First();
            var selected=current.OrderByDescending(x=>x.Installed).ThenByDescending(x=>x.Source=="Server").First();
            var address=current.OrderByDescending(x=>x.Source=="Server").Select(x=>PrinterPath.Address(x.Ip,x.Port)).FirstOrDefault(x=>x!=null);
            if(address==null && selected.Source=="Directory")address=g.FirstOrDefault(x=>!x.Current)?.Ip;
            return selected with {Ip=address,Published=current.Any(x=>x.Source=="Directory")};
        });
        string Identity(PrinterPath x)
        {
            if(x.Ip!=null)return "ip:"+x.Ip;
            if(x.Port!=null && System.Text.RegularExpressions.Regex.IsMatch(x.Port,@"(?i)^CNBJNP_[0-9a-f]{12}$"))
                return "canon:"+x.Port.ToUpperInvariant();
            return "queue:"+Route(x);
        }
        var cards=paths.GroupBy(Identity,Eq).Select(g=>{
            var routes=g.OrderByDescending(p=>p.Current).ThenByDescending(p=>p.Installed)
                .ThenByDescending(p=>!p.Name.StartsWith(@"\\")).ThenByDescending(p=>p.Source=="Server").ThenBy(p=>p.Name,Eq).ToArray();
            var priorArchive=previous.Cards.Any(c=>c.Archived && c.Id.StartsWith("queue:") &&
                c.Paths.Any(o=>routes.Any(p=>Eq.Equals(Route(o),Route(p)))));
            return new PrinterCard(g.Key,routes,archive.Contains(g.Key)||priorArchive);
        }).OrderByDescending(c=>c.Installed).ThenBy(c=>c.Name,Eq).ToArray();
        return new(DateTime.Now,cards,warnings);
    }
    internal async Task<PrinterCatalog> ResolveModels(Func<IPAddress,Task<PrinterIdentity>> probe)
    {
        var cards=Cards.Select(c=>c with {Identity=null}).ToArray();
        await Parallel.ForEachAsync(Enumerable.Range(0,cards.Length),new ParallelOptions{MaxDegreeOfParallelism=3},async (i,_)=>{
            var card=cards[i];
            if(card.Archived || !card.DifferentDrivers || !card.Id.StartsWith("ip:") ||
                !IPAddress.TryParse(card.Id[3..],out var address) ||
                address.AddressFamily!=System.Net.Sockets.AddressFamily.InterNetwork ||
                !card.Paths.Any(p=>p.Current && (p.Source is "Windows" or "Server") && p.Ip==address.ToString()))return;
            try {cards[i]=card with {Identity=await probe(address)};}
            catch(Exception){cards[i]=card with {Identity=new(null,"",DateTime.Now,"Ошибка проверки модели.")};}
        });
        return this with {Cards=cards,At=DateTime.Now};
    }
    public static async Task<PrinterCatalog> Discover(bool save)
    {
        await Update.WaitAsync();
        try
        {
            var local=await QueueInfo.Read();
            using var reader=new StreamReader(typeof(PrinterCatalog).Assembly.GetManifestResourceStream("PrinterCatalog.ps1")!);
            var result=JsonSerializer.Deserialize<CatalogScan>(await QueueInfo.PowerShell(reader.ReadToEnd(),45),Program.Json)
                ??throw new IOException("Нет сведений от сервера печати.");
            var next=Merge(Read(),local.Where(PrinterPath.Physical).Select(PrinterPath.Local).Concat(result.Entries),result.Warnings);
            next=await next.ResolveModels(PrinterIdentity.Read);
            if(save)Materials.Save(FileName,next);
            return next;
        }
        finally {Update.Release();}
    }
    public static async Task Archive(string id,bool archive)
    {
        await Update.WaitAsync();
        try
        {
            var prior=Read();
            Materials.Save(FileName,prior with {Cards=prior.Cards.Select(c=>c.Id==id?c with {Archived=archive}:c).ToArray()});
        }
        finally {Update.Release();}
    }
    public static async Task ChangeConnection(PrinterCard previous,PrinterPath target,bool connect)
    {
        if(!target.Name.StartsWith(@"\\") || target.Name[2..].Split('\\').Length!=2)
            throw new IOException("Нужна общая очередь Windows.");
        Directory.CreateDirectory(Program.Local);
        using var operation=File.Open(Path.Combine(Program.Local,"connection.lock"),FileMode.OpenOrCreate,FileAccess.Write,FileShare.None);
        var fresh=await Discover(true);
        var card=fresh.Cards.SingleOrDefault(c=>Eq.Equals(c.Id,previous.Id));
        var route=card?.Paths.SingleOrDefault(x=>Eq.Equals(x.Name,target.Name) && x.Driver==target.Driver && x.Port==target.Port && x.Current);
        if(card==null || route==null || (connect?!card.CanConnect(route):!route.Installed) ||
            (connect && previous.DifferentDrivers && (previous.Identity?.Model!=card.Identity?.Model || card.ModelQueue!=route.Name)))
            throw new IOException("Список подключений изменился. Проверь адрес, драйвер и очередь.");
        // Only a verified shared queue. Never remove a server's printer, driver, port or jobs.
        const string add="$ErrorActionPreference='Stop'; Add-Printer -ConnectionName $env:AUDION_PRINT_SHARE";
        if(!connect && !card.CanDisconnect(route,DefaultPrinter.Current()))
            throw new IOException("Нельзя отключить занятую очередь или принтер по умолчанию.");
        const string remove=@"$ErrorActionPreference='Stop';$p=Get-Printer|Where-Object {$_.Name -eq $env:AUDION_PRINT_SHARE -and $_.Type -eq 'Connection'};if(!$p -or $p.JobCount -ne 0 -or (Get-PrintJob -PrinterObject $p)){throw 'busy'}; $w=New-Object -ComObject WScript.Network; $w.RemovePrinterConnection($env:AUDION_PRINT_SHARE,$false,$true)";
        await QueueInfo.PowerShell(connect?add:remove,100,target.Name);
        if((await QueueInfo.Read()).Any(x=>Eq.Equals(x.Name,target.Name))!=connect)
            throw new IOException("Windows не подтвердила изменение подключения.");
        await Discover(true);
    }
}
