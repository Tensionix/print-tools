namespace Audion.Print;

static class Checks
{
    public static object Run()
    {
        var tests = new List<string>();
        void T(bool ok, string label) { if (!ok) throw new Exception(label); tests.Add(label); }
        var paper=KyoceraPaper.Combine(true,new(){[13]="КАРТОЧКИ",[25]="Проба"},new(){[13]="18",[25]="12"},
            new(){[1]="MP Tray"},new(){[1]="13"},new(){["Карточки"]=13,["Пользовательский тип 8"]=25});
        T(paper[0] is {Choice:"Карточки",Range:"221–256"} && paper[0].Trays.SequenceEqual(["MP Tray"]),"KX media table matches tray by index");
        T(paper[1].OptionLabel.Contains("Проба") && paper[1].Range=="75–90","KX custom paper keeps driver choice");
        T(KyoceraPaper.IndexFor("Custom1")==18 && KyoceraPaper.IndexFor("Custom8")==25 && KyoceraPaper.IndexFor("Custom9")==null,"KX custom bounds");
        T(KyoceraPaper.IndexFor("CardStock")==13 && KyoceraPaper.IndexFor("Thick")==15,"KX card stock separate from thick");
        T(KyoceraPaper.Decode(19).Item1==null && KyoceraPaper.Decode(17).Item2==null,"No guessed media weights");
        T(KyoceraPaper.Combine(false,new(){[13]="Card"},new(){[13]="18"},[],[],[]).Single().Range==null,"Unknown model keeps raw code");
        T(KyoceraPaper.Text("КАРТОЧКИ")=="КАРТОЧКИ" && KyoceraPaper.Text("РџР»Р°РЅ")=="План","SNMP Cyrillic names");
        Sheet S(decimal width, decimal height, string id = "a") => new(id, id, 1, new(0, 0, width, height), new(0, 0, width, height), null, 0, [], 0, []);
        var req = new Request { Rolls = [new(595), new(900), new(1050)], Overlap = 10 };
        var s = S(1602.06m, 2224.62m);
        var opts = Layout.Options(s, req);
        var pair = opts.Single(o => o.Key == "0:900+900");
        T(pair.Parts[0].End == 806.03m && pair.Parts[1].Start == 796.03m, "equal pair");
        var rightPart=RepairPart.From(s,pair,1);
        T(rightPart.Title=="Правая" && rightPart.Region.X==796.03m && rightPart.Region.Right==s.Bounds.Right,"reprint keeps original overlap");
        var turned=opts.First(o=>o.Key=="90:595+595+595+595");
        T(RepairPart.From(s,turned,0).Title=="Нижняя" && RepairPart.From(s,turned,0).Region.Bottom==s.Bounds.Bottom &&
            RepairPart.From(s,turned,3).Title=="Верхняя" && RepairPart.From(s,turned,3).Region.Y==s.Bounds.Y,"rotated repair upper and lower regions");
        T(opts.Any(o => o.Key == "0:1050+595"), "mixed");
        T(opts.Any(o => o.Key == "90:595+595+595+595"), "rotated");
        T(opts.All(o => o.Parts[^1].End == o.Across && o.Parts[0].Start == 0 && o.Parts.All(p => p.Width <= p.Roll)
          && o.Parts.Zip(o.Parts.Skip(1)).All(t => t.First.End - t.Second.Start == 10)), "continuous coverage");
        var r = req with { Rolls = [new(900)], Rotation = "0" };
        int Count(decimal w, Request x) => Layout.Options(S(w, 2000), x)[0].Parts.Length;
        T(Count(1790, r) == 2 && Count(1790.01m, r) == 3, "boundary");
        var flush = new Request { Rolls = [new(900)], Rotation = "0" };
        T(flush.Overlap == 0 && Count(1800, flush) == 2 && Count(1800.01m, flush) == 3, "default butt joint boundary");
        T(System.Text.Json.JsonSerializer.Deserialize<Request>("{}", Program.Json)!.Overlap == 0 &&
          System.Text.Json.JsonSerializer.Deserialize<Request>("{\"overlap\":10}", Program.Json)!.Overlap == 10, "explicit overlap preserved");
        var halves = Layout.Options(s, flush).Single();
        T(halves.Parts.Length == 2 && halves.Parts.All(t => t.Width == 801.03m), "equal halves without overlap");
        var thirds = Layout.Options(S(2224.52692m, 1600), flush).Single();
        T(thirds.Parts.Length == 3 && thirds.Parts.Sum(t => t.Width) == thirds.Across &&
          thirds.Parts.Zip(thirds.Parts.Skip(1)).All(t => t.First.End == t.Second.Start), "thirds share exact boundaries");
        var joint = Layout.DragSeam(halves, 0, flush, 850, true);
        var moved = Layout.Options(s, flush with { Pins = new() { [s.Id] = new(halves.Key, [joint]) } }).Single();
        T(moved.Parts[0].End == 850 && moved.Parts[1].Start == 850, "manual butt joint");
        T(Count(1790, r with { Edge = 1 }) == 3, "mark reserve");
        var two = req with { Copies = 2, Rolls = [new(595, 2000), new(900, 3000)] };
        var p = Layout.Solve(two, [S(560, 860), S(850, 1200, "b")]);
        T(p.StockConfirmed && p.Usage[0].Remaining == 280 && p.Usage[1].Remaining == 600, "two copies");
        T(!Layout.Solve(r with { Rolls = [new(900, 4500)], Feed = 30 }, [s]).Fits, "feed per cut");
        T(!Layout.Solve(r with { Rolls = [new(900, 2000), new(1050, 2100)] }, [s]).Fits, "indivisible cuts");
        T(!Layout.Solve(req, [s]).StockConfirmed, "unknown stock");
        var fit = Layout.Options(s, req with { Mode = "fit" });
        T(fit.Length == 2 && Math.Round(fit[0].Along, 2) == 756.16m && Math.Round(fit[1].Along, 2) == 1458.03m, "fit 1050");
        var pinned = req with { Pins = new() { [s.Id] = new(pair.Key, [790m]) } };
        T(Layout.Solve(pinned, [s]).Selected.Single().Layout.Parts[0].End == 795, "manual seam");
        bool rejected = false;
        try { Layout.Solve(req with { Pins = new() { [s.Id] = new(pair.Key, [500m]) } }, [s]); } catch (ArgumentException) { rejected = true; }
        T(rejected, "invalid seam");
        T(Layout.Options(s with { Stamp = new(760, 2120, 850, 2190) }, r)[0].HitsStamp, "stamp collision");
        T(!Layout.Solve(r with { Rolls = [new(900, null, 2100)] }, [s]).Fits, "cut limit");
        var capacity = Layout.HowMany(two, [S(560, 860), S(850, 1200, "b")]);
        T(capacity.Sets == 2 && capacity.Exact, "complete sets");
        T(Layout.HowMany(r with { Rolls = [new(900, 0)] }, [s]).Sets == 0, "empty roll");
        T(Layout.HowMany(r with { Rolls = [new(900, 8900)] }, [s]).Sets == 2, "capacity per strip");
        T(Layout.HowMany(r with { Rolls = [new(900, 8900)], Feed = 5 }, [s]).Sets == 1, "capacity with feed");
        T(Layout.Solve(req with { Copies = 2 }, [s]).Usage.Sum(u => u.Cuts) == 6, "multiple copies in solo mode");
        T(Layout.Options(s, req with { Mode = "fit", FitWidth = 595 }).All(v => v.Parts[0].Roll == 595), "fit target");
        T(Layout.Options(S(320, 400), req with { Mode = "fit" }).All(v => v.Scale == 1), "no upscaling");
        var split = new Request { Rolls = [new(595, 2250), new(1050, 2250)], Rotation = "0" };
        T(Layout.Solve(split, [s]).Selected[0].Layout.Label == "1050 + 595", "split across rolls");
        T(new Usage(900, 6, 10840, null, "unknown").MeanMetres == 1.8m, "mean rounded once");
        T(new Usage(900, 0, 0, null, "unknown").MeanMetres == null, "no division by zero");
        T(new Usage(900, 2, 2500, null, "unknown").MeanMetres == 1.3m, "half up");
        T(Layout.Solve(split with { Copies = 2 }, [s]).Fits == false, "depleted roll");
        var standard = new Request();
        Variant BestCut(decimal w,decimal h)=>Layout.Solve(standard,[S(w,h)]).Selected.Single().Layout;
        T(BestCut(1000,1000).Parts.Length==1,"no seam for a square that fits");
        T(BestCut(1900,1750) is {Rotated:true,SeamMm:1900,Parts.Length:2},"prefer horizontal for similar seams");
        T(BestCut(2000,1300) is {Rotated:false,SeamMm:1300,Parts.Length:2,Total:2600},"short vertical pair saves 1400 mm");
        T(BestCut(2200,1300) is {Rotated:false,SeamMm:1300,Parts.Length:3},"three easy cuts before two very long cuts");
        var square=BestCut(1500,1500);
        T(square is {Rotated:true,Parts.Length:2,SeamMm:1500} && square.Parts.All(p=>p.Roll==900 && p.Width==750 && p.Length==1500),
            "square 1500: two horizontal 750 by 1500 on a 914 roll");
        var triple=BestCut(3000,1700);
        T(triple is {SeamMm:1700,Parts.Length:3,Total:5100} && triple.Parts.All(p=>p.Width==1000 && p.Roll==1050),
            "three metre sheet on 1067: minimum practical number of strips");
        var wide = new Request{Rolls=[new(900)]};
        T(Layout.WiderHint(Layout.Solve(wide,[S(3000,1700)]).Selected.Single().Layout,wide)?.Contains("3 × 1000")==true,
            "suggest larger roll for three strips without overriding stock");
        T(Layout.Solve(wide,[S(3000,1700)]).Selected.Single().Layout is {SeamMm:1700,Parts.Length:4,Scale:1},
            "four strips at 1700 before a single 3000 mm seam");
        T(Layout.Solve(wide with {Rotation="90"},[S(3000,1700)]).Selected.Single().Layout is {SeamMm:3000,Parts.Length:2,Scale:1},
            "operator can explicitly select an exceptional long seam");
        var solo = Layout.Solve(standard, [s]);
        var duo = Layout.Solve(standard with { Crew = "pair" }, [S(1602.06m,2200)]);
        T(Layout.Solve(standard with {Crew="pair"},[S(3000,1700)]).Selected.Single().Layout.Parts.Length==3,
            "also avoid exceptional three metre seams for a pair");
        T(solo.Selected[0].Layout.Key == "90:900+900+900" && solo.SuggestHelper, "solo 03");
        T(duo.Selected[0].Layout.Key == "0:900+900" && !duo.SuggestHelper, "two operators up to 2200");
        T(solo.Selected[0].Layout.Parts.All(x => x.Stock == "R900"), "one spool");
        T(duo.Selected[0].Layout.Parts.All(x => x.Width == 801.03m), "balanced parts");
        T(Layout.Solve(standard, [S(1600, 2000)]).Selected[0].Layout.Parts.Length == 2, "2 m inclusive");
        T(Layout.Solve(standard, [S(1600, 2001)]).Selected[0].Layout.SeamMm == 1600, "over 2 m");
        T(Layout.Solve(standard, [S(500, 3400)]).Selected[0].Layout.Parts.Length == 1, "long uncut");
        T(Layout.Solve(standard, [S(1600, 2200, "w"), S(1600, 2200, "x"), S(1600, 2200, "y"), S(1600, 2200, "z"), S(600, 800, "t")]).SuggestHelper, "80 percent");
        T(!Layout.Solve(standard, [s, S(500, 600, "c")]).SuggestHelper, "below 80 percent");
        T(Roll.Physical(595) == 610 && Roll.Physical(900) == 914 && Roll.Physical(1050) == 1067, "physical widths");
        var same = new Request { Rotation = "0", Rolls = [new(1050, 2000, Device: "R"), new(1050, 2300, Device: "L")] };
        T(Layout.Solve(same, [S(990, 2100)]).Usage[1].Cuts == 1, "separate stocks");
        var different = split with { Rolls = [new(595, 2250), new(1050, 2250, Paper: Roll.Papers[1])] };
        T(!Layout.Solve(different, [s]).Fits, "avoid mixed paper");
        T(!Layout.Solve(same with { Rolls = [new(1050, 45000)] }, [S(1000, 43001)]).Fits, "reserve");
        T(!Layout.Solve(same with { Rolls = [new(1050)], Copies = 2 }, [S(1000, 22000)]).Fits, "unknown capped");
        T(Layout.Solve(same with { Rolls = [new(1050, 45000)] }, [S(1000, 43000)]).Usage[0].Remaining == 0, "safe limit");
        bool badLeft = false;
        try { Layout.Validate(new Request { Rolls = [new(595, Device: "L")] }); } catch (ArgumentException) { badLeft = true; }
        T(badLeft, "left restriction");
        T(standard.Colour.Left.Brightness == 15 && standard.Colour.Right.Brightness == 15 && standard.Colour.Kyocera.Brightness == 0, "profile defaults");
        var stocks = new Request { Rotation = "0", Rolls = [new(1050, 5000, Device: "L"), new(1050, 22000)], Replenish = true, Copies = 3 };
        var intact = Layout.Solve(stocks, [S(900, 4400)]);
        T(intact.Selected.Length == 3 && intact.Selected.All(a => a.Layout.Devices == "R"), "three together on right");
        var rest = Layout.Solve(stocks with { Copies = 6 }, [S(900, 4400)]);
        T(rest.Usage[0].Cuts == 1 && rest.Usage[1].Cuts == 5 && rest.Prepare.All(p => p.NewRolls == 0), "5 + 22 finish on right");
        var both = Layout.Solve(stocks with { Target = "both" }, [S(900, 1000), S(900, 1100, "b")]);
        T(both.Usage.All(u => u.Cuts == 3) && both.Selected.GroupBy(x => x.Id).All(g => g.Select(v => v.Layout.Devices).Distinct().Count() == 1), "both by batches");
        var bulk = Layout.Solve(stocks with { Rolls = [new(1050, Device: "L")] }, [S(900, 19000)]);
        T(bulk.Prepare.Single() is { NewRolls: 2, AdditionalMm: 57000, Physical: 1067 }, "57 m needs two");
        var cost = Materials.EstimateFor([new Usage(595, 2, 4300m, null, "unknown")], new() { ["595/" + Roll.Papers[0]] = new(4300), ["a4"] = new(500, 500, 5) });
        T(cost.Known == 435 && cost.Missing == 4, "separate partial costs");
        var today = DateTime.Today;
        var entry = new LogEntry(today.AddHours(22), "test", [], cost, 1, true);
        T(Materials.Period([entry, entry with { Actual = false }, entry with { Date = today.AddDays(-1) }], today, today, true).Length == 1, "inclusive dates and actual only");
        T(!QueueInfo.IsActive("Offline, TonerLow") && QueueInfo.IsActive("TonerLow"), "inactive queue");
        var book = new DriverBook(new()).Save("Обычный", [1]).Save("Элитный", [2]).Prefer("Элитный").Remember([3]).Remember([4]);
        T(book.Preferred == "Элитный" && book.Previous![0] == 3 && book.Presets["Обычный"][0] == 1, "separate presets and original defaults");
        byte[] fake = new byte[220]; fake[68] = 220;
        var updated = fake.ToArray(); updated[66] = 1;
        T(DriverProfiles.Compatible(fake, fake) && !DriverProfiles.Compatible(fake, updated), "driver version check");
        var shortRoll = new Roll(1050, LengthM: 30, PrinterM: 43, DriverPaper: "Матовая фотобумага");
        T(shortRoll.Limit == 30000 && shortRoll.LengthLabel == "30 (43) м", "real length caps printer");
        T((shortRoll with { PrinterM = null }).LengthLabel == "30 (30) м" && new Roll(900).LengthLabel == "45 (43) м", "nominal defaults");
        T((shortRoll with { PrinterM = 26.5m }).Available == 26500, "smaller setting");
        var one = stocks with { Rolls = [shortRoll], Copies = 1 };
        T(!Layout.Solve(one, [S(800, 30001)]).Fits && Layout.Solve(one, [S(800, 30000)]).Fits, "30 m cut limit");
        var replacement = Layout.Solve(one with { Copies = 2 }, [S(800, 16000)]);
        T(replacement.Prepare.Single() is { NewRolls: 2, Paper: "Бумага с покрытием", DriverPaper: "Матовая фотобумага" }, "short rolls replenished independently");
        T(!shortRoll.Matches(new Roll(1050)) && shortRoll.Matches(shortRoll with { LengthM = 45 }), "driver paper compatibility");
        T(!Layout.Solve(stocks with { Copies = 6, Replenish = false, Rolls = [stocks.Rolls[0], shortRoll with { LeftMm = 22000 }] }, [S(900, 4400)]).Fits, "avoid mixing driver modes");
        var charges = Materials.EstimateFor([replacement.Usage[0], new Usage(1050, 1, 4300m, null, "unknown")],
            new() { ["1050/" + Roll.Papers[0]] = new(4300), ["1050/" + Roll.Papers[0] + "/30"] = new(6000) });
        T(charges.Known == 6830 && charges.Items.Count(x => !x.Manual) == 2, "cost by actual material and length");
        var json = System.Text.Json.JsonSerializer.Serialize(shortRoll, Program.Json);
        T(System.Text.Json.JsonSerializer.Deserialize<Roll>(json, Program.Json) == shortRoll, "roll settings round trip");
        var filled = r with { Pins = new() { [S(2380, 1600).Id] = new("0:900+900+900", FillFirst: true) } };
        var packing = Layout.Solve(filled, [S(2380, 1600)]);
        T(Layout.Options(S(2400, 1600), flush with { Pins = filled.Pins }).Single().Parts.Select(x => x.Width)
          .SequenceEqual([900m, 900m, 600m]), "fill first without overlap");
        T(packing.Selected[0].Layout.Parts.Select(x => x.Width).SequenceEqual([900m, 900m, 600m]), "fill first with overlap");
        T(Layout.Solve(filled, [S(2400, 1600)]).Selected[0].Layout.Parts.Last().Width == 620, "tail includes overlap");
        T(Layout.Solve(filled with { Edge = 5 }, [S(2380, 1600)]).Selected[0].Layout.Parts[0].Width == 890, "fill with marks");
        T(Layout.DragSeam(packing.Selected[0].Layout, 1, filled, 1733, true) == 1735, "snap width not centre");
        var dense = S(2400,1600,"dense");
        var plain = S(2400,1600,"plain");
        var mixedJob = flush with {Copies=2, Pins=new(){[dense.Id]=new("0:900+900+900",FillFirst:true)}};
        var mixedWidths = Layout.Solve(mixedJob,[plain,dense]).WidthChecks;
        T(mixedWidths.Length==4 && mixedWidths.Where(x=>x.Id==plain.Id).All(x=>x.Cuts.All(c=>c.ImageMm==800)),
            "balanced by default on other sheets and copies");
        T(mixedWidths.Where(x=>x.Id==dense.Id).All(x=>x.Cuts.Select(c=>c.ImageMm).SequenceEqual([900m,900m,600m])
            && x.Cuts.Select(c=>c.WidthLabel).SequenceEqual(["100%","100%","66%"])),"full leading strips on selected sheet only");
        var tinyTail = Layout.Solve(mixedJob,[S(1850,1600,"dense")]).WidthChecks.First();
        T(tinyTail.Fits && tinyTail.Cuts.Last().ImageMm==50 && tinyTail.Cuts.Last().WidthLabel=="5%","keep even a 50 mm tail");
        T(Layout.Solve(filled with {Edge=5},[S(2380,1600)]).WidthChecks.Single().Cuts[0].WidthPercent==100,
            "width occupancy uses capacity after side reserves");
        T((tinyTail.Cuts[0] with {ImageMm=854.99m}).WidthLabel=="94%" && (tinyTail.Cuts[0] with {ImageMm=855}).WidthLabel=="95%",
            "width occupancy does not round up to 95 percent");
        var sample = new Roll(900, MeasuredMm: 909);
        foreach(var (safe,raw,maximum) in new[]{(595,609.6m,599),(900,914.4m,904),(1050,1066.8m,1056)})
        {
            var measured=new Roll(safe,MeasuredMm:raw,Maximize:true,LeftMarginMm:4.1m);
            var testRoll=flush with {Rolls=[measured]};
            var pairCheck=Layout.Solve(testRoll,[S(maximum*2,1500)]).WidthChecks.Single();
            T(pairCheck is {Fits:true,Measured:true,SpareMm:0} && pairCheck.Cuts.Length==2 && pairCheck.Cuts.All(c=>c.RightMarginMm==5.98m && c.RequiredMm<=raw),$"two full strips on {safe}");
            T(Count(maximum*2+.01m,testRoll)==3,$"reject overflow by 0.01 mm on {safe}");
            T(Count(maximum*2-14,testRoll with {Overlap=10,Edge=1})==2 &&
                Count(maximum*2-13.99m,testRoll with {Overlap=10,Edge=1})==3,$"reserve twice per strip on {safe}");
            T(Count(safe*2+.01m,flush with {Rolls=[measured.WithoutMeasurement()]})==3,$"safe after reload without reading on {safe}");
        }
        var shrunk=flush with {Rolls=[new(1050,MeasuredMm:1061.8m,Maximize:true)]};
        T(Count(2102,shrunk)==2 && Count(2102.01m,shrunk)==3,"two 1051 mm strips after reload");
        var over=Layout.Solve(shrunk,[S(2112,1500)]).WidthChecks.Single();
        T(over.PairShortfallMm==10 && over.Cuts.Length==3 && over.Cuts.All(c=>c.ImageMm==704),"10 mm overflow becomes three balanced strips");
        var slight=Layout.Solve(shrunk with {Overlap=10,Edge=1},[S(2088.01m,1500)]).WidthChecks.Single();
        T(slight.Fits && slight.PairShortfallMm==.01m && slight.Cuts.Length==3,"even fractional overshoot must not clip");
        T(Layout.Solve(shrunk,[S(2102,1500)]).WidthChecks.Single().PairShortfallMm==null,"two strips fit exactly without warning");
        var narrower=flush with {Rolls=[new(900,MeasuredMm:909,Maximize:true)]};
        T(Count(1796,narrower)==2 && Count(1796.01m,narrower)==3,"narrow 914 roll after reload");
        var slotRequest=flush with {Rolls=[new(1050,MeasuredMm:1066.8m,Maximize:true,SlotNumber:1)],Edge=1};
        var slotLayout=Layout.Solve(slotRequest,[S(2108,1500)]).Selected.Single().Layout;
        var readings=new Dictionary<string,HpMedia[]>{[slotRequest.Right]=[new(1,1066.8m,"test",10,true,10.08m)]};
        T(WidthReview.Recheck(slotRequest,slotLayout,readings)==null,"assigned pair still fits");
        readings[slotRequest.Right]=[new(1,1061.8m,"test",10,true,10.08m),new(2,1066.8m,"test",10,true,10.08m)];
        T(WidthReview.Recheck(slotRequest,slotLayout,readings)?.Contains("1051")==true,"reload cannot borrow width from another slot");
        readings.Clear();
        T(WidthReview.Recheck(slotRequest,slotLayout,readings)!=null,"missing reading for assigned slot");
        var noRoom=S(2100,1000);
        bool seamRejected=false;
        try { Layout.Options(noRoom,shrunk with {Pins=new(){[noRoom.Id]=new("0:1050+1050",[1051.01m])}}); }
        catch(ArgumentException){seamRejected=true;}
        T(seamRejected,"overall coverage cannot hide one oversized strip");
        T(new Roll(900,MarginsMm:18).WorkingWidth==896,"unmeasured roll also respects large margins");
        T(new HpMedia(1,1068,"test",10,true,10.08m).PairMm==2112,"HP live and plan agree on cap");
        T(new HpMedia(2,914,"test",10,false,10.08m).PairMm==null,"approximate measurement cannot confirm width");
        T(new HpMedia(2,914,"test",10,true,10.08m,LeftMarginMm:12).MaxMm==null,"invalid asymmetric margins");
        T(new Roll(595,MeasuredMm:610.7m,Maximize:true).WorkingWidth==599 && new Roll(900,MeasuredMm:915.4m,Maximize:true).WorkingWidth==904,"narrow nominal ceilings");
        T(sample.WorkingWidth == 898 && Count(899, r with { Rolls = [sample] }) == 2, "shrunken roll");
        T((sample with { MeasuredMm = 914.4m, Maximize = true }).WorkingWidth == 904, "914 measured");
        T((sample with { MeasuredMm = 914.4m, Maximize = true, MarginsMm = 12 }).WorkingWidth == 902, "driver specific margin");
        T(new Roll(1050, MeasuredMm: 1066.9m, Maximize: true).WorkingWidth == 1056, "whole mm without nominal cap");
        T(new Roll(1050, MeasuredMm: 1061).WorkingWidth == 1050, "standard safe baseline");
        T(new Roll(595, MeasuredMm: 609.6m, Maximize: true).WorkingWidth == 599, "24 inch maximum");
        T(new Roll(1050, MeasuredMm: 1067.3m, Maximize: true).WorkingWidth == 1056, "42 inch roll never above 1056");
        T(HpMedia.FromUnits(3, 420000) == 1066.8m && HpMedia.FromUnits(4, 914400) == 914.4m, "MIB units");
        var record = entry with { Layout = RecordedLayout.Capture(packing) };
        var archive = System.Text.Json.JsonSerializer.Deserialize<LogEntry>(System.Text.Json.JsonSerializer.Serialize(record, Program.Json), Program.Json);
        T(archive?.Layout?.Selected[0].Layout.Parts.Last().Width == 600, "history retains layout");
        const string row1 = "<tr><td>Roll 1</td><td></td><td>Coated Paper</td><td>1,063 mm</td><td>29.50 m</td></tr>";
        const string row2 = "<tr><td>Roll 2</td><td></td><td>Coated Paper</td><td>1,062 mm</td><td>Low</td></tr>";
        var live = HpMedia.Parse(row2 + row1);
        T(live.Length == 2 && live[0].Slot == 1 && live[1].Slot == 2, "two separate physical slots of same roll class");
        T(live[0].Paper == Roll.Papers[0] && live[0].Metres == 29.50m && !live[0].Low, "live material and balance");
        T(live[1].Low && live[1].Metres == null && live[1].MaxMm == null, "low and unknown are not zero");
        var low = live[1].WithSensor(1061.72m, 37.5m) with { MarginsMm = 10.08m };
        T(low.MaxMm == 1051 && low.Metres == .0375m && low.Low, "low counter and actual printable width");
        T(!live[1].WithSensor(914.4m, 150m).Precise && live[1].WithSensor(1061.72m, 22000m).Metres == null, "reject inconsistent sensor data");
        T(HpMedia.Parse(row2.Replace("Low", "Unknown")).Single() is { Low: false, Metres: null }, "missing meter value");
        var full = low with { Slot = 1, Low = false, Metres = 21.21m };
        var spare = full with { Slot = 2, Metres = 5 };
        HpMedia? Choice(params HpMedia[] rolls) => HpMedia.Preferred(rolls, 1067, full.Paper, 584, .841m);
        T(Choice(spare, full) == full && Choice(full, spare) == full, "prefer fuller stock regardless of slot order");
        T(Choice(full with { WidthMm = 609.6m }, spare) == spare, "respect requested roll width even for A1");
        T(Choice(full with { Paper = "Матовая фотобумага" }, spare) == spare, "paper constraint before length");
        T(Choice(low, full with { Metres = null }, spare with { Metres = .84m }) == null, "no usable A1 stock");
        T(Choice(full with { Precise = false }, spare) == spare, "require measured printable area");
        const string matte = "Матовая фотобумага";
        T(HpMedia.Parse(row1.Replace("<td></td>", "<td>Active</td>") + row2).Select(r => r.Active).SequenceEqual([true, false]), "active slot from HP");
        T(live.All(r => !r.Active), "no active roll when HP reports none");
        T(HpMedia.Parse(row1.Replace("Coated Paper","Photo Matte Paper")).Single().Paper==matte,"HP matte sensor label");
        T(PlotQuality.Choices(matte).SequenceEqual(["Быстрое","Наилучшее"]) &&
          PlotQuality.Choices("Photo Matte Paper").Length==2 && HpTicket.Code("Photo Matte Paper")=="PhotoMattePaper","matte photo two levels");
        T(PlotQuality.Code(PlotQuality.Fast,matte)=="Draft" && PlotQuality.Code(PlotQuality.Best,matte)=="High"
            && PlotQuality.Code(PlotQuality.Normal,"Бумага с покрытием")=="Normal","HP print ticket quality");
        rejected=false;
        try{PlotQuality.Code(PlotQuality.Normal,matte);}catch(ArgumentException){rejected=true;}
        T(rejected,"reject unavailable matte quality");
        T(HpTicket.Code(matte) == "PhotoMattePaper" && Roll.DriverPapers.Skip(1).Select(HpTicket.Code).Distinct().Count() == 10, "HP paper identifiers");
        var assigned = new Request { Rolls = [new(1050)], Rotation = "0", Replenish = true, Feeds = new()
        {
            ["a/1"] = new("HP 7100 R", full, matte),
            ["b/1"] = new("HP 7100 R", spare, null)
        }};
        Sheet[] twoSheets = [S(1000, 3000), S(1000, 3000, "b")];
        var separate = Layout.Solve(assigned, twoSheets);
        T(separate.Fits && separate.Usage.Length == 2 && separate.Usage.All(u => u.Paper == Roll.Papers[0]), "separate rolls retain factual paper");
        T(separate.Usage.Single(u => u.SlotNumber == 1) is { DriverPaper: matte, Remaining: 18210 } &&
          separate.Usage.Single(u => u.SlotNumber == 2) is { DriverPaper: null, Remaining: 2000 }, "separate balances and modes");
        T(!Layout.Solve(assigned with { Copies = 2 }, twoSheets).Fits, "never refill fixed slot silently");
        var shared = assigned with { Feeds = new(assigned.Feeds) { ["b/1"] = new("HP 7100 R", full, "Как на рулоне") } };
        var sharedResult = Layout.Solve(shared, twoSheets);
        T(sharedResult.Usage.Single().Used == 6000 && sharedResult.Prepare.Single().NewRolls == 0 &&
          sharedResult.Selected.SelectMany(t => t.Layout.Parts).Select(t => t.PaperMode).Distinct().Count() == 2, "two modes share a spool");
        var roundTrip = System.Text.Json.JsonSerializer.Deserialize<Request>(System.Text.Json.JsonSerializer.Serialize(assigned, Program.Json), Program.Json)!;
        T(roundTrip.Feeds["a/1"] == assigned.Feeds["a/1"] && Layout.Solve(roundTrip,twoSheets).Usage.SequenceEqual(separate.Usage), "job feeds round trip");
        var overrideOnly = assigned with { Feeds = new() { ["a/1"] = new(null,null,matte) } };
        T(Layout.Solve(overrideOnly,twoSheets).Selected.Single(t => t.Id == "a/1").Layout.Parts.Single().PaperMode == matte, "paper mode with automatic slot");
        T(Layout.Solve(assigned with { Feeds = new() { ["a/1"] = assigned.Feeds["a/1"] } }, [s]).Selected.Single().Layout.Parts.All(p => p.SlotNumber == 1 && p.PaperMode == matte), "all strips inherit feed");
        T(Layout.HowMany(assigned with { Rolls = [new(1050), new(900)] }, twoSheets).Sets == 1, "ignore unrelated unknown stock for fixed jobs");
        bool changedQueue = false;
        try { Layout.Solve(assigned with { Right = "Other printer" }, twoSheets); }
        catch (ArgumentException) { changedQueue = true; }
        T(changedQueue, "fixed queue cannot be silently reassigned");
        var a1Form = new Form(2058, "A1", 594, 841);
        var a1Driver = new Probe("test", [], [], a1Form, [594, 841], [583.95, 830.92], [5.04, 5.04], true, null);
        bool Allowed(Box b, Probe printer)
        {
            try { ControlA1.CheckArea(b, printer); return true; } catch (IOException) { return false; }
        }
        T(Allowed(new(10, 10, 500, 680), a1Driver), "control frame");
        T(!Allowed(new(1, 10, 491, 680), a1Driver) && !Allowed(new(10, 10, 590, 680), a1Driver), "control horizontal edges");
        T(!Allowed(new(10, 4, 500, 674), a1Driver) && !Allowed(new(10, 10, 500, 840), a1Driver), "control vertical edges");
        T(!Allowed(new(10, 10, 500, 680), a1Driver with { Match = false }), "control page substituted");
        T(!Allowed(new(10, 10, 500, 680), a1Driver with { Printable = [480, 830] }), "control printable bounds");
        var target = new A1Device("driver", "1", "test", a1Form, a1Driver.Physical, a1Driver.Printable, a1Driver.Origin, [low], [], "Normal");
        var control = new ControlSource("test", "hash", s, 50);
        string Stamp(A1Device d) => ControlA1.Signature(control, d);
        T(ControlA1.Blocker(target) != null, "control low media blocked");
        T(Stamp(target) != Stamp(target with { Settings = "changed" }) && Stamp(target) != Stamp(target with { Version = "new" }), "control driver drift");
        T(Stamp(target) != Stamp(target with { Rolls = [low with { Slot = 1 }] }) && Stamp(target) != ControlA1.Signature(control with { Digest = "new" }, target), "control slot and source drift");
        var token = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".test");
        using (var lockFile = new FileStream(token, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.ReadWrite, 1, FileOptions.DeleteOnClose))
        {
            bool duplicate = false;
            try { ControlA1.Claim(token, "blocked"); } catch (IOException) { duplicate = true; }
            T(duplicate && lockFile.Length == 0, "control duplicate rejected");
        }
        var ppt = DocumentType.All.Single(d => d.Name == "PowerPoint");
        T(ppt.Accepts("Deck.PPTX") && !ppt.Accepts("~$temp.pptx") && !ppt.Accepts("x.pdf"), "presentation file filter");
        T(DocumentType.Mixed.Accepts("x.cdr") && DocumentType.Mixed.Accepts("x.WOR") && !DocumentType.Mixed.Accepts("x.exe"), "mixed document filter");
        T(DocumentType.DiscPrinter("Canon iP7200 series") && !DocumentType.DiscPrinter("Kyocera KX")
            && !ppt.CanUseDisc && DocumentType.All.Single(t=>t.Name=="CorelDRAW").CanUseDisc, "disc by format and device");
        var sheetQueue=new QueueInfo("Office","Normal",0,[],false,"Kyocera","1","test",null);
        T(!DocumentType.IsPlotter(sheetQueue,"L","R") && DocumentType.IsPlotter(sheetQueue with {Name="R"},"L","R")
            && DocumentType.IsPlotter(sheetQueue with { Driver="HP DesignJet HPGL2 Driver" },"L","R"), "plotter routing");
        T(DocumentType.RangeCount("1–3, 5, 8-11")==8 && DocumentType.RangeCount("")==null, "page ranges and unknown total");
        foreach(string bad in new[]{"1,1","2-4,3","0","2-1","1,","a","1-3-4"})
        {
            bool refused=false;
            try { DocumentType.RangeCount(bad); } catch (ArgumentException) { refused=true; }
            T(refused,"reject range "+bad);
        }
        T(DocumentType.SheetCount(52,1,3,1,false)==156, "three sets of 52 slides");
        T(DocumentType.SheetCount(5,2,3,2,true)==12, "round duplex per document and copy");
        T(DocumentType.SheetCount(null,2,3,2,true)==null, "unknown page count stays unknown");
        DocumentType.ValidateDisc(118,22,0,0);
        bool invalidDisc=false;
        try { DocumentType.ValidateDisc(100,110,0,0); } catch (ArgumentException) { invalidDisc=true; }
        T(invalidDisc,"invalid CD aperture");
        var draft=new PrintDraft("Office",ppt.Name,"sheet",new("Office","KX","1","port","Элитный"),3,
            [Path.GetFullPath("slides.pptx")],new() { ["Слайды"]="1–3" });
        var loadedDraft=System.Text.Json.JsonSerializer.Deserialize<PrintDraft>(System.Text.Json.JsonSerializer.Serialize(draft,Program.Json),Program.Json)!;
        T(loadedDraft.Validate()==ppt && loadedDraft.Settings["Слайды"]=="1–3" && loadedDraft.Profile==draft.Profile, "draft round trip");
        bool badDraft=false;
        try { (draft with { Device="Different" }).Validate(); } catch (InvalidDataException) { badDraft=true; }
        T(badDraft, "reject profile from another queue");
        MapStripChecks.Run(T);
        DocumentChecks.Run(T);
        AutomationChecks.Run(T);
        CatalogChecks.Run(T);
        return new { passed = tests.Count, tests };
    }
}
