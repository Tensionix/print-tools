namespace Audion.Print;

// Only describes the operator's choices. This model cannot be submitted to the spooler.
public record PresetIntent(string Queue, string Driver, string Version, string Port, string Name);
internal record PrintDraft(string Device, string Format, string Media, PresetIntent? Profile,
    int Copies, string[] Files, Dictionary<string,string> Settings)
{
    public DocumentType Validate()
    {
        var fmt = DocumentType.All.FirstOrDefault(f=>f.Name==Format);
        if (fmt==null || fmt==DocumentType.Packed && Media!="roll" || string.IsNullOrWhiteSpace(Device) || Copies is <1 or >50 || Media is not ("disc" or "roll" or "sheet")
            || Files is not { Length: >0 } || Files.Any(p=>string.IsNullOrWhiteSpace(p) || !Path.IsPathFullyQualified(p) || !fmt.Accepts(p))
            || Settings==null || Settings.Any(p=>p.Value==null) || (Profile!=null && Profile.Queue!=Device))
            throw new InvalidDataException("Проверь формат, параметры и список документов в черновике.");
        return fmt;
    }
}
internal record PrinterOptions(Form[] Forms, Bin[] Bins, bool Duplex, bool Colour, string? Error = null, Dictionary<string,string[]>? Advanced=null, KyoceraPaper[]? Paper=null);
internal record DocumentType(string Name, string[] Extensions, string? Units = null)
{
    public bool Accepts(string path) => !Path.GetFileName(path).StartsWith("~$") &&
        Extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);
    public static readonly DocumentType[] Types =
    [
        new("MapInfo", [".wor"], "Отчёты"),
        new("PDF", [".pdf"], "Страницы"),
        new("Изображения", [".jpg",".jpeg",".png",".bmp",".tif",".tiff",".webp"]),
        new("Word", [".docx",".doc",".rtf"], "Страницы"),
        new("Excel", [".xlsx",".xls",".xlsm"], "Листы книги"),
        new("PowerPoint", [".pptx",".ppt",".ppsx"], "Слайды"),
        new("CorelDRAW", [".cdr"], "Страницы")
    ];
    public static readonly DocumentType Mixed = new("Смешанный комплект", Types.SelectMany(t => t.Extensions).ToArray());
    public static readonly DocumentType Packed = new(RollOptions.Format,[".pdf",".jpg",".jpeg",".png",".tif",".tiff"]);
    public static readonly DocumentType[] All = [..Types.Take(3),Packed,..Types.Skip(3),Mixed];
    public bool CanUseDisc => Name is "CorelDRAW" or "Изображения" or "PDF";
    public static bool DiscPrinter(string driver) => driver.Contains("iP7200", StringComparison.OrdinalIgnoreCase)
        && driver.Contains("Canon", StringComparison.OrdinalIgnoreCase);
    public static bool IsPlotter(QueueInfo q, string left, string right) =>
        q.Name == left || q.Name == right || q.Driver.Contains("DesignJet", StringComparison.OrdinalIgnoreCase)
        || q.Driver.Contains("imagePROGRAF", StringComparison.OrdinalIgnoreCase);
    public static int? RangeCount(string range)
    {
        if (string.IsNullOrWhiteSpace(range)) return null;
        var spans = new List<(int start, int end)>();
        foreach (string piece in range.Replace('–','-').Split(','))
        {
            var parts = piece.Split('-', StringSplitOptions.TrimEntries);
            if (parts.Length > 2 || !int.TryParse(parts[0], out int a) || !int.TryParse(parts[^1], out int b)
                || a < 1 || a > b || b > 1000000 || spans.Any(p => p.start <= b && a <= p.end))
                throw new ArgumentException("Укажи непересекающиеся номера или диапазоны, например 1–3, 5.");
            spans.Add((a,b));
        }
        return spans.Sum(p => p.end - p.start + 1);
    }
    // A new document or copy always starts on the front of a fresh sheet.
    public static long? SheetCount(int? pages, int documents, int copies, int perSide, bool duplex)
    {
        if (pages == null) return null;
        int n = perSide * (duplex ? 2 : 1);
        return ((pages.Value + n - 1L) / n) * documents * copies;
    }
    public static void ValidateDisc(decimal outer, decimal inner, decimal x, decimal y)
    {
        if (outer is <= 0 or > 120 || inner <= 0 || inner >= outer || Math.Abs(x) > 10 || Math.Abs(y) > 10)
            throw new ArgumentException("Проверь диаметры диска (до 120 мм) и смещения (до ±10 мм).");
    }
}
