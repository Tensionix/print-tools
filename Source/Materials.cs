using System.Text.Json;

namespace Audion.Print;

public record Rate(decimal? Price = null, decimal? Pack = null, decimal? Quantity = null);
public record Charge(string Key, string Name, string Unit, decimal? Amount, decimal Pack, decimal? Price, bool Manual)
{
    public decimal? Sum => Amount == 0 ? 0 : Price * Amount / Pack;
}
public record Estimate(Charge[] Items)
{
    public decimal Known => Items.Sum(x => x.Sum ?? 0);
    public int Missing => Items.Count(x => x.Sum == null);
}
public record SupplyNeed(string Device, string Queue, int Width, int Physical, string Paper,
    decimal PlannedMm, decimal AdditionalMm, int NewRolls, string LengthLabel = "45 (43) м", string? DriverPaper = null)
{
    public string Message => $"{Queue}  ·  {Physical} мм  ·  {LengthLabel}  ·  {Paper}  ·  " +
        (DriverPaper == null ? "" : $"в драйвере «{DriverPaper}»  ·  ") +
        (NewRolls == 0 ? "запаса хватает" : $"подготовить {AdditionalMm / 1000:N3} м  ·  рулонов {NewRolls}");
}
public record RecordedLayout(Sheet[] Sheets, Selection[] Selected, Request Input)
{
    public static RecordedLayout Capture(Plan plan) => new(plan.Sheets.Select(x => x.Sheet).ToArray(), plan.Selected, plan.Input);
}
public record LogEntry(DateTime Date, string Project, Usage[] Rolls, Estimate Cost, int Copies, bool Actual, RecordedLayout? Layout = null);
public static class Materials
{
    public static SupplyNeed[] Required(Plan plan)
    {
        return plan.Usage.Where(u => u.Cuts > 0).Select(u =>
        {
            var roll = plan.Input.Active.Single(r => r.Width == u.Width && r.Device == u.Device && r.SlotNumber == u.SlotNumber);
            var groups = plan.Selected.Select(item => item.Layout.Parts.Where(p => p.Stock == roll.Stock).Select(p => p.Length).ToArray())
                .Where(g => g.Length > 0).SelectMany(g => g.Sum() <= roll.Limit ? new[] { g.Sum() } : g).OrderDescending();
            // Keep the strips of a copy together. Best fit is a feasible plan, not a claim of optimality.
            var free = new List<decimal> { roll.LeftMm == null ? 0 : roll.Available };
            decimal additional = 0;
            foreach (var need in groups)
            {
                int i = Enumerable.Range(0, free.Count).Where(k => free[k] >= need).OrderBy(k => k == 0 ? 0 : 1).ThenBy(k => free[k]).DefaultIfEmpty(-1).First();
                if (i < 0) { i = free.Count; free.Add(roll.Limit); }
                if (i != 0) additional += need;
                free[i] -= need;
            }
            return new SupplyNeed(u.Device, plan.Input.Queue(u.Device), u.Width, roll.PhysicalWidth, u.Paper, u.Used, additional, free.Count - 1, roll.LengthLabel, u.DriverPaper);
        }).ToArray();
    }
    public static Estimate EstimateFor(Usage[] usage, Dictionary<string, Rate> rates)
    {
        var items = new List<Charge>();
        void Add(string key, string title, string unit, decimal pack, decimal? measured = null)
        {
            var rate = rates.GetValueOrDefault(key) ?? new Rate();
            var amount = measured ?? rate.Quantity;
            if (rate.Price < 0 || amount < 0 || rate.Pack <= 0 || rate.Pack > 10000000 || rate.Price > 1000000000 || amount > 1000000000
              || unit == "лист." && amount != null && amount != decimal.Truncate(amount.Value))
                throw new ArgumentException("Проверьте значения для «" + title + "».");
            items.Add(new(key, title, unit, amount, measured.HasValue ? pack : rate.Pack ?? pack, rate.Price, !measured.HasValue));
        }
        foreach (var g in usage.Where(u => u.Cuts > 0).GroupBy(u => (u.Width, u.Paper, u.LengthM)))
        {
            string key = $"{g.Key.Width}/{g.Key.Paper}" + (g.Key.LengthM == 45 ? "" : "/30");
            Add(key, $"{Roll.Physical(g.Key.Width)} мм · {g.Key.LengthM} м · {g.Key.Paper}", "м", g.Key.LengthM == 45 ? 43 : 30, g.Sum(u => u.Used) / 1000);
        }
        Add("ink", "Чернила", "мл", 1);
        Add("toner", "Тонер", "г", 1);
        Add("a4", "Бумага A4", "лист.", 500);
        Add("a3", "Бумага A3", "лист.", 500);
        Add("other", "Прочие затраты", "шт.", 1);
        return new(items.ToArray());
    }
    public static LogEntry[] Period(IEnumerable<LogEntry> entries, DateTime from, DateTime until, bool actual)
    {
        if (from.Date > until.Date) throw new ArgumentException("Проверьте порядок дат.");
        return entries.Where(e => e.Actual == actual && e.Date.Date >= from.Date && e.Date.Date <= until.Date)
            .OrderByDescending(e => e.Date).ToArray();
    }
    public static string Store => Path.Combine(Program.Local, "journal");
    static readonly JsonSerializerOptions Compact=new(Program.Json){WriteIndented=false};
    public static void Save<T>(string file, T data,bool compact=false)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var tmp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(data, compact?Compact:Program.Json));
        File.Move(tmp, file, true);
    }
    public static T Read<T>(string file, T fallback) => File.Exists(file) ?
        JsonSerializer.Deserialize<T>(File.ReadAllText(file), Program.Json) ?? fallback : fallback;
}