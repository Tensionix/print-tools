namespace Audion.Print;

// Paper geometry is per cut. Overlap is already included in each strip's image width.
public sealed record CutWidth(int Number,string Stock,decimal ImageMm,decimal EdgeMm,decimal MarginsMm,
    decimal? LeftMarginMm,decimal? RightMarginMm,decimal RollMm,bool Measured,decimal WorkingMm)
{
    public decimal RequiredMm=>ImageMm+2*EdgeMm+MarginsMm;
    public decimal CapacityMm=>WorkingMm-2*EdgeMm;
    public decimal SpareMm=>CapacityMm-ImageMm;
    // Width occupied by the strip, independent of ink density within the drawing.
    public decimal WidthPercent=>CapacityMm>0 ? 100*ImageMm/CapacityMm : 0;
    internal string WidthLabel=>WidthPercent is >0 and <1 ? "<1%" : $"{Math.Floor(WidthPercent):0}%";
    public bool Fits=>ImageMm>0 && SpareMm>=0 && RequiredMm<=RollMm;
    // Only an estimate: one-sided alignment, before any driver centring or rotation.
    public decimal TrimIfLeftAlignedMm=>Math.Max(0,RollMm-(LeftMarginMm??MarginsMm/2)-EdgeMm-ImageMm);
    public string Explain(bool joining=false)
    {
        string margins=LeftMarginMm is decimal l && RightMarginMm is decimal r
            ? $"слева {l:0.##}, справа {r:0.##}" : $"вместе {MarginsMm:0.##}";
        string trim=joining?$"\nЕсли прижать к левому полю, справа останется ≈{Math.Round(TrimIfLeftAlignedMm):0} мм."+
            (LeftMarginMm==null?" Приняты равные поля.":"")+
            "\nДля линейки удобно оставить 20–40 мм с одной стороны. При центрировании край изменится.":"";
        return $"Полоса {Number} · {Stock}\nПоля драйвера · {margins} мм\n"+
            $"Изображение {ImageMm:0.###} + поля {MarginsMm:0.##} + запас 2 × {EdgeMm:0.###} = {RequiredMm:0.###} мм\n"+
            $"Рулон · {RollMm:0.###} мм ({(Measured?"по замеру":"номинал, без замера")})\n"+
            $"Под изображение {CapacityMm:0.###} мм · свободно {SpareMm:0.###} мм\n"+
            $"Занято по ширине {WidthLabel} (округление вниз). Плотность заливки внутри чертежа не оценивается."+trim;
    }
}
public sealed record WidthReview(string Id,int Copy,decimal AcrossMm,decimal OverlapMm,CutWidth[] Cuts)
{
    public decimal UsefulMm=>Cuts.Sum(c=>c.CapacityMm)-(Cuts.Length-1)*OverlapMm;
    public decimal SpareMm=>UsefulMm-AcrossMm;
    // Compare like for like: same stock, orientation and margins. A mixed layout
    // can have multiple possible two-roll alternatives, so it has no single deficit.
    public decimal? PairShortfallMm=>Cuts.Length==3 && Cuts.All(c=>c.Stock==Cuts[0].Stock)
        ? Math.Max(0,AcrossMm-(2*Cuts[0].CapacityMm-OverlapMm)) : null;
    public bool Measured=>Cuts.Length>0 && Cuts.All(c=>c.Measured);
    public bool Fits=>Cuts.Length>0 && Cuts.All(c=>c.Fits) && SpareMm>=0 &&
        Math.Abs(Cuts.Sum(c=>c.ImageMm)-(Cuts.Length-1)*OverlapMm-AcrossMm)<.0000001m;

    // An updated reading must not silently move a seam in an operator's saved plan.
    public static string? Recheck(Request req, Variant layout, IReadOnlyDictionary<string,HpMedia[]> live)
    {
        string? notice=null;
        for(int i=0;i<layout.Parts.Length;i++)
        {
            var part=layout.Parts[i];
            if(part.SlotNumber is not int slot) continue;
            var queue=req.Queue(part.Device);
            var roll=live.GetValueOrDefault(queue)?.FirstOrDefault(r=>r.Slot==slot);
            string prefix=$"{queue} № {slot}";
            if(roll?.MaxMm is not decimal current)
                notice??=$"{prefix} · текущая ширина не подтверждена. Обнови замер.";
            else if(part.Width+2*req.Edge>current)
                return $"{prefix} · полоса {i+1} с запасами требует {part.Width+2*req.Edge:0.###} мм, доступно {current:0} мм. Пересчитай раскладку.";
            else if(Math.Abs(roll.WidthMm-Roll.Physical(part.Roll))>=25)
                notice??=$"{prefix} · ширина рулона изменилась. Обнови замер.";
        }
        return notice;
    }

    public static WidthReview Measure(Selection selected,IReadOnlyDictionary<string,Roll> stocks,decimal edge,decimal overlap)
    {
        var v=selected.Layout;
        var cuts=v.Parts.Select((p,i)=>{
            var r=stocks[p.Stock];
            return new CutWidth(i+1,p.Stock,p.Width,edge,r.MarginsMm,r.LeftMarginMm,r.RightMarginMm,
                r.MeasuredMm??r.PhysicalWidth,r.MeasuredMm.HasValue,r.WorkingWidth);
        }).ToArray();
        return new(selected.Id,selected.Copy,v.Across,overlap,cuts);
    }
}