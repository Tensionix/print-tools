namespace Audion.Print;

public record Pin(string Key, decimal[]? Centres = null, bool FillFirst = false);
public record Request
{
    public string[] Files { get; init; } = [];
    public string[]? ReportIds { get; init; }
    public int Copies { get; init; } = 1;
    public PresetIntent? Profile { get; init; }
    public const int DefaultOverlap = 0;
    public decimal Overlap { get; init; } = DefaultOverlap;
    public decimal Edge { get; init; }
    public decimal Feed { get; init; }
    public Roll[] Rolls { get; init; } = Roll.Standard();
    public string Left { get; init; } = "HP 7100 L";
    public string Right { get; init; } = "HP 7100 R";
    public string Target { get; init; } = "auto";
    public bool Replenish { get; init; }
    public Dictionary<string, Rate> Expenses { get; init; } = new();
    public string Queue(string side) => side == "L" ? Left : Right;
    public string Crew { get; init; } = "solo";
    public Colours Colour { get; init; } = new();
    public Dictionary<string, JobFeed> Feeds { get; init; } = new();
    [System.Text.Json.Serialization.JsonIgnore] public Roll[] Active => JobFeed.Stocks(this);
    public string Mode { get; init; } = "scale";
    public string Rotation { get; init; } = "auto";
    public int FitWidth { get; init; } = 1050;
    public Dictionary<string, Pin> Pins { get; init; } = new();
}
public record Strip(int Roll, decimal Start, decimal End, decimal Length, string Device = "R", int? SlotNumber = null, string? PaperMode = null)
{
    public string Stock => Device + Roll + (SlotNumber == null ? "" : "#" + SlotNumber);
    public decimal Width => End - Start;
}
public record Variant(string Key, bool Rotated, decimal Scale, decimal Across, decimal Along,
                      Strip[] Parts, decimal[] Centres, bool HitsStamp)
{
    public decimal Total => Parts.Sum(s => s.Length);
    public decimal SeamMm => Parts.Length > 1 ? Along : 0;
    public int Switches => Parts.Zip(Parts.Skip(1)).Sum(t => t.First.Stock == t.Second.Stock ? 0 : t.First.Device == t.Second.Device ? 1 : 2);
    public string Devices => string.Join("/", Parts.Select(t => t.Device).Distinct());
    public decimal PaperArea => Parts.Sum(p => p.Length * Roll.Physical(p.Roll));
    public decimal UsefulArea => Parts.Sum(s => s.Length * s.Roll);
    public string Label => string.Join(" + ", Parts.Select(p => p.Roll));
}
public record Selection(string Id, int Copy, Variant Layout);
public record Usage(int Width, int Cuts, decimal Used, decimal? Remaining, string StockSource, string Device = "R", string Paper = "Бумага с покрытием", int LengthM = 45, decimal? PrinterM = null, string? DriverPaper = null, int? SlotNumber = null)
{
    public decimal AreaM2 => Used * Roll.Physical(Width) / 1000000;
    public decimal? MeanMetres => Cuts == 0 ? null : Math.Round(Used / (1000 * Cuts), 1, MidpointRounding.AwayFromZero);
}
public record Analysis(Sheet Sheet, Variant[] Choices);
public record Plan(Request Input, Analysis[] Sheets, Selection[] Selected, Usage[] Usage,
                   string[] Warnings, bool Limited)
{
    public int Schema => 2;
    public SupplyNeed[] Prepare => Materials.Required(this);
    public Estimate? Estimate => Fits ? Materials.EstimateFor(Usage, Input.Expenses) : null;
    public int LongPairs => Sheets.Count(s => !s.Choices.Any(v => v.Parts.Length == 1) &&
        s.Choices.Any(v => v.Parts.Length == 2 && v.SeamMm > 2000 && v.Switches == 0 && !v.HitsStamp) &&
        !s.Choices.Any(v => v.Parts.Length == 2 && v.SeamMm <= 2000 && !v.HitsStamp));
    public bool SuggestHelper => Input.Crew == "solo" && LongPairs >= Sheets.Length * .8m;
    public bool CalculationOnly => true;
    public WidthReview[] WidthChecks
    {
        get
        {
            var stocks=Input.Active.ToDictionary(r=>r.Stock);
            return Selected.Select(s=>WidthReview.Measure(s,stocks,Input.Edge,Input.Overlap)).ToArray();
        }
    }
    public bool Fits => Selected.Length > 0;
    public bool StockConfirmed => Fits && Prepare.All(n => n.NewRolls == 0);
}
public record Capacity(int Sets, bool Exact, int Limit)
{
    public string Summary => $"По остаткам помещается {(Exact ? "" : "не менее ")}{Sets} полн. компл." +
        (Exact ? "" : $"  ·  ограниченный поиск, до {Limit} комплектов");
}
public static class Layout
{
    public static void Validate(Request r)
    {
        if (r.Copies is < 1 or > 50 || r.Rolls is not { Length: >= 1 and <= 6 } || r.Rolls.Any(b => b == null) ||
            r.Active.Length == 0 || r.Rolls.Select(b => b.Id).Distinct().Count() != r.Rolls.Length)
            throw new ArgumentException("Выберите рулоны без повторов и от 1 до 50 экземпляров.");
        foreach (var roll in r.Rolls) roll.Validate();
        if (r.Active.Where(t => t.SlotNumber != null).GroupBy(t => (t.Device, t.SlotNumber)).Any(g => g.Count() > 1))
            throw new ArgumentException("Гнездо назначено на разные ширины.");
        if (string.IsNullOrWhiteSpace(r.Left) || string.IsNullOrWhiteSpace(r.Right) || string.Equals(r.Left, r.Right, StringComparison.OrdinalIgnoreCase) ||
            r.Target is not ("L" or "R" or "both" or "auto")) throw new ArgumentException("Задайте две разные очереди и допустимый способ распределения.");
        if (r.Active.Any(b => r.Queue(b.Device).Equals("HP 7100 L", StringComparison.OrdinalIgnoreCase) && b.Width == 595))
            throw new ArgumentException("На HP 7100 L доступны только 900 и 1050 мм.");
        if (r.Crew is not ("solo" or "pair")) throw new ArgumentException("Выберите склейку в одиночку или вдвоём.");
        r.Colour.Left.Validate(); r.Colour.Right.Validate(); r.Colour.Kyocera.Validate();
        if (r.Edge < 0 || r.Feed < 0 || r.Overlap < 0 || r.Active.Any(b => b.CapacityMm(r.Edge) <= r.Overlap))
            throw new ArgumentException("Проверьте нахлёст, боковые резервы и припуск подачи.");
        if (r.Mode is not ("scale" or "fit") || r.Rotation is not ("auto" or "0" or "90") || r.Pins == null)
            throw new ArgumentException("Неизвестный режим расчёта или поворот.");
        if (r.Mode == "fit" && !r.Active.Any(b => b.Width == r.FitWidth))
            throw new ArgumentException("Выберите активный рулон для вписывания.");
    }

    internal static string? WiderHint(Variant v,Request req)
    {
        if(v.Scale!=1 || v.Parts.Length<2 || v.Parts.Any(p=>p.Roll>=1050))return null;
        decimal pitch=1050-2*req.Edge-req.Overlap;
        if(pitch<=0)return null;
        int count=(int)Math.Ceiling((v.Across-req.Overlap)/pitch);
        if(count>=v.Parts.Length || count<1)return null;
        decimal width=(v.Across+(count-1)*req.Overlap)/count;
        return $"На рулоне 1067 мм по ширине поместится {count} × {width:0.##} мм. Проверь подачу, остаток и стыки.";
    }

    public static Variant[] Options(Sheet sheet, Request req)
    {
        var results = new List<Variant>();
        var rolls = JobFeed.ForSheet(req, sheet.Id);
        // Keep v1 keys for plans with distinct widths, qualify ambiguous rolls.
        string Token(Roll r) => rolls.Count(b => b.Width == r.Width) > 1 ? r.Id : r.Width.ToString();
        decimal o = req.Overlap;
        decimal Cap(Roll r) => r.CapacityMm(req.Edge);
        foreach (bool rot in new[] { false, true })
        {
            if (req.Rotation == (rot ? "0" : "90")) continue;
            var box = sheet.Bounds;
            decimal w = rot ? box.Height : box.Width, h = rot ? box.Width : box.Height;
            if (req.Mode == "fit")
            {
                foreach (var roll in rolls.Where(r => r.Width == req.FitWidth))
                {
                    decimal across = Math.Min(w, Cap(roll)), ratio = across / w;
                    decimal len = h * ratio;
                    if (len + req.Feed > roll.MaxCut || len + req.Feed > roll.Limit) continue;
                    results.Add(new((rot ? "90:" : "0:") + Token(roll), rot, ratio, across, len,
                        [new(roll.Width, 0, across, len + req.Feed, roll.Device, roll.SlotNumber, roll.EffectivePaper)], [], false));
                }
                continue;
            }
            // Search minimal sequences for each combination. Longer sequences with an
            // unnecessary roll cannot save material. All identical widths remain available.
            void Build(List<Roll> seq, decimal coverage)
            {
                if (coverage < w)
                {
                    if (seq.Count == 8) return;
                    foreach (var r in rolls)
                    {
                        if (h + req.Feed > r.MaxCut || h + req.Feed > r.Limit) continue;
                        if (seq.Count >= 4 && seq.Any(t => t != r)) continue;
                        if (seq.Count > 0 && (!seq[0].Matches(r) || seq[0].Device != r.Device)) continue;
                        if (seq.Count > 0 && seq[^1] != r && seq.Contains(r)) continue;
                        seq.Add(r);
                        Build(seq, coverage + Cap(r) - (seq.Count == 1 ? 0 : o));
                        seq.RemoveAt(seq.Count - 1);
                    }
                    return;
                }
                if (seq.Count > 1 && coverage - (seq.Min(Cap) - o) >= w) return;
                var key = (rot ? "90:" : "0:") + string.Join("+", seq.Select(Token));
                int n = seq.Count;
                decimal[] centres = new decimal[n - 1];
                // Balance widths where possible. For a mixed pair keep equal spare
                // space on each side. Small rolls never get a negative strip.
                req.Pins.TryGetValue(sheet.Id, out var pin);
                bool chosen = pin?.Key == key;
                if (chosen && pin!.FillFirst && pin.Centres != null) throw new ArgumentException("Выберите либо полные полосы, либо ручные стыки.");
                decimal slack = chosen && pin!.FillFirst ? 0 : coverage - w;
                decimal start = 0;
                for (int i = 0; i < n - 1; i++)
                {
                    decimal end = start + Cap(seq[i]) - slack / n;
                    centres[i] = end - o / 2;
                    start = end - o;
                }
                if (chosen && pin!.Centres != null)
                    centres = pin.Centres;
                if (centres.Length != n - 1 || centres.Zip(centres.Skip(1)).Any(t => t.Second <= t.First)) throw new ArgumentException("Неверное количество стыков");
                var parts = new Strip[n];
                for (int i = 0; i < n; i++)
                {
                    decimal a = i == 0 ? 0 : centres[i - 1] - o / 2, b = i == n - 1 ? w : centres[i] + o / 2;
                    if (b - a > Cap(seq[i]) || b <= a || a < 0 || b > w || n > 1 && b - a <= o)
                        throw new ArgumentException($"Полоса {i+1} · ширина {b-a:0.###} мм, доступно {Cap(seq[i]):0.###} мм. Проверь стык, поля и нахлёст.");
                    parts[i] = new(seq[i].Width, a, b, h + req.Feed, seq[i].Device, seq[i].SlotNumber, seq[i].EffectivePaper);
                }
                bool hit = false;
                if (sheet.Stamp is { } stamp)
                {
                    decimal left = rot ? box.Bottom - stamp.Bottom : stamp.X - box.X;
                    decimal right = rot ? box.Bottom - stamp.Y : stamp.Right - box.X;
                    hit = centres.Any(c => c - o / 2 <= right && c + o / 2 >= left);
                }
                results.Add(new(key, rot, 1, w, h, parts, centres, hit));
            }
            Build([], 0);
        }
        return results.OrderBy(v => Cost.For(v, req.Crew == "solo")).ThenBy(v => v.Parts.Length>1 ? !v.Rotated : v.Rotated).ThenBy(v => v.Key, StringComparer.Ordinal).ToArray();
    }

    public static (decimal Min, decimal Max) SeamRange(Variant v, int index, Request r)
    {
        var a = v.Parts[index]; var b = v.Parts[index + 1];
        decimal half = r.Overlap / 2;
        return (Math.Max(a.Start + half + .001m, b.End - (r.Active.Single(t => t.Stock == b.Stock).CapacityMm(r.Edge)) + half),
                Math.Min(b.End - half - .001m, a.Start + r.Active.Single(t => t.Stock == a.Stock).CapacityMm(r.Edge) - half));
    }
    // The operator enters strip widths, including overlap, not seam coordinates.
    public static decimal DragSeam(Variant v, int index, Request r, decimal desired, bool snap)
    {
        var range = SeamRange(v, index, r);
        if (range.Min > range.Max) return v.Centres[index];
        if (!snap) return Math.Clamp(Math.Round(desired, 1), range.Min, range.Max);
        decimal origin = v.Parts[index].Start - r.Overlap / 2;
        decimal first = Math.Ceiling((range.Min - origin) / 50), last = Math.Floor((range.Max - origin) / 50);
        if (first > last) return v.Centres[index];
        return origin + 50 * Math.Clamp(Math.Round((desired - origin) / 50, MidpointRounding.AwayFromZero), first, last);
    }
    public static Capacity HowMany(Request req, Sheet[] sheets)
    {
        Validate(req);
        if (sheets.Length == 0) throw new ArgumentException("Нет листов");
        if (sheets.Any(s => JobFeed.ForSheet(req, s.Id).Any(r => r.LeftMm == null)))
            throw new ArgumentException("Укажите остаток для каждого включённого рулона в метрах или снимите его отметку.");
        int limit = Math.Min(50, 200 / sheets.Length), lo = 0, hi = limit;
        bool uncertain = false;
        while (lo < hi)
        {
            int test = (lo + hi + 1) / 2;
            var result = Solve(req with { Copies = test, Replenish = false }, sheets, true);
            if (result.Fits) lo = test;
            else { hi = test - 1; uncertain |= result.Limited; }
        }
        // Only a maximum over generated choices is claimed.
        if (req.Mode == "scale" && sheets.Any(s => Math.Max(s.Bounds.Width, s.Bounds.Height) >
            4 * (req.Active.Min(t => t.WorkingWidth) - 2 * req.Edge - req.Overlap))) uncertain = true;
        return new(lo, !uncertain && lo < limit, limit);
    }
    public static Plan Solve(Request req, Sheet[] sheets, bool firstFit = false)
    {
        Validate(req);
        if (sheets.Length == 0 || sheets.Length * req.Copies > 200)
            throw new ArgumentException("Выберите от 1 до 200 отчётов с учётом тиража.");
        if (sheets.Select(s => s.Id).Distinct().Count() != sheets.Length)
            throw new ArgumentException("Одинаковые отчёты в списке. Задайте количество экземпляров.");
        var warnings = sheets.SelectMany(s => s.Notes.Select(n => s.Name + " · " + n)).ToList();
        var analyses = sheets.Select(s => new Analysis(s, Options(s, req))).ToArray();
        var pending = new List<(string id, int copy, Variant[] options)>();
        foreach (var a in analyses)
        {
            var opts = a.Choices;
            if (req.Pins.TryGetValue(a.Sheet.Id, out var pin)) opts = opts.Where(v => v.Key == pin.Key).ToArray();
            // Equal consumption for permutations. Retain the first, avoiding the stamp.
            opts = opts.DistinctBy(o => (o.Rotated, string.Join(",", o.Parts.Select(p => p.Stock).Order()))).ToArray();
            if (req.Mode == "scale" && (a.Sheet.Bounds.Width > 4 * (req.Active.Min(t => t.WorkingWidth) - 2 * req.Edge - req.Overlap)
                 || a.Sheet.Bounds.Height > 4 * (req.Active.Min(t => t.WorkingWidth) - 2 * req.Edge - req.Overlap)))
                warnings.Add("Ограничение поиска на лист — до 4 смешанных или 8 одинаковых полос.");
            if (opts.Length == 0) warnings.Add(a.Sheet.Name + " · нет допустимой раскладки. Проверьте рулоны, длину и фиксацию.");
            pending.Add((a.Sheet.Id, 1, opts));
        }
        if (req.Pins.Keys.Concat(req.Feeds.Keys).Except(sheets.Select(s => s.Id)).Any())
            throw new InvalidDataException("Состав отчётов изменился. Обновите фиксации.");
        var rolls = req.Active;
        foreach (var r in rolls.Where(r => r.LeftMm > r.Limit || r.SettingM > r.LengthM))
            warnings.Add($"{r.Id} · {r.LengthLabel}. В расчёте до {r.Limit / 1000:0.###} м на рулон.");
        foreach (var roll in rolls.Where(t => t.MeasuredMm != null))
            warnings.Add($"{roll.Id} · замер ≈{roll.MeasuredMm:0} мм · расчёт {roll.WorkingWidth:0.#} мм. Проверь формат драйвера и повтори замер после смены рулона.");
        var jobs = pending.OrderBy(t => t.options.Length).ToArray();
        var index = rolls.Select((r, i) => (r.Stock, i)).ToDictionary(t => t.Stock, t => t.i);
        var fixedStocks = req.Feeds.Values.Select(f => f.Bind(req)?.Stock).OfType<string>().ToHashSet();
        var used = new decimal[rolls.Length];
        var current = new Selection[jobs.Length];
        var spare = new Variant?[jobs.Length];
        bool allowSplit = false, allowNew = false, knownOnly = true;
        Selection[] best = [];
        int visited = 0;
        bool routeBoth = req.Target == "both" && jobs.Length > 1;
        decimal bestBalance = decimal.MaxValue;
        decimal[] load = [0, 0];
        var bound = new Cost[jobs.Length + 1];
        Cost? score = null;
        bool limited = false;
        var costs = analyses.SelectMany(s => s.Choices).ToDictionary(v => v, v => Cost.For(v, req.Crew == "solo"));
        for (int i = jobs.Length - 1; i >= 0; i--)
            if (jobs[i].options.Length > 0) bound[i] = bound[i + 1] + costs[jobs[i].options[0]];
        void Search(int pos, Cost cost)
        {
            if (++visited > 75000) { limited = true; return; }
            if (score.HasValue && routeBoth && ((cost + bound[pos]) with { Paper = 0 }).CompareTo(score.Value with { Paper = 0 }) > 0) return;
            if (score.HasValue && !routeBoth && (cost + bound[pos]).CompareTo(score.Value) >= 0) return;
            if (pos == jobs.Length)
            {
                if (routeBoth && load.Any(v => v == 0)) return;
                decimal delta = Math.Abs(load[0] - load[1]);
                if (score.HasValue)
                {
                    var previous = score.Value;
                    int compare = (cost with { Paper = 0 }).CompareTo(previous with { Paper = 0 });
                    if (compare > 0 || compare == 0 && (routeBoth ? (delta > bestBalance || delta == bestBalance && cost.Paper >= previous.Paper) : cost.Paper >= previous.Paper)) return;
                }
                best = current.SelectMany((item, k) => Enumerable.Range(1, req.Copies).Select(copy => new Selection(item.Id, copy, copy <= item.Copy ? item.Layout : spare[k]!))).ToArray();
                score = cost; bestBalance = delta;
                return;
            }
            var job = jobs[pos];
            for (int option = 0; option < job.options.Length; option++)
            {
                var v = job.options[option];
                var side = v.Parts[0].Device == "L" ? 0 : 1;
                bool Reserve(Variant choice, int qty)
                {
                    bool ok = true;
                    foreach (var part in choice.Parts)
                    {
                        int i = index[part.Stock];
                        used[i] += part.Length * qty;
                        if (knownOnly && rolls[i].LeftMm == null || (!allowNew || fixedStocks.Contains(part.Stock)) && used[i] > rolls[i].Available) ok = false;
                    }
                    return ok;
                }
                void Assign(int count, Variant? rest)
                {
                    int other = req.Copies - count;
                    bool ok = Reserve(v, count);
                    if (rest != null) ok &= Reserve(rest, other);
                    if (ok)
                    {
                        current[pos] = new(job.id, count, v);
                        spare[pos] = rest;
                        load[side] += v.Total * count;
                        load[1 - side] += v.Total * other;
                        var next = cost + costs[v];
                        if (other > 0) next = next with { Changes = next.Changes + 1 };
                        Search(pos + 1, next);
                        load[side] -= v.Total * count;
                        load[1 - side] -= v.Total * other;
                    }
                    Reserve(v, -count);
                    if (rest != null) Reserve(rest, -other);
                }
                Assign(req.Copies, null);
                if (allowSplit && !limited && side == 0 && req.Copies > 1 && v.Switches == 0)
                {
                    var second = job.options.FirstOrDefault(t => t.Devices == "R" && t.Label == v.Label && t.Rotated == v.Rotated && t.Scale == v.Scale && t.Centres.SequenceEqual(v.Centres));
                    if (second != null && req.Colour.Left == req.Colour.Right &&
                        v.Parts[0].PaperMode == second.Parts[0].PaperMode && rolls[index[v.Parts[0].Stock]].Paper == rolls[index[second.Parts[0].Stock]].Paper)
                        for (int count = req.Copies - 1; count > 0 && !limited; count--) Assign(count, second);
                }
                if (limited || !routeBoth && score == bound[0] || firstFit && best.Length > 0) break;
            }
        }
        if (jobs.All(j => j.options.Length > 0))
        {
            // Try confirmed stock first. Split a run only when complete runs cannot fit.
            void Attempt(bool known, bool split, bool refill)
            {
                if (best.Length != 0 || limited) return;
                knownOnly = known; allowSplit = split; allowNew = refill;
                var supply = rolls.Where(r => !known || r.LeftMm.HasValue).Sum(r => r.Available);
                if (!refill && supply < req.Copies * jobs.Sum(j => j.options.Min(o => o.Total))) return;
                Search(0, default);
            }
            Attempt(true, false, false);
            if (req.Copies > 1 && rolls.Select(r => r.Device).Distinct().Count() > 1) Attempt(true, true, false);
            if (rolls.Any(r => r.LeftMm == null)) Attempt(false, false, false);
            if (req.Replenish) Attempt(false, false, true);
        }
        if (limited) warnings.Add("Достигнут лимит поиска. Оптимальность не подтверждена.");
        if (best.Length == 0 && !limited)
        {
            warnings.Add("Тираж не размещён. Проверьте остатки и ограничения.");
            if (jobs.All(j => j.options.Length > 0))
                foreach (var roll in rolls.Where(r => r.LeftMm != null))
                {
                    decimal minimum = req.Copies * jobs.Sum(j => j.options.Min(o => o.Parts.Where(p => p.Stock == roll.Stock).Sum(p => p.Length)));
                    if (minimum > roll.Available) warnings.Insert(0, $"На {roll.Device} {roll.Width} мм не хватает минимум {(minimum - roll.Available) / 1000:N3} м.");
                }
        }
        if (limited && best.Length == 0) warnings.Add("Подходящий вариант пока не найден.");
        var parts = best.SelectMany(b => b.Layout.Parts).ToArray();
        var usage = rolls.Select(r =>
        {
            var cuts = parts.Where(p => p.Stock == r.Stock).ToArray();
            var mm = cuts.Sum(p => p.Length);
            return new Usage(r.Width, cuts.Length, mm, r.LeftMm == null ? null : Math.Max(0, r.Available - mm), r.LeftMm == null ? "unknown" : "manual", r.Device, r.Paper, r.LengthM, r.SettingM,
                cuts.Length == 0 ? r.DriverPaper : cuts.Select(p => p.PaperMode).Distinct().Count() > 1 ? "По заданиям" :
                    cuts[0].PaperMode == Roll.DriverName(r.Paper) ? null : cuts[0].PaperMode, r.SlotNumber);
        }).ToArray();
        if (usage.Any(u => u.Remaining == null && u.Cuts > 0)) warnings.Add("Остатки не указаны. Потребность рассчитана с нуля.");
        if (best.GroupBy(x => x.Id).Any(g => g.Select(x => x.Layout.Devices).Distinct().Count() > 1))
            warnings.Insert(0, "Чтобы не менять рулоны, тираж разделён по целым экземплярам.");
        else if (req.Target == "both" && sheets.Length == 1) warnings.Add("Все экземпляры одного листа остаются вместе на одном устройстве.");
        if (best.Any(c => c.Layout.HitsStamp)) warnings.Add("Стык задевает предполагаемый штамп.");
        if (best.Any(c => c.Layout.Scale != 1)) warnings.Add("Масштаб изображения изменится.");
        if (best.Any(x => x.Layout.Switches > 0)) warnings.Insert(0, "Разные рулоны на одном листе. Проверьте длину и совмещение.");
        foreach(var choice in best.DistinctBy(x=>x.Id))
            if(WiderHint(choice.Layout,req) is string hint)
                warnings.Add(analyses.First(x=>x.Sheet.Id==choice.Id).Sheet.Name+" · "+hint);
        var longest=best.Select(x=>x.Layout.SeamMm).DefaultIfEmpty().Max();
        if(longest>2200)warnings.Insert(0,"Стык длиннее 2200 мм. Проверь другой поворот, рулон или согласуй уменьшение масштаба.");
        else if(longest>2000)warnings.Insert(0,"Стык длиннее 2000 мм. Лучше склеивать вдвоём.");
        else if(longest>1700)warnings.Insert(0,"Стык длиннее комфортных 1700 мм. До 2000 мм можно склеить одному.");
        var plan = new Plan(req, analyses, best, usage, warnings.Distinct().ToArray(), limited);
        if(plan.WidthChecks.Any(x=>!x.Fits))
            throw new ArgumentException("Ширина полос с учётом полей превышает доступное место. Проверь рулон и стыки.");
        if (plan.SuggestHelper && best.Length > 0) plan = plan with { Warnings = [$"Длинная склейка в две полосы у {plan.LongPairs} из {analyses.Length} листов. Сравните режим «Вдвоём».", .. plan.Warnings] };
        return plan;
    }
}
