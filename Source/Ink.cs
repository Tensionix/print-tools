using System.Text.RegularExpressions;

namespace Audion.Print;

public record Supply(string Name,int? Percent,string? State=null,string? Colorant=null)
{
    public const int Low=5, CriticalLevel=1;
    public string? Channel
    {
        get
        {
            if(Service)return null;
            var channel=Colorant?.Trim().ToLowerInvariant() switch {
                "cyan"=>"C","magenta"=>"M","yellow"=>"Y","black"=>"K","matteblack" or "matte black"=>"MK",
                "gray" or "grey"=>"GY","darkgray" or "darkgrey" or "dark gray" or "dark grey"=>"DG",_=>null};
            if(channel!=null)return channel;
            var code=Regex.Match(Name,@"(?i)\bTK[- ]?\d{3,6}([CMYK])\b");
            if(code.Success)return code.Groups[1].Value.ToUpperInvariant();
            var s=Name.ToLowerInvariant().Replace('ё','е');
            if(s.Contains("темно-сер") || s.Contains("dark gray"))return "DG";
            if(s.Contains("серый") || s.Contains("gray") || s.Contains("grey"))return "GY";
            if(s.Contains("голуб") || s.Contains("cyan"))return "C";
            if(s.Contains("пурпур") || s.Contains("magenta"))return "M";
            if(s.Contains("желт") || s.Contains("yellow"))return "Y";
            if(s.Contains("черн") || s.Contains("black"))return s.Contains("матов") || s.Contains("matte")?"MK":"K";
            return null;
        }
    }
    public bool Service=>Regex.IsMatch(Name,@"(?i)обслужив|бункер|отход|maintenance|waste|drum|барабан|fuser|transfer belt");
    public string Tint=>Channel switch {
        "C"=>"#00BCEB","M"=>"#ED248A","Y"=>"#FFDA29","K"=>"#090B0E","MK"=>"#181A1E",
        "GY"=>"#B4BDC7","DG"=>"#616D7D",_=>"#89A5BE"};
    public string ColourName=>Channel switch {
        "C"=>"Голубой","M"=>"Пурпурный","Y"=>"Жёлтый","K"=>"Чёрный","MK"=>"Чёрный матовый",
        "GY"=>"Серый","DG"=>"Тёмно-серый",_=>""};
    public string Label=>Name.StartsWith("TK-",StringComparison.OrdinalIgnoreCase) && Channel!=null?
        ColourName+" · "+Name:Name;
    public bool Empty=>Percent==0 || State?.Trim().ToLowerInvariant() is "empty" or "depleted" or "out of ink" or "out of toner";
    public bool Critical=>Empty || Percent is >=0 and <=CriticalLevel;
    public bool Warning=>Critical || Percent is >CriticalLevel and <=Low;
    public string Notice=>Empty?"Требуется замена":Critical?"Критический остаток":Warning?$"Осталось не более {Low}%":Percent==null?"Нет показаний":"";
    public string Reading=>Percent is >=0 and <=100?$"{Percent}%":"—";
    internal static int? Remaining(int level,int capacity)=>capacity<=0 || level<0 || level>capacity?null:
        level==0?0:Math.Max(1,(int)Math.Round(level*100d/capacity));
}

internal record SupplyAlert(string Device,string Text,bool Empty,bool Critical)
{
    public static string Place(string name)
    {
        var label=name.Split('\\').Last();
        return Regex.Replace(label,@"(?i)\(АО\)\s*$","(8 этаж · АО)");
    }
    public static SupplyAlert? For(QueueInfo q,Supply[]? levels)
    {
        if(!System.Net.IPAddress.TryParse(q.Ip,out _))return null;
        var status=q.Status.Split(',',StringSplitOptions.TrimEntries);
        bool empty=status.Contains("NoToner",StringComparer.OrdinalIgnoreCase);
        bool low=status.Contains("TonerLow",StringComparer.OrdinalIgnoreCase);
        var supplies=levels??[];
        var shortages=supplies.Where(s=>s.Warning).OrderByDescending(s=>s.Empty).ThenByDescending(s=>s.Critical).ThenBy(s=>s.Percent).ToArray();
        var texts=shortages.Select(s=>s.Label+"  "+(s.Empty && s.Percent!=0?"":s.Reading)+(s.Critical?" · "+s.Notice:"")).ToList();
        if(empty && !shortages.Any(s=>s.Empty && !s.Service))texts.Insert(0,"Нет тонера или чернил");
        else if(!empty && low && !supplies.Any(s=>!s.Service && (s.Empty || s.Percent is >=0 and <=100)))texts.Insert(0,"Мало тонера или чернил");
        return texts.Count==0?null:new(Place(q.Name),string.Join("    ·    ",texts),empty || shortages.Any(s=>s.Empty),empty || shortages.Any(s=>s.Critical));
    }
}
