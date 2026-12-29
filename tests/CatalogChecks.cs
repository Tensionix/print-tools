using System.Text.Json;
namespace Audion.Print;

internal static class CatalogChecks
{
    public static void Run(Action<bool,string> check)
    {
        QueueInfo inkPrinter=new(@"\\print\Kyocera (АО)","Normal",0,[],false,"KX","1","port","192.0.2.72");
        SupplyAlert? Alert(int? level)=>SupplyAlert.For(inkPrinter,[new("TK-8365K",level)]);
        check("CMYK".All(ch=>new Supply("TK-8365"+ch,5).Channel==ch.ToString()),"Kyocera toner codes");
        check(new[]{"cyan","magenta","yellow","black"}.Select(x=>new Supply("Ink",5,Colorant:x).Tint).Distinct().Count()==4,"CMYK meters");
        check(new Supply("Ink",1,Colorant:"magenta").Tint==new Supply("Пурпурный",80).Tint,"severity independent of ink colour");
        check(new Supply("Ink",50,Colorant:"matteBlack").Channel=="MK" && new Supply("Ink",50,Colorant:"darkGray").Channel=="DG","DesignJet inks");
        check(new Supply("Waste toner black",null,Colorant:"black").Channel==null,"service meter is neutral");
        check(Supply.Remaining(1,1000)==1 && Supply.Remaining(0,500)==0 && Supply.Remaining(-3,100)==null && Supply.Remaining(10,0)==null,"positive, empty and unknown levels");
        check(Alert(-3)==null && Alert(null)==null && Alert(6)==null && Alert(10)==null,"no false shortage above five percent or unknown");
        check(Alert(5) is {Critical:false,Empty:false,Device:"Kyocera (8 этаж · АО)"} && Alert(2) is {Critical:false,Empty:false},"low warning and department alias");
        check(Alert(1) is {Critical:true,Empty:false},"one percent is critical, not empty");
        check(Alert(0) is {Critical:true,Empty:true} zero && zero.Text.Contains("замена"),"empty supply replacement");
        check(SupplyAlert.For(inkPrinter,[new("Cyan",5),new("Magenta",1)]) is {Critical:true,Empty:false} mixedInk && mixedInk.Text.StartsWith("Magenta"),"critical supplies first");
        check(SupplyAlert.For(inkPrinter with {Ip=null},[new("Ink",0)])==null,"only installed network queues");
        check(SupplyAlert.For(inkPrinter with {Status="Error, NoToner"},null) is {Empty:true,Critical:true},"windows out of toner");
        check(SupplyAlert.For(inkPrinter with {Status="TonerLow"},[new("Ink",6)])==null && SupplyAlert.For(inkPrinter with {Status="TonerLow"},null) is {Critical:false},"driver low fallback only without a reading");
        PrinterCatalog blank=new(default,[],[]);
        PrinterCard[] Cards(params PrinterPath[] paths)=>PrinterCatalog.Merge(blank,paths,[]).Cards;
        const string ip="192.0.2.10";
        PrinterPath local=new("Plotter","HP","Windows",ip,null,Jobs:0,Installed:true);
        PrinterPath server=new(@"\\print\HP","HP","Server",ip+"_1",ip,Jobs:0);
        PrinterPath ad=new(@"\\PRINT\hp","HP","Directory");
        var c=Cards(server,ad,local).Single();
        check(c.Id=="ip:"+ip && c.Installed && c.Paths.Length==2 && c.Paths[0].Name=="Plotter","deduplicate direct IP and server and domain");
        check(!c.CanConnect(c.Paths.Last()) && c.Paths.Last().Published,"installed through another path blocks duplicate");
        check(!c.CanDisconnect(c.Paths[0],""),"never remove a direct printer");
        var alias=server with {Name=@"\\print\two",Driver="HP old"};
        var conflict=Cards(server,alias).Single();
        check(conflict.DifferentDrivers && conflict.Paths.All(p=>!conflict.CanConnect(p)),"conflicting drivers on one IP require review");
        var hp=server with {Driver="HP LaserJet P2050 Series PCL6"};
        var other=alias with {Driver="HP Business Inkjet 2800 PS",Name=@"\\\\print\\P2055dn"};
        var match=PrinterIdentity.Compare("HP LaserJet P2055dn",PrinterIdentity.FromTitle("<title>HP LaserJet P2055dn&nbsp;192.0.2.10</title>"));
        check(match is {Model:"HP LaserJet P2055dn",Source:"SNMP + HTTP"} && match.Matches(hp.Driver),"P2055dn confirmed by SNMP and web with P2050 family driver");
        check(!match.Matches("HP LaserJet P2050") && !match.Matches("HP LaserJet P20550 PCL6") && !match.Matches("Canon P2055dn"),"no heuristic driver matching");
        check(PrinterIdentity.Compare("HP LaserJet P2055dn","HP Business Inkjet 2800").Model==null,"disagreeing device sources");
        check(PrinterIdentity.Compare("HP ETHERNET MULTI-ENVIRONMENT,ROM none,JETDIRECT","Login").Model==null,"no model from adapter or login page");
        check(PrinterIdentity.Compare(null,"HP LaserJet P2055dn") is {Source:"HTTP"},"web only device");
        var right=PrinterIdentity.Compare("HP Designjet T7100 (42'' sized)",null);
        check(right.Matches("HP Designjet T7100 HPGL2") && !right.Matches("HP DesignJet HPGL2 Driver"),"ignore print language and printer dimensions");
        check(PrinterIdentity.Compare("KYOCERA TASKalfa 5551ci",null).Matches("Kyocera TASKalfa 5551ci KX"),"specific Kyocera model");
        var mixed=blank with {Cards=Cards(other,hp,local with {Port="USB001",Name="No IP"})};
        int probes=0;
        var verified=mixed.ResolveModels(addr=>{Interlocked.Increment(ref probes);return Task.FromResult(match);}).GetAwaiter().GetResult();
        var chosen=verified.Cards.Single(x=>x.DifferentDrivers);
        check(probes==1 && chosen.ModelQueue==hp.Name && !chosen.NeedsReview,"one probe per conflicting address");
        check(chosen.CanConnect(hp) && !chosen.CanConnect(other),"only matching driver enabled despite misleading share name");
        var installed=Cards(hp,other,local).Single() with {Identity=match};
        check(installed.Paths.All(p=>!installed.CanConnect(p)),"model confirmation must never duplicate installed IP");
        var many=Cards(hp,other,hp with {Name=@"\\\\print\\extra"}).Single() with {Identity=match};
        check(many.NeedsReview && !many.CanConnect(hp),"more than one matching share needs review");
        var lost=verified.ResolveModels(_=>throw new IOException()).GetAwaiter().GetResult().Cards.Single(x=>x.DifferentDrivers);
        check(lost.NeedsReview && !lost.CanConnect(hp),"failed refresh cannot reuse cached identity");
        var stored=JsonSerializer.Deserialize<PrinterCatalog>(JsonSerializer.Serialize(verified,Program.Json),Program.Json)!;
        check(stored.Cards.Single(x=>x.DifferentDrivers).CanConnect(hp),"model decision survives catalog round trip");
        var noConflict=blank with {Cards=[chosen with {Archived=true},Cards(hp).Single()]};
        noConflict.ResolveModels(_=>{Interlocked.Increment(ref probes);return Task.FromResult(match);}).GetAwaiter().GetResult();
        check(probes==1,"skip archived and unambiguous cards");
        var share=server with {Installed=true,Ip=null,Source="Windows"};
        c=Cards(share,ad,server).Single();
        check(c.Paths.Length==1 && c.Paths[0].Ip==ip && c.Installed,"shared connection inherits actual server address");
        check(!c.CanDisconnect(c.Paths[0],share.Name) && c.CanDisconnect(c.Paths[0],"another"),"protect default printer");
        c=Cards(share with {Jobs=1}).Single();
        check(!c.CanDisconnect(c.Paths[0],""),"protect busy connection");
        var usb=local with {Port="USB001"};
        check(Cards(usb,usb with {Name="Two"}).Length==2,"same USB001 and model are insufficient");
        check(Cards(local,server with {Ip="192.0.2.11"}).Length==2,"same driver on different IPs");
        var canon=local with {Port="CNBJNP_001122ABCDEF"};
        check(Cards(canon,server with {Port=canon.Port,Ip=null}).Length==1,"same Canon network identifier");
        check(PrinterPath.Address(null,ip+"_1")==null && PrinterPath.Address(ip,ip+"_1")==ip,"use IP from port properties");
        check(PrinterPath.Address("127.0.0.1","USB001")==null && PrinterPath.Address("::ffff:"+ip,null)==ip,"normalize mapped IPv4 and reject loopback");
        check(!Cards(ad).Single().CanConnect(ad) && Cards(server).Single().CanConnect(server),"only confirmed server can be connected");
        var archived=blank with {Cards=[Cards(server).Single() with {Archived=true}]};
        var stale=PrinterCatalog.Merge(archived,[],["offline"]);
        c=stale.Cards.Single();
        check(c.Archived && !c.Paths[0].Current && !c.CanConnect(c.Paths[0]),"offline archive survives");
        c=PrinterCatalog.Merge(stale,[server],[]).Cards.Single();
        check(c.Archived && !c.CanConnect(server),"refresh cannot reactivate archived route");
        var hidden=blank with {Cards=[Cards(ad).Single() with {Archived=true}]};
        check(PrinterCatalog.Merge(hidden,[server],[]).Cards.Single().Archived,"keep archive when directory-only share gains IP");
        var unresolved=server with {Ip=null};
        check(!Cards(unresolved).Single().CanConnect(unresolved),"block unverified port suffix");
        var copy=JsonSerializer.Deserialize<PrinterCatalog>(JsonSerializer.Serialize(stale,Program.Json),Program.Json)!;
        check(copy.Cards.Single().Archived && copy.Warnings.Length==1,"catalog round trip");
        const string head="<th>File name</th><th>Status</th><th>Pages</th><th>Copies</th><th>Date</th>";
        const string row="""<tr><td><input name="selectedJobId_pos" value="12"></td><td></td><td>A &amp; B</td><td>Printed</td><td>2</td><td>&nbsp;</td><td>today</td><td>ignored</td></tr>""";
        var jobs=DeviceQueue.ParseHP(head+row+row.Replace("Printed","cancelled by user")+row.Replace("Printed","printing"));
        check(jobs.Length==1 && jobs[0] is {Document:"A & B",Id:"12",Pages:2,Copies:null,Status:"printing"},"only active HP jobs survive parsing");
        check(DeviceQueue.ParseHP(head+row+row.Replace("Printed","Cancelled by user")).Length==0,"history alone is an empty live HP queue");
        check(DeviceQueue.ParseHP(head+row.Replace("Printed","On hold for paper")).Single().Label=="Ожидает бумагу","HP waiting for media remains visible");
        check(DeviceQueue.ParseHP(head+row.Replace("Printed","Error")).Length==1,"show HP errors without expiry");
        var states=new[]{"Printed, Retained","Completed","Deleted","Error, Printing, Retained","Paused","Spooling","PaperOut","Deleting","Normal","Retained","Printed","Unknown"};
        var spool=new QueueInfo("P","Normal",states.Length,states.Select((s,i)=>new JobInfo(i,"Title"+i,s,1,0,0,"01.01 00:00",i)).ToArray(),false,"Driver","","",null);
        var pending=spool.Live();
        check(pending.Jobs.Select(j=>j.Id).SequenceEqual(new[]{3,4,5,6,7,8,11}) && pending.Count==7,"filter closed Windows jobs but preserve stalled, old and unknown states");
        check(spool.Jobs.Length==states.Length && spool.Count==states.Length,"live filter never alters raw spooler guards");
        check((spool with {Count=states.Length+2}).Live().Count==9,"partial spooler response preserves unlisted job count");
        check(JournalReport.PageRange([1,2,3,6,8,9])=="1–3, 6, 8–9","compact selected pages");
        var sample=JsonSerializer.SerializeToElement(new {at=DateTime.Now,state="Передано в Windows",jobs=new[]{7},active=(int?)null,
            draft=new PrintDraft("Device","PDF","A4",null,2,[@"C:\files\report.pdf"],new()),paper=new PaperArea(10,10,10,10,10,10),
            sources=new[]{new{originalPages=10,selected=3,range="1–3"}},pages=6,sheets=4,sentSides=6},Program.Json);
        var journal=JournalReport.Document("id",sample);
        check(journal.Matches("REPORT.PDF") && journal.Matches("Device") && !journal.Matches("none") &&
            journal.Sources.Single().OriginalPages==10 && journal.SentSides==6 && journal.Sheets==4,"local metadata journal paths, counts and search");
        bool rejected=false;
        try{DeviceQueue.ParseHP("<html>login</html>");}catch(InvalidDataException){rejected=true;}
        check(rejected && DeviceQueue.ParseHP(head).Length==0,"unknown response is not empty queue");
    }
}
