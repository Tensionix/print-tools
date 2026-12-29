using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Audion.Print;

internal sealed record MapStrip(int Number,Sheet Source,int Copy,int Part,int Count,string Side,
    Box Region,Strip Cut,bool Rotated,string Queue,decimal Edge,decimal Feed,string Paper)
{
    public string Title=>$"{Source.Name} · отчёт {Source.Layout} · экз. {Copy} · {Part} из {Count}";
    public decimal Across=>Cut.Width;
    public decimal Along=>Cut.Length-Feed;
    public decimal Overlap {get;init;}
    public string? Quality {get;init;}
    public bool DriverOptions {get;init;}
    public string? RepeatOf {get;init;}
    public string? ExpectedSource {get;init;}
    public bool NeedsDialog=>Cut.SlotNumber.HasValue || DriverOptions || Quality!=null || RepeatOf!=null;

    // Keep the original seams when replaying a recorded selection, even if today's optimiser would choose differently.
    internal static MapStrip Create(Request input,Sheet sheet,Selection selection,int index,Roll stock,int number)
    {
        var v=selection.Layout;
        if(v.Scale!=1)throw new IOException("Для прямой печати MapInfo выбери масштаб 100%. Вписывание меняет масштаб исходного отчёта.");
        var p=RepairPart.From(sheet,v,index);
        string queue=input.Queue(p.Strip.Device);
        if(queue is not ("HP 7100 L" or "HP 7100 R"))throw new IOException("Для прямого вывода требуется HP 7100 L или R.");
        var feed=input.Feeds.GetValueOrDefault(sheet.Id);
        return new(number,sheet,selection.Copy,index+1,v.Parts.Length,p.Title,p.Region,p.Strip,
            v.Rotated,queue,input.Edge,input.Feed,stock.Paper)
        {
            Quality=feed?.Quality,DriverOptions=feed?.PaperMode!=null || stock.DriverPaper!=null,Overlap=input.Overlap
        };
    }
    public static MapStrip[] From(Plan plan)
    {
        if(!plan.Fits || plan.WidthChecks.Any(w=>!w.Fits))
            throw new IOException("Сначала рассчитай размещение всех листов.");
        var byId=plan.Sheets.ToDictionary(a=>a.Sheet.Id,a=>a.Sheet);
        var stocks=plan.Input.Active.ToDictionary(r=>r.Stock);
        var list=new List<MapStrip>();
        foreach(var selection in plan.Selected.OrderBy(s=>Array.FindIndex(plan.Sheets,a=>a.Sheet.Id==s.Id)).ThenBy(s=>s.Copy))
        {
            var parts=selection.Layout.Parts;
            for(int i=0;i<parts.Length;i++)
                list.Add(Create(plan.Input,byId[selection.Id],selection,i,stocks[parts[i].Stock],list.Count+1));
        }
        return list.ToArray();
    }
}

// Translate a single classic layout in its own units. The map centres, cosmetic
// layers, pen widths, labels and scales in the shared prefix must not move.
internal record StripSource(string Digest,int Tables,string Text,Encoding Charset)
{
    const RegexOptions Ignore=RegexOptions.IgnoreCase|RegexOptions.CultureInvariant;
    static readonly Regex Table=new(@"^Open\s+Table\s+""([^""]+)""(\s+As\s+[\p{L}\p{N}_]+)?(?:\s+Interactive)?\s*$",Ignore);
    static readonly Regex Point=new(@"\(\s*(-?[\d.]+)\s*,\s*(-?[\d.]+)\s*\)");
    static readonly Regex Position=new(@"^\s*(?:Create\s+(?:Frame|Rect|Line|Point)\s+)?\(\s*-?[\d.]+\s*,",Ignore);
    static readonly Regex Literal=new(@"""(?:[^""]|"""")*""");
    static readonly Regex Allowed=new(@"^(?:!Workspace|!Version|!Charset|Open Window Statistics|Set (?:Window|Map|CoordSys|Layout|Paper|Distance|Area|Angle|Format|Style|Legend)|Map From|Select|Layer|Position|Font|Width|Height|CoordSys|Center|Label|Global|Visibility|Selectable|Display|With|Zoom|Preserve|Distance|Units|Smooth|Enhanced|Title|Pen|Brush|Symbol|Justify|Angle|FillFrame|Parallel|alpha|contrast|color|transparency|grayscale|brightness|Create (?:Frame|Point|Line|Pline|Rect|Text)|(?:Dim|Undim) uniqueStringName|uniqueStringName|Run Command uniqueStringName)\b",Ignore);
    static readonly Regex Forbidden=new(@"\b(?:printwin|print|save|delete|insert|update|commit|drop|alter|pack|export|kill|rename|write|call|register|import|execute|shell|printer|close|include|system|run|create table|open file)\b|[;:]",Ignore);
    public static StripSource Capture(MapStrip job,decimal left,decimal top,string? folder=null)
    {
        var sheet=job.Source;
        var bytes=File.ReadAllBytes(sheet.File);
        if(Convert.ToHexString(SHA256.HashData(bytes))!=sheet.Sha256)throw new IOException("WOR изменился. Обнови расчёт.");
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var marker=Regex.Match(Encoding.Latin1.GetString(bytes),@"(?im)^!Charset\s+(\S+)").Groups[1].Value;
        var enc=Encoding.GetEncoding(marker.ToLowerInvariant() switch {
            "windowscyrillic"=>1251,"windowslatin1"=>1252,"utf-8" or "utf8"=>65001,
            _=>throw new IOException("Неизвестная кодировка WOR: "+marker)
        },EncoderFallback.ExceptionFallback,DecoderFallback.ExceptionFallback);
        string text=enc.GetString(bytes).TrimStart('\uFEFF').Replace("\r","");
        var sections=Regex.Split(Regex.Split(text,@"(?im)^(?:Set Digitizer|Dim WorkspaceMaximizedWindow)\b")[0],@"(?im)^[ \t]*Layout[ \t]*$");
        string body=sections[sheet.Layout];
        decimal factor=Regex.Match(body,@"(?im)^\s*Set\s+CoordSys\s+Layout\s+Units\s+""([^""]+)""").Groups[1].Value.ToLowerInvariant() switch {
            "mm"=>1,"cm"=>10,"in"=>25.4m,_=>throw new IOException("Неизвестные единицы макета.")
        };
        var root=Path.GetDirectoryName(sheet.File)!;
        using var digest=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        digest.AppendData(bytes);
        string? local=null;
        void Include(string path)
        {
            var file=new FileInfo(path);
            if(!file.Exists || file.Length==0 && file.Extension.Equals(".tab",StringComparison.OrdinalIgnoreCase))throw new IOException($"Нет исходных данных {path}");
            if(local!=null)
            {
                string copy=Path.Combine(local,file.Name);
                File.Copy(path,copy);
                File.SetAttributes(copy,FileAttributes.Normal);
            }
            digest.AppendData(Encoding.UTF8.GetBytes($"{file.FullName}\0{file.Length}\0{file.LastWriteTimeUtc.Ticks}\n"));
        }
        int tables=0;
        string Rewrite(string line,bool layout)
        {
            string cmd=line.Trim();
            if(cmd.Length==0 || cmd.StartsWith("'"))return "";
            var match=Table.Match(cmd);
            if(match.Success && !layout)
            {
                string name=match.Groups[1].Value;
                string path=Path.GetFullPath(name.EndsWith(".tab",StringComparison.OrdinalIgnoreCase)?name:name+".tab",root);
                if(folder!=null)local=Directory.CreateDirectory(Path.Combine(folder,$"t{tables}")).FullName;
                Include(path);
                var tab=File.ReadAllBytes(path);
                digest.AppendData(tab);
                string def=enc.GetString(tab);
                bool native=Regex.IsMatch(def,@"(?im)^\s*Type\s+Native\b");
                if(native)
                {
                    Include(Path.ChangeExtension(path,"dat"));
                    foreach(string ext in new[]{"map","id","ind"})
                        if(File.Exists(Path.ChangeExtension(path,ext)))Include(Path.ChangeExtension(path,ext));
                }
                if(!native)
                {
                    var file=Regex.Match(def,@"(?im)^\s*File\s+""([^""\\/:]+)""");
                    if(!file.Success || !Regex.IsMatch(def,@"(?im)^\s*Type\s+""RASTER"""))
                        throw new IOException("Для изолированной печати нужны локальные TAB Native или растры рядом с TAB: "+path);
                    Include(Path.Combine(Path.GetDirectoryName(path)!,file.Groups[1].Value));
                }
                if(local!=null)path=Path.Combine(local,Path.GetFileName(path));
                tables++;
                return $"Open Table \"{path}\""+match.Groups[2].Value;
            }
            string clean=Literal.Replace(cmd,"");
            if(clean.Contains('"')) throw new IOException("Незакрытая строка WOR.");
            if(layout && Regex.IsMatch(cmd,@"^Run Command uniqueStringName$",Ignore))return "";
            if(layout && Regex.IsMatch(cmd,@"^(?:Dim uniqueStringName As String|Undim uniqueStringName|uniqueStringName\s*=\s*""Set ""\s*\+\s*SessionInfo\(1\))$",Ignore))return "";
            if(Forbidden.IsMatch(clean) || (!Position.IsMatch(cmd) && !cmd.StartsWith(',') && !cmd.StartsWith('"') && !Allowed.IsMatch(cmd)))
                throw new IOException($"Проверь неподдерживаемую строку WOR: {cmd[..Math.Min(cmd.Length,65)]}");
            if(!layout || !Position.IsMatch(cmd))return line;
            string Move(string value,decimal delta)=>(decimal.Parse(value,CultureInfo.InvariantCulture)+delta/factor)
                .ToString("0.############",CultureInfo.InvariantCulture);
            return Point.Replace(line,m=>$"({Move(m.Groups[1].Value,left-job.Region.X)},{Move(m.Groups[2].Value,top-job.Region.Y)})");
        }
        string Block(string part,bool layout)=>string.Join("\r\n",part.Split('\n').Select(x=>Rewrite(x,layout)));
        var copy=Block(sections[0],false)+"\r\nLayout\r\n"+Block(body,true)+"\r\n";
        string hash=Convert.ToHexString(digest.GetHashAndReset());
        if(job.ExpectedSource!=null && job.ExpectedSource!=hash)
            throw new IOException("Данные отчёта изменились со времени отправки. Проверь исходные таблицы перед допечаткой.");
        return new(hash,tables,copy,enc);
    }
    public void Write(string folder,MapStrip job,decimal left,decimal top)
    {
        string path=Path.Combine(folder,"report.wor");
        File.WriteAllText(path,Text,Charset);
        var s=Workspace.Read(path).Single();
        var b=job.Source.Bounds;
        if(s.Objects!=job.Source.Objects || Math.Abs(s.Bounds.X-(b.X+left-job.Region.X))>.00001m ||
            Math.Abs(s.Bounds.Y-(b.Y+top-job.Region.Y))>.00001m ||
            Math.Abs(s.Bounds.Width-b.Width)>.00001m || Math.Abs(s.Bounds.Height-b.Height)>.00001m)
            throw new IOException("При подготовке полосы изменилась геометрия отчёта.");
    }
}
