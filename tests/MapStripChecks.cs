using System.Text.Json;
namespace Audion.Print;

internal static class MapStripChecks
{
    // No real queue, driver or COM worker in this suite.
    public static void Run(Action<bool,string> test)
    {
        string folder=Directory.CreateTempSubdirectory("audion-layout-").FullName;
        try
        {
            string path=Path.Combine(folder,"demo.wor");
            const string header="!Workspace\n!Version 700\n!Charset WindowsCyrillic\n";
            const string first="Layout\nSet CoordSys Layout Units \"mm\"\nCreate Rect (3,8) (3003,1708)\n";
            const string second="Layout\nSet CoordSys Layout Units \"cm\"\nCreate Text\n  \"marker (12,13)\"\n  (1,2) (3,4)\nCreate Rect (1,2) (201,132)\n";
            File.WriteAllText(path,header+first+second);
            var sheets=Workspace.Read(path).ToArray();
            var req=new Request {Files=[path],Copies=2,Rolls=[new(900),new(1050)]};
            var initial=Layout.Solve(req,sheets);
            var trim=new CutWidth(1,"R1050",1030,0,10.08m,5.04m,5.04m,1067,true,1050);
            test(trim.SpareMm==20 && trim.TrimIfLeftAlignedMm==31.96m,"ruler trim includes the unprintable edge");
            test(!trim.Explain().Contains("линейки") && trim.Explain(true).Contains("линейки"),"single full sheet needs no ruler advice");
            var jobs=MapStrip.From(initial);
            test(jobs.Length==10 && jobs[0].Source.Layout==1 && jobs[6].Source.Layout==2 && jobs[9].Copy==2,"MapInfo report order and copies");
            test(jobs[0].Region==new Box(3,8,1003,1708) && jobs[2].Region.Right==3003,"MapInfo true origin");
            test(jobs[0].Region.Right==jobs[1].Region.X && jobs[1].Region.Right==jobs[2].Region.X,"MapInfo 3 vertical strips at 1:1");
            test(MapRun.PickNumbers("2,5",10).SequenceEqual([2,5]),"MapInfo subset by number");
            foreach(string bad in new[]{"0","11","1,1"})
            {
                bool rejected=false;
                try{MapRun.PickNumbers(bad,10);}catch(ArgumentException){rejected=true;}
                test(rejected,"MapInfo invalid selection "+bad);
            }
            var pinned=req with {Pins=new(){[sheets[1].Id]=new("90:900+900",FillFirst:true)}};
            var roundtrip=JsonSerializer.Deserialize<Request>(JsonSerializer.Serialize(pinned,Program.Json),Program.Json)!;
            var updated=Layout.Solve(roundtrip,sheets);
            var next=MapStrip.From(updated);
            test(next.Take(6).SequenceEqual(jobs.Take(6)) && next[6].Rotated && next[6].Across==900 && next[7].Across==400,
                "MapInfo pin one report only, restore from JSON");
            test(next[6].Region.Bottom==1320 && next[6].Region.Y==next[7].Region.Bottom && next[7].Region.Y==20,
                "MapInfo horizontal region continuity");
            test(PlannerWindow.StripSummary(initial.Selected.Single(x=>x.Id==sheets[0].Id&&x.Copy==1).Layout).Contains("3 × 1700"),
                "MapInfo compact length indicator");
            var piece=next[6];
            var src=StripSource.Capture(piece,6,6);
            src.Write(folder,piece,6,6);
            test(src.Text.Contains("marker (12,13)") && src.Text.Contains("(0.6,0.6)") == false &&
                Workspace.Read(Path.Combine(folder,"report.wor")).Single().Bounds==new Box(6,-394,2006,906),
                "MapInfo isolate second layout in cm, shift coordinates but preserve label");
            test(MapRun.FormSize(piece)==(911,2011),"MapInfo includes hardware margins once");
            var margins=MapRun.Margins(piece,[2011,911,2000.92m,900.92m,5.04m,5.04m]);
            test(margins.SequenceEqual([5.04m,5.96m,5.04m,5.96m]),"MapInfo rotated margins");
            test(MapRun.StockIssue(piece,[new(1,909,piece.Paper,10,true,10.08m)])!=null,"MapInfo recheck reduced roll");
            test(MapRun.StockIssue(piece,[new(1,914.4m,piece.Paper,2,true,10.08m)])!=null,"MapInfo check physical feed length");
            test(MapRun.StockIssue(piece,[new(1,914.4m,piece.Paper,4,true,10.08m)])==null,"MapInfo valid live width and remaining length");
            var full=piece with {Cut=piece.Cut with {Roll=1050,Start=0,End=1056}};
            test(MapRun.FormSize(full).Width==1066.1m && MapRun.StockIssue(full,[new(1,1066.8m,full.Paper,10,true,10.08m)])==null,
                "maximum-width form fits the actual fresh roll");
            test(MapRun.StockIssue(piece,[new(1,914.4m,"Матовая фотобумага",4,true,10.08m)])!=null,"do not replace loaded media silently");
            var joint=MapStrip.From(Layout.Solve(req with {Overlap=10,Rotation="0"},sheets));
            test(joint[0].Region.Right-joint[1].Region.X==10,"MapInfo keep requested overlap");
            // Round-trip a real selection including unequal widths, a manual joint and the source copy number.
            var custom=Layout.Solve(req with {Overlap=10,Edge=2,Feed=7,Pins=new(){[sheets[1].Id]=new("90:900+900",[730])}},sheets);
            var saved=new LogEntry(DateTime.Today,"example",[],new Estimate([]),2,true,RecordedLayout.Capture(custom));
            saved=JsonSerializer.Deserialize<LogEntry>(JsonSerializer.Serialize(saved,Program.Json),Program.Json)!;
            var sel=saved.Layout!.Selected.Single(x=>x.Copy==2 && x.Id==sheets[1].Id);
            var repair=MapRepeat.From(saved,sel,1);
            var original=MapStrip.From(custom).Single(x=>x.Copy==2 && x.Part==2 && x.Source.Layout==2);
            test(repair is {Number:1,Copy:2,Part:2,Count:2,Side:"Верхняя",Rotated:true,Overlap:10,NeedsDialog:true} &&
                 repair.Region==new Box(10,20,2010,595) && repair.Cut==original.Cut && repair.Region==original.Region,
                 "reprint one saved upper strip with original overlap and second copy label");
            test(MapRepeat.From(saved,sel,0).Region.Y==585 && repair.Along==2000 && repair.Edge==2 && repair.Feed==7,
                 "reprint preserves cut positions and feed independently");
            bool Denied(Action run)
            {
                try{run();return false;}catch(Exception ex) when(ex is IOException or InvalidDataException){return true;}
            }
            var fit=sel with {Layout=sel.Layout with {Scale=.8m}};
            test(Denied(()=>MapRepeat.From(saved with {Layout=saved.Layout with {Selected=[fit]}},fit,0)),"cannot repeat scaled WOR");
            MapReceipt Receipt(MapStrip strip)
            {
                var (w,h)=MapRun.FormSize(strip);
                var proof=new StripProof(strip,StripSource.Capture(strip,0,0).Digest,"device",w,h,
                    [5,5,5,5],new MapReport(1,1,"",false));
                return MapReceipt.Start("test-"+strip.Number,proof,true) with {WindowsJob=14,Status="Принято Windows"};
            }
            var middle=jobs[4] with {Quality="Наилучшее",Cut=jobs[4].Cut with {SlotNumber=2}};
            var row=Receipt(middle);
            string journal=Path.Combine(folder,"receipts");
            Materials.Save(Path.Combine(journal,"row.json"),row,true);
            var log=MapRun.History(journal).Single();
            var only=MapRepeat.From(log.MapJob!);
            test(log.CanRepeatStrip && only is {Number:1,Part:2,Count:3,Copy:2,Side:"Средняя",Quality:"Наилучшее",
                Cut.SlotNumber:2,NeedsDialog:true} && only.Region==middle.Region && only.RepeatOf==row.Id,
                "middle strip from receipt, no re-optimisation or additional copies");
            test(Receipt(only).RepeatOf==row.Id && Receipt(repair).RepeatOf==repair.RepeatOf,"link repeated attempt to parent");
            var result=JsonSerializer.SerializeToElement(MapRepeat.Inspect(row.Id,journal),Program.Json);
            test(!result.GetProperty("submitted").GetBoolean() && result.GetProperty("copies").GetInt32()==1 &&
                result.GetProperty("strip").GetProperty("part").GetInt32()==2,"CLI dry run for just the spoiled strip");
            test(Denied(()=>MapRepeat.From(row with {WindowsJob=null})) && Denied(()=>MapRepeat.From(row with {SavedCut=null})),
                "no silent repeat of uncertain or legacy job");
            test(Denied(()=>MapRepeat.From(row with {Region=piece.Region})) && Denied(()=>MapRepeat.From(row with {Part=1})) &&
                Denied(()=>MapRepeat.From(row with {SavedCut=row.SavedCut! with {Feed=1}})),"invalid saved geometry blocked");
            test(Denied(()=>MapRepeat.From(row with {Path=Path.Combine(folder,"moved.wor")})),"no substitute for missing WOR");
            var tab=Path.Combine(folder,"data.tab");
            File.WriteAllText(tab,"Definition Table\nType Native\n");
            File.WriteAllText(Path.ChangeExtension(tab,"dat"),"1");
            File.WriteAllText(path,header+"Open Table \"data.tab\"\n"+first);
            var linked=MapStrip.From(Layout.Solve(req,Workspace.Read(path).ToArray()))[0];
            var repeat=MapRepeat.From(Receipt(linked));
            test(StripSource.Capture(repeat,5,5).Tables==1,"unchanged source accepted with new page margins");
            File.AppendAllText(Path.ChangeExtension(tab,"dat"),"2");
            test(Denied(()=>StripSource.Capture(repeat,5,5)),"changed linked data blocks historical reprint");
            test(Denied(()=>MapRepeat.From(saved,sel,0)) && Denied(()=>MapRepeat.From(row)),"modified WOR rejected from either journal");
            bool changed=false;
            File.WriteAllText(path,header+"PrintWin Window 1\n"+first);
            try{StripSource.Capture(piece,6,6);}catch(IOException){changed=true;}
            test(changed,"MapInfo stale source blocked");
            var unsafeJob=MapStrip.From(Layout.Solve(req,Workspace.Read(path).ToArray()))[0];
            bool blocked=false;
            try{StripSource.Capture(unsafeJob,6,6);}catch(IOException){blocked=true;}
            test(blocked,"MapInfo reject PrintWin inside source");
        }
        finally {Directory.Delete(folder,true);}
    }
}
