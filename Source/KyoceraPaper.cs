using System.Net;
using System.Text;
namespace Audion.Print;

// Vendor media table, separate from the currently selected input tray.
// Codes below were correlated with the 2553ci/2554ci media settings, not measurements.
internal sealed record KyoceraPaper(int Index,string Name,int Code,string? Choice,string? Mode,string? Range,string[] Trays)
{
    const string Media=".1.3.6.1.4.1.1347.43.21.1.1";
    const string Assigned=".1.3.6.1.4.1.1347.43.8.1.1.4";
    const string TraysOid=".1.3.6.1.2.1.43.8.2.1.18";
    public string Weight=>Mode==null?$"код {Code} · диапазон неизвестен":Range==null?Mode:$"{Mode} · {Range} г/м²";
    public string Caption=>$"{Name} · {Weight}"+(Trays.Length>0?" · "+string.Join(", ",Trays):"");
    public string OptionLabel=>(Choice??Name)+(Index>=18 && Name!=$"Пользоват. {Index-17}"?$" · {Name}":"")+" · "+Weight;
    public static bool Supported(QueueInfo q)=>q.Driver.Contains("Kyocera",StringComparison.OrdinalIgnoreCase);
    internal static int? IndexFor(string id)=>id switch {
        "Plain"=>1,"Transparency"=>2,"PrePrinted"=>3,"Label"=>4,"Bond"=>5,"Recycled"=>6,
        "Vellum"=>7,"Rough"=>8,"Letterhead"=>9,"Color"=>10,"PrePunched"=>11,
        "EnvelopePlain"=>12,"CardStock"=>13,"Coated"=>14,"Thick"=>15,"FinePaper"=>16,
        "IndexTabDividers"=>17,
        [ 'C','u','s','t','o','m', >= '1' and <= '8' ]=>17+id[^1]-'0',
        _=>null
    };
    internal static (string?,string?) Decode(int code)=>code switch {
        12=>("Обычная 2","75–90"),13=>("Обычная 3","91–105"),
        14=>("Плотная 1","106–135"),15=>("Плотная 2","136–163"),16=>("Плотная 3","164–220"),
        17=>("Плёнка",null),18=>("Плотная 4","221–256"),_=> (null,null)
    };
    internal static string Text(string value)
    {
        // OleSNMP converts octets with the local ANSI code page.
        if(value.Contains('Р') || value.Contains('С') || value.Contains('Ð') || value.Contains('Ñ'))
        {
            try
            {
                var ansi=CodePagesEncodingProvider.Instance.GetEncoding(value.Contains('Ð')||value.Contains('Ñ')?1252:1251,
                    EncoderFallback.ExceptionFallback,DecoderFallback.ExceptionFallback);
                if(ansi!=null)value=new UTF8Encoding(false,true).GetString(ansi.GetBytes(value));
            }
            catch(ArgumentException){}
        }
        return new string(value.Where(c=>!char.IsControl(c)).Take(80).ToArray()).Trim();
    }
    static Dictionary<int,string> Column(object client,string oid)
    {
        Dictionary<int,string> result=[];
        try
        {
            if(((dynamic)client).GetTree(oid) is not Array a || a.Rank!=2 || a.GetLength(0)!=2)return result;
            for(int i=0;i<Math.Min(128,a.GetLength(1));i++)
            {
                var parts=Convert.ToString(a.GetValue(0,i))!.Split('.');
                if(parts.Length>=2 && parts[^2]=="1" && int.TryParse(parts[^1],out int index) && index>0)
                    result[index]=Text(Convert.ToString(a.GetValue(1,i))??"");
            }
        }
        catch(System.Runtime.InteropServices.COMException){}
        return result;
    }
    internal static KyoceraPaper[] Combine(bool known,Dictionary<int,string> names,Dictionary<int,string> weights,
        Dictionary<int,string> bins,Dictionary<int,string> types,Dictionary<string,int> indices)
    {
        var rows=new List<KyoceraPaper>();
        foreach(var (id,raw) in weights.OrderBy(k=>k.Key))
        {
            if(!int.TryParse(raw,out var code) || code<0 || !names.TryGetValue(id,out var name) || name.Length==0)continue;
            var (mode,range)=known?Decode(code):(null,null);
            var trays=types.Where(t=>int.TryParse(t.Value,out int n) && n==id)
                .Select(t=>bins.GetValueOrDefault(t.Key,$"Лоток {t.Key}")).ToArray();
            rows.Add(new(id,name,code,indices.FirstOrDefault(p=>p.Value==id).Key,mode,range,trays));
        }
        return rows.ToArray();
    }
    public static KyoceraPaper[] Read(QueueInfo q,Dictionary<string,int>? indices=null)
    {
        if(!OperatingSystem.IsWindows()|| !Supported(q)||!q.Active||!IPAddress.TryParse(q.Ip,out var ip) ||
            ip.AddressFamily!=System.Net.Sockets.AddressFamily.InterNetwork)return [];
        try
        {
            var type=Type.GetTypeFromProgID("OlePrn.OleSNMP");
            if(type==null)return [];
            object c=Activator.CreateInstance(type)!;
            try
            {
                QueueInfo.OpenReadSession(c,ip);
                var weights=Column(c,Media+".3");
                if(weights.Count==0)return [];
                bool known=q.Driver.Contains("2553ci",StringComparison.OrdinalIgnoreCase)||q.Driver.Contains("2554ci",StringComparison.OrdinalIgnoreCase);
                var trays=Column(c,TraysOid);
                foreach(int key in trays.Keys.ToArray())
                    trays[key]=trays[key] switch {
                        "MP Tray"=>"универсальный лоток",
                        string tray when tray.StartsWith("Cassette ",StringComparison.Ordinal)=>"кассета "+tray[9..],
                        string tray=>tray
                    };
                return Combine(known,Column(c,Media+".2"),weights,trays,Column(c,Assigned),indices??[]);
            }
            finally { ((dynamic)c).Close(); }
        }
        catch(Exception){return [];}
    }
}
