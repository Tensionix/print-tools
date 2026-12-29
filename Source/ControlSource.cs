using System.Text;
using System.Text.RegularExpressions;
using System.Security.Cryptography;
namespace Audion.Print;

// Only the inspected control report is executable. Other WORs stay in the static parser.
internal record ControlSource(string PathName, string Digest, Sheet Sheet, int Dependencies)
{
    public const string Known = "4711CDE71B09E7C41323933AEF72B8542069F9A77F3CB14C805C1598101A4F5A";
    public static string Original => Program.Load(Program.Default).Files.First();
    public static ControlSource Capture(string? directory = null)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var ansi = Encoding.GetEncoding(1251, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
        var path = Original;
        var bytes = File.ReadAllBytes(path);
        if (Convert.ToHexString(SHA256.HashData(bytes)) != Known)
            throw new InvalidDataException("Контрольный WOR 02 изменился. Запуск отменён.");
        var sheet = Workspace.Read(path).Single();
        if (sheet.Sha256 != Known || sheet.Layout != 1 || sheet.Outside != 0 || sheet.Stamp == null)
            throw new InvalidDataException("Не подтверждены рамка и штамп контрольного отчёта.");
        string root = Path.GetDirectoryName(path)!;
        var source = ansi.GetString(bytes);
        source = Regex.Split(source, @"(?im)^(?:Set Digitizer|Dim WorkspaceMaximizedWindow)\b")[0];
        int tables = 0, files = 0;
        using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        digest.AppendData(bytes);
        byte[] Include(string relative)
        {
            string input = Path.GetFullPath(relative, root);
            if (!input.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Внешняя ссылка за пределами проекта.");
            var data = File.ReadAllBytes(input);
            if (data.Length == 0) throw new IOException("Пустой источник " + relative);
            digest.AppendData(Encoding.UTF8.GetBytes(relative));
            digest.AppendData(SHA256.HashData(data));
            if (directory != null)
            {
                var target = Path.Combine(directory, Path.GetFileName(input));
                using var stream = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                stream.Write(data);
            }
            files++;
            return data;
        }
        source = Regex.Replace(source, "(?im)^Open Table \"([^\"]+)\"( As [^\\r\\n]+?) Interactive[ \\t]*\\r?$", m =>
        {
            var relative = Path.ChangeExtension(m.Groups[1].Value, "TAB");
            string table = ansi.GetString(Include(relative));
            if (Regex.IsMatch(table, @"(?im)^\s*Type NATIVE\b"))
            {
                foreach (var ext in new[] { "DAT", "MAP", "ID" }) Include(Path.ChangeExtension(relative, ext));
                var index = Path.ChangeExtension(relative, "IND");
                if (File.Exists(Path.Combine(root, index))) Include(index);
            }
            else
            {
                var raster = Regex.Match(table, "(?im)^\\s*File \"([^\"\\\\/:]+\\.jpg)\"");
                if (!raster.Success || !table.Contains("Type \"RASTER\"", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Неожиданный тип TAB " + relative);
                Include(Path.Combine(Path.GetDirectoryName(relative)!, raster.Groups[1].Value));
            }
            tables++;
            var local = directory == null ? relative : Path.Combine(directory, Path.GetFileName(relative));
            return "Open Table \"" + local + "\"" + m.Groups[2].Value + "\r";
        });
        if (tables != 14) throw new IOException("Не удалось подготовить все 14 таблиц.");
        if (directory != null)
        {
            string report = Path.Combine(directory, "report.wor");
            File.WriteAllText(report, source, ansi);
            var copy = Workspace.Read(report).Single();
            if (copy.Bounds != sheet.Bounds || copy.Frame != sheet.Frame || copy.Stamp != sheet.Stamp || copy.Objects != sheet.Objects)
                throw new InvalidDataException("Геометрия копии отличается.");
        }
        return new(path, Convert.ToHexString(digest.GetHashAndReset()), sheet, files);
    }
}