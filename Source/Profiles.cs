using System.Text.Json.Serialization;

namespace Audion.Print;

public record Colour(string Profile = "Драйвер", int Brightness = 15, bool Gloss = false, string? Icc = null)
{
    public static readonly string[] Names = ["Драйвер", "Исходный", "sRGB", "Adobe RGB (1998)", "CMYK", "CMYK · FOGRA39", "CMYK · FOGRA27", "Свой ICC"];
    public void Validate()
    {
        if (!Names.Contains(Profile) || Brightness is < -100 or > 100)
            throw new ArgumentException("Проверьте профиль и яркость.");
        if (Profile == "Свой ICC" && (string.IsNullOrWhiteSpace(Icc) ||
            Path.GetExtension(Icc).ToLowerInvariant() is not (".icc" or ".icm")))
            throw new ArgumentException("Для своего профиля укажите путь к ICC или ICM.");
    }
}
public record Colours
{
    public Colour Left { get; init; } = new();
    public Colour Right { get; init; } = new();
    public Colour Kyocera { get; init; } = new(Brightness: 0);
    public Colour For(string device) => device == "L" ? Left : Right;
}

// A roll is a separate physical stock on a specific machine. The slot number is
// not inferred from its width. LeftMm is the usable balance after the reserve.
public record Roll(int Width, decimal? LeftMm = null, decimal? MaxCut = null, string Device = "R",
    string Paper = "Бумага с покрытием", bool Enabled = true, int LengthM = 45, decimal? PrinterM = null, string? DriverPaper = null, decimal? MeasuredMm = null, bool Maximize = false, int? SlotNumber = null, DateTime? MeasuredAt = null, decimal MarginsMm = 10.08m, decimal? LeftMarginMm = null)
{
    // Standard HP forms Arch D, E and E1. Width is floored to whole mm, never rounded up.
    [JsonIgnore] public decimal? RightMarginMm => MarginsMm - LeftMarginMm;
    public static decimal Printable(decimal width, decimal margins)
    {
        decimal available=Math.Floor(width-margins);
        var ceiling=width switch {
            >=1042 and <=1092=>1056m, >=889 and <=939=>904m, >=585 and <=635=>599m,
            _=>available
        };
        return Math.Min(ceiling,available);
    }
    [JsonIgnore] public decimal WidthLimit => MeasuredMm is decimal width ? Printable(width,MarginsMm)
        : Math.Min(Width,Math.Floor(PhysicalWidth-MarginsMm));
    public decimal CapacityMm(decimal edge)=>WorkingWidth - 2*edge;
    [JsonIgnore] public decimal WorkingWidth => Maximize ? WidthLimit : Math.Min(Width, WidthLimit);
    public Roll WithoutMeasurement() => this with { MeasuredMm = null, Maximize = false, SlotNumber = null, MeasuredAt = null, MarginsMm = 10.08m, LeftMarginMm=null };
    [JsonIgnore] public decimal SettingM => PrinterM ?? (LengthM == 45 ? 43 : 30);
    [JsonIgnore] public decimal Limit => 1000 * Math.Min(SettingM, LengthM == 45 ? 43 : 30);
    [JsonIgnore] public string LengthLabel => $"{LengthM} ({SettingM:0.###}) м";
    [JsonIgnore] public string EffectivePaper => DriverPaper ?? DriverName(Paper);
    public const string Satin = "Фотобумага полуглянц./атласная";
    public static string DriverName(string paper) => paper switch { "Атласная фотобумага" => Satin, "Photo Matte Paper" or "Matte Photo Paper" => "Матовая фотобумага", _ => paper };
    public static readonly string[] DriverPapers = ["Как на рулоне", "Использовать настройки принтера", "Обычная бумага", "Бумага с покрытием", "Плотная бумага с покрытием", "Копировальная бумага HP", "Глянцевая фотобумага", Satin, "Матовая фотобумага", "Прозрачный диапозитив", "Материалы для просмотра с задней подсветкой"];
    public bool Matches(Roll other) => Paper == other.Paper && EffectivePaper == other.EffectivePaper;
    public static readonly string[] Papers = ["Бумага с покрытием", "Матовая фотобумага", "Глянцевая фотобумага", "Атласная фотобумага", "Обычная бумага"];
    public static Roll[] Standard() => [new(1050,Device:"L"),new(900,Device:"L",Enabled:false),new(595,Device:"L",Enabled:false),
        new(595),new(900),new(1050)];
    public static int Physical(int width) => width switch { 595 => 610, 900 => 914, 1050 => 1067, _ => throw new ArgumentException("Неизвестный рулон") };
    public int PhysicalWidth => Physical(Width);
    public string Id => Device + Width;
    [JsonIgnore] public string Stock => SlotNumber is int n ? $"{Id}#{n}" : Id;
    [JsonIgnore] public decimal Available => Math.Min(LeftMm ?? Limit, Limit);
    public void Validate()
    {
        if (Device is not ("L" or "R") || Width is not (595 or 900 or 1050))
            throw new ArgumentException("Проверьте позицию и ширину. Допустимы L/R и 595, 900, 1050 мм.");
        if (LeftMarginMm<0 || RightMarginMm<0 || MarginsMm is < 0 or > 100 || (Maximize || SlotNumber.HasValue) && MeasuredMm == null || SlotNumber is < 1 or > 3 || MeasuredMm is decimal w && Math.Abs(w - PhysicalWidth) > 25)
            throw new ArgumentException($"Проверь замер рулона {PhysicalWidth} мм.");
        if (LengthM is not (30 or 45) || SettingM <= 0 || SettingM > 1000 || LeftMm < 0 || LeftMm > LengthM * 1000 || MaxCut <= 0)
            throw new ArgumentException($"Проверьте длину и остаток рулона {Id}. Настройка плоттера должна быть положительной.");
        if (DriverPaper != null && !DriverPapers.Skip(1).Contains(DriverPaper)) throw new ArgumentException("Неизвестный тип бумаги в драйвере.");
        if (!Papers.Contains(Paper)) throw new ArgumentException("Неизвестный тип бумаги.");
    }
}

// Same cost defines both the displayed order and the branch-and-bound lower bound.
internal readonly record struct Cost(int Hits, int LongSolo, int Parts, int Switches, int Changes,
    decimal Effort, decimal Paper) : IComparable<Cost>
{
    public static Cost For(Variant v, bool solo)
    {
        // For comparable cuts prefer the horizontal joint below the title.
        // Score against the other axis without changing measured paper or time.
        var length = !v.Rotated && v.SeamMm <= 2000 ? Math.Min(2000,v.SeamMm*1.15m) : v.SeamMm;
        var extra = Math.Max(0, length - 1700);
        int risk = v.SeamMm>2200 ? 2 : solo && v.SeamMm>2000 ? 1 : 0;
        return new(v.HitsStamp ? 1 : 0, risk, v.Parts.Length, v.Switches, 0,
            length + extra * extra / 300, v.PaperArea);
    }
    public static Cost operator +(Cost x, Cost y) => new(x.Hits + y.Hits, x.LongSolo + y.LongSolo, x.Parts + y.Parts,
        x.Switches + y.Switches, x.Changes + y.Changes, x.Effort + y.Effort, x.Paper + y.Paper);
    public int CompareTo(Cost y) => (Hits, LongSolo, Parts, Switches, Changes, Effort, Paper)
        .CompareTo((y.Hits, y.LongSolo, y.Parts, y.Switches, y.Changes, y.Effort, y.Paper));
}