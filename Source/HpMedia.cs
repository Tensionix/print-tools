using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;

namespace Audion.Print;

public record HpMedia(int Slot, decimal WidthMm, string Paper, decimal? Metres, bool Precise, decimal? MarginsMm = null, bool Low = false, bool Active = false, decimal? LeftMarginMm = null)
{
    public decimal? RightMarginMm => MarginsMm - LeftMarginMm;
    public decimal? MaxMm => Precise && MarginsMm is >=0 and <=100 && !(LeftMarginMm<0 || RightMarginMm<0)
        ? Roll.Printable(WidthMm,MarginsMm.Value) : null;
    public decimal? PairMm=>2*MaxMm;
    public string Remaining => Metres is decimal m ? (Low ? "≈" : "") + (m > 0 && m < .01m ? "< 0,01" : m.ToString("0.00")) + " м" : Low ? "Мало" : "—";
    public string Label => $"№ {Slot}   ·   ≈{WidthMm:0} мм   ·   " + (MaxMm == null ? "предел —" : $"до {MaxMm} мм") + "  ·  " + Remaining;
    public static HpMedia? Preferred(IEnumerable<HpMedia> candidates, int width, string paper, decimal printable, decimal lengthM) =>
        candidates.Where(r => Math.Abs(r.WidthMm - width) < 25 && r.Paper == paper && r.MaxMm >= printable &&
            !r.Low && r.Metres > 0 && r.Metres >= lengthM)
            .OrderByDescending(r => r.Metres).ThenBy(r => r.Slot).FirstOrDefault();
    public HpMedia WithSensor(decimal? width, decimal? lengthMm)
    {
        if (width is not decimal w || Math.Abs(w - WidthMm) > .55m) return this;
        decimal? reported = Metres;
        if (Low && lengthMm is >= 0 and <= 5000) reported = lengthMm / 1000;
        return this with { WidthMm = w, Precise = true, Metres = reported };
    }
    static string PaperName(string input) => input switch
    {
        "Coated Paper" => "Бумага с покрытием",
        "Heavyweight Coated Paper" => "Плотная бумага с покрытием",
        "Matte Photo Paper" or "Photo Matte Paper" => "Матовая фотобумага",
        "Glossy Photo Paper" => "Глянцевая фотобумага",
        "Satin Photo Paper" or "Semi-Gloss/Satin Photo Paper" => "Атласная фотобумага",
        "HP Natural Tracing Paper" => "Копировальная бумага HP",
        "Transparent Clear Film" => "Прозрачный диапозитив",
        "Backlit Material" => "Материалы для просмотра с задней подсветкой",
        "Plain Paper" => "Обычная бумага",
        "" => "Тип не указан",
        _ => input
    };
    public static decimal? FromUnits(int unit, int value) => value <= 0 ? null : unit switch { 3 => value * .00254m, 4 => value * .001m, _ => null };
    public static HpMedia[] Parse(string html)
    {
        var rows = new List<HpMedia>();
        foreach (Match row in Regex.Matches(html, @"(?is)<tr\b[^>]*>(.*?)</tr>", RegexOptions.None, TimeSpan.FromSeconds(1)))
        {
            var cells = Regex.Matches(row.Groups[1].Value, @"(?is)<td\b[^>]*>(.*?)</td>").Select(c => WebUtility.HtmlDecode(Regex.Replace(c.Groups[1].Value, "<[^>]*>", "")).Trim()).ToArray();
            if (cells.Length != 5 || !Regex.IsMatch(cells[0], @"^Roll [1-3]$") || !cells[3].EndsWith(" mm")) continue;
            if (!decimal.TryParse(cells[3][..^3], NumberStyles.Number, CultureInfo.InvariantCulture, out var width)) continue;
            decimal? length = cells[4].EndsWith(" m") && decimal.TryParse(cells[4][..^2], NumberStyles.Number, CultureInfo.InvariantCulture, out var amount) ? amount : null;
            rows.Add(new(cells[0][^1] - '0', width, PaperName(cells[2]), length, false, Low: cells[4].Equals("Low", StringComparison.OrdinalIgnoreCase), Active: cells[1].Equals("Active", StringComparison.OrdinalIgnoreCase)));
        }
        return rows.OrderBy(x => x.Slot).DistinctBy(x => x.Slot).ToArray();
    }
    public static async Task<HpMedia[]> Read(QueueInfo q)
    {
        if (!q.Active || !q.Driver.Contains("HP DesignJet", StringComparison.OrdinalIgnoreCase) || !IPAddress.TryParse(q.Ip, out var ip)) return [];
        using var client = new HttpClient(new HttpClientHandler { UseProxy = false, UseCookies = false, AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(10) };
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("en-US");
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AudionPrintTools/0.2");
        // A disconnected slot may retain its previous MIB readings. Only accept rows also listed by the device.
        var rolls = Parse(await client.GetStringAsync($"http://{ip}/hp/device/webAccess/index.htm?content=supplies"));
        await Task.Run(() =>
        {
            if (!OperatingSystem.IsWindows()) return;
            try
            {
                var type = Type.GetTypeFromProgID("OlePrn.OleSNMP");
                if (type == null) return;
                dynamic snmp = Activator.CreateInstance(type)!;
                try
                {
                    snmp.Open(ip.ToString(), "public", 1, 500);
                    for (int i = 0; i < rolls.Length; i++)
                    {
                        var r = rolls[i];
                        string Item(int col) => Convert.ToString(snmp.Get($".1.3.6.1.2.1.43.8.2.1.{col}.1.{r.Slot}")) ?? "";
                        if (Item(13) != $"Roll{r.Slot}") continue;
                        int unit = int.Parse(Item(3));
                        var width = FromUnits(unit, int.Parse(Item(7)));
                        decimal? length = null;
                        if (r.Low && int.TryParse(Item(6), out var value)) length = FromUnits(unit, value);
                        rolls[i] = r.WithSensor(width, length);
                    }
                }
                finally { snmp.Close(); }
            }
            catch (Exception) {/* Coarse web readings remain informational only. */}
        });
        if (rolls.Any(x => x.Precise))
        {
            await Task.Run(() =>
            {
                var driver = Probe.Inspect(q.Name);
                foreach (var nominal in new[] { 610, 914, 1067 })
                {
                    var matches = rolls.Where(x => x.Precise && Math.Abs(x.WidthMm - nominal) < 25).ToArray();
                    if (matches.Length == 0) continue;
                    try
                    {
                        var margins = driver.StandardMargins(nominal);
                        foreach (var sample in matches) rolls[Array.IndexOf(rolls, sample)] = sample with { MarginsMm = margins.Left + margins.Right, LeftMarginMm = margins.Left };
                    }
                    catch (Exception) {/* No automatic maximum without verified standard margins. */}
                }
            });
        }
        return rolls;
    }
}