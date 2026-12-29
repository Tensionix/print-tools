using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Audion.Print;

public record Box(decimal X, decimal Y, decimal Right, decimal Bottom)
{
    public decimal Width => Right - X;
    public decimal Height => Bottom - Y;
    public decimal Area => Width * Height;
    public bool Contains(Box b) => X <= b.X && Y <= b.Y && Right >= b.Right && Bottom >= b.Bottom;
}
public record Sheet(string File, string Sha256, int Layout, Box Frame, Box Bounds, Box? Stamp,
                    int Objects, Box[] MapFrames, int Outside, string[] Notes)
{
    public string Name => Path.GetFileNameWithoutExtension(File);
    public string Id => $"{Sha256}/{Layout}";
}

public static class Workspace
{
    // Only read literal layout coordinates. Never execute WOR, resolve tables or launch MapInfo.
    static readonly Regex Pt = new(@"\(\s*(-?[\d.]+)\s*,\s*(-?[\d.]+)\s*\)");
    static readonly Regex Head = new(@"^Create\s+(\w+)\b(.*)$", RegexOptions.IgnoreCase);
    static readonly Regex Units = new(@"^Set\s+CoordSys\s+Layout\s+Units\s+""([^""]+)""", RegexOptions.IgnoreCase);

    public static IEnumerable<Sheet> Read(string path)
    {
        if (!path.EndsWith(".wor", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Выберите классический WOR");
        var bytes = File.ReadAllBytes(path);
        string hash = Convert.ToHexString(SHA256.HashData(bytes));
        // All geometry and control words are ASCII, including in WindowsCyrillic.
        string text = Encoding.Latin1.GetString(bytes).Replace("\r", "").TrimStart('ï', '»', '¿');
        if (!text.StartsWith("!Workspace", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Нет заголовка WOR в " + path);
        text = Regex.Split(text, @"(?im)^(?:Set Digitizer|Dim WorkspaceMaximizedWindow)\b")[0];
        var blocks = Regex.Split(text, @"(?im)^[ \t]*Layout[ \t]*$");
        if (blocks.Length < 2) throw new InvalidDataException("Классический отчёт не найден в " + path);
        for (int i = 1; i < blocks.Length; i++) yield return Parse(path, hash, i, blocks[i]);
    }

    static Sheet Parse(string path, string hash, int layout, string block)
    {
        var lines = block.Split('\n').Select(x => x.Trim()).ToArray();
        var units = lines.Select(l => Units.Match(l)).Where(m => m.Success).ToArray();
        if (units.Length != 1) throw new InvalidDataException("Проверьте единицы макета " + path);
        decimal factor = units[0].Groups[1].Value.ToLowerInvariant() switch
        {
            "in" => 25.4m,
            "mm" => 1m,
            "cm" => 10m,
            _ => throw new InvalidDataException("Неизвестные единицы отчёта")
        };
        decimal Mm(string s) => factor * decimal.Parse(s, CultureInfo.InvariantCulture);
        var objs = new List<Box>();
        var frames = new List<Box>();
        var borders = new List<Box>();
        var rectangles = new List<Box>();
        for (int i = 0; i < lines.Length; i++)
        {
            var match = Head.Match(lines[i]);
            if (!match.Success) continue;
            string kind = match.Groups[1].Value.ToLowerInvariant();
            string rest = match.Groups[2].Value.Trim();
            int required = kind switch
            {
                "point" => 1,
                "rect" or "frame" or "line" or "text" => 2,
                "pline" when int.TryParse(rest, out int n) && n > 1 => n,
                _ => throw new InvalidDataException("Неизвестный объект отчёта: " + kind)
            };
            var coords = new List<(decimal x, decimal y)>();
            if (kind is "text" or "pline") rest = "";
            do
            {
                if (rest.StartsWith('('))
                    foreach (Match p in Pt.Matches(rest)) coords.Add((Mm(p.Groups[1].Value), Mm(p.Groups[2].Value)));
                if (coords.Count >= required || i + 1 >= lines.Length || Head.IsMatch(lines[i + 1])) break;
                rest = lines[++i];
            } while (true);
            if (coords.Count != required) throw new InvalidDataException($"Неполные координаты {kind} в {path}");
            var b = new Box(coords.Min(p => p.x), coords.Min(p => p.y), coords.Max(p => p.x), coords.Max(p => p.y));
            objs.Add(b);
            if (kind == "frame") frames.Add(b);
            if (kind == "rect") rectangles.Add(b);
            if (kind == "pline" && coords.Count == 5 && coords[0] == coords[^1] &&
                coords.Distinct().Count() == 4 && coords.All(p => (p.x == b.X || p.x == b.Right) && (p.y == b.Y || p.y == b.Bottom)) &&
                coords.Zip(coords.Skip(1)).All(t => t.First.x == t.Second.x || t.First.y == t.Second.y))
                borders.Add(b);
        }
        if (objs.Count == 0) throw new InvalidDataException("Нет геометрии отчёта");
        var bounds = new Box(objs.Min(o => o.X), objs.Min(o => o.Y), objs.Max(o => o.Right), objs.Max(o => o.Bottom));
        if (bounds.Area <= 0) throw new InvalidDataException("Пустой макет");
        var notes = new List<string>();
        var border = borders.MaxBy(b => b.Area);
        if (border == null) notes.Add("Нет замкнутой рамки. Взяты границы всех объектов.");
        border ??= bounds;
        int outside = objs.Count(o => !border.Contains(o));
        if (outside > 0) notes.Add($"Вне рамки {outside} объектов. Учтены все границы.");
        // A potential title block, not a claim about the contents of a rectangle.
        var stamp = rectangles.Where(b => b.X > bounds.X + bounds.Width / 2 && b.Y > bounds.Y + bounds.Height * .8m &&
            b.Width is >= 100 and <= 250 && b.Height is >= 20 and <= 100).MaxBy(b => b.Area);
        if (stamp == null) notes.Add("Штамп не распознан. Проверьте стыки.");
        return new(path, hash, layout, border, bounds, stamp, objs.Count, frames.ToArray(), outside, notes.ToArray());
    }
}
