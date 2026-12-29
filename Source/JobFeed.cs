namespace Audion.Print;

// Per-report snapshot. Live polling must never silently retarget a saved print job.
public record JobFeed(string? Queue, HpMedia? Media, string? PaperMode, string? Quality=null)
{
    public string Resolve(string actual) => PaperMode is null or "Как на рулоне" ? Roll.DriverName(actual) : PaperMode;

    public Roll? Bind(Request req)
    {
        if (PaperMode != null && !Roll.DriverPapers.Contains(PaperMode))
            throw new ArgumentException("Неизвестный режим бумаги задания.");
        if(Quality!=null) PlotQuality.Code(Quality,Resolve(Media?.Paper??""));
        if (Queue == null && Media == null) return null;
        if (Queue is not ("HP 7100 L" or "HP 7100 R") || Media is not { Slot: >= 1 and <= 3, MaxMm: > 0, Metres: >= 0 and <= 45, MarginsMm: >= 0 and <= 100 })
            throw new ArgumentException("Обнови показания и выбери гнездо с подтверждённым остатком.");
        var stock = req.Rolls.SingleOrDefault(r => req.Queue(r.Device) == Queue && Math.Abs(r.PhysicalWidth - Media.WidthMm) < 25);
        if (stock == null || !stock.Enabled || req.Target is "L" or "R" && req.Target != stock.Device)
            throw new ArgumentException($"Включи рулон {Queue} № {Media.Slot} в плане или измени подачу листа.");
        var remaining = Media.Metres.Value * 1000;
        if (stock.SlotNumber == null && stock.LeftMm.HasValue && stock.Paper == Media.Paper)
            remaining = Math.Min(stock.LeftMm.Value, remaining);
        if (stock.SlotNumber == Media.Slot && stock.LeftMm.HasValue) remaining = Math.Min(stock.LeftMm.Value, remaining);
        if (string.IsNullOrWhiteSpace(Media.Paper)) throw new ArgumentException("Неизвестная бумага.");
        return stock with { MeasuredMm = Media.WidthMm, MarginsMm = Media.MarginsMm.Value, LeftMarginMm=Media.LeftMarginMm, SlotNumber = Media.Slot,
            LeftMm = remaining, Paper = Media.Paper, MeasuredAt = null };
    }

    public static Roll[] Stocks(Request req)
    {
        var available = req.Rolls.Where(r => r.Enabled && (req.Target is "auto" or "both" || req.Target == r.Device)).ToList();
        if (req.Feeds == null || req.Feeds.Values.Any(f => f == null)) throw new ArgumentException("Проверь назначения подачи.");
        var assigned = req.Feeds.Values.Select(f => f.Bind(req)).OfType<Roll>();
        foreach (var group in assigned.GroupBy(r => (r.Device, r.SlotNumber)))
        {
            var stock = group.First();
            if (group.Any(r => r.Id != stock.Id || r.Paper != stock.Paper || r.MeasuredMm != stock.MeasuredMm || r.MarginsMm!=stock.MarginsMm || r.LeftMarginMm!=stock.LeftMarginMm))
                throw new ArgumentException("В одном гнезде разные замеры. Обнови назначение рулона.");
            available.RemoveAll(r => r.Id == stock.Id && (r.SlotNumber == null || r.SlotNumber == stock.SlotNumber));
            available.Add(stock with { LeftMm = group.Min(r => r.LeftMm) });
        }
        return available.ToArray();
    }

    public static Roll[] ForSheet(Request req, string id)
    {
        var feed = req.Feeds.GetValueOrDefault(id);
        var bound = feed?.Bind(req);
        var stocks = req.Active;
        var choices = bound == null ? stocks.GroupBy(r => r.Id).Select(g => g.OrderByDescending(r => r.Available).First())
            : stocks.Where(r => r.Stock == bound.Stock);
        return choices.Select(r => feed?.PaperMode == null ? r : r with { DriverPaper = feed.Resolve(r.Paper) })
            .OrderBy(r => r.Width).ToArray();
    }
}