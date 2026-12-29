using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace Audion.Print;

// Only recognize specific product names. A queue label, IP or print language isn't a model.
internal record PrinterIdentity(string? Model,string Source,DateTime CheckedAt,string? Note=null)
{
    static readonly TimeSpan Limit=TimeSpan.FromMilliseconds(200);
    static readonly Regex Product=new(
        @"^(?<family>HP\s+(?:Color\s+LaserJet(?:\s+Pro)?|LaserJet(?:\s+Pro)?|DesignJet|Business\s+Inkjet|OfficeJet(?:\s+Pro)?)|Kyocera\s+(?:TASKalfa|ECOSYS)|Canon\s+(?:i-SENSYS|imagePROGRAF|imageRUNNER(?:\s+ADVANCE)?)|Canon|Brother|Epson)\s+(?<number>[a-z]{0,6}[- ]?[0-9]{3,6}[a-z]{0,5})(?=$|[\s,;(])",
        RegexOptions.IgnoreCase|RegexOptions.CultureInvariant,Limit);
    static string Key(string value)=>value.Replace(" ","").Replace("-","").ToUpperInvariant();
    static Match Parse(string value)=>Product.Match(Regex.Replace(value.Trim(),@"\s+"," ",RegexOptions.None,Limit));
    static string? ModelName(string? raw)
    {
        if(string.IsNullOrWhiteSpace(raw) || raw.Length>512)return null;
        var m=Parse(raw);
        return m.Success?m.Value:null;
    }
    internal static string? FromTitle(string html)
    {
        var title=Regex.Match(html,@"<title\b[^>]*>([^<]{1,512})</title\s*>",
            RegexOptions.Singleline|RegexOptions.IgnoreCase,Limit);
        return ModelName(WebUtility.HtmlDecode(title.Groups[1].Value));
    }
    internal static PrinterIdentity Compare(string? snmp,string? web)
    {
        var a=ModelName(snmp);
        var b=ModelName(web);
        if(a!=null && b!=null && Key(a)!=Key(b))
            return new(null,"SNMP + HTTP",DateTime.Now,"Разные ответы устройства. Проверь модель вручную.");
        if(a==null && b==null)return new(null,"",DateTime.Now,"Не удалось подтвердить модель устройства.");
        return new(a??b,a==null?"HTTP":b==null?"SNMP":"SNMP + HTTP",DateTime.Now);
    }
    public bool Matches(string driver)
    {
        if(Model==null || string.IsNullOrWhiteSpace(driver))return false;
        var a=Parse(Model);
        var b=Parse(driver);
        if(!a.Success || !b.Success || Key(a.Groups["family"].Value)!=Key(b.Groups["family"].Value))return false;
        var model=Key(a.Groups["number"].Value);
        var code=Key(b.Groups["number"].Value);
        if(model==code)return true;
        // HP lists P2055d, P2055dn and P2055x under P2050 Series (c01594010).
        return Key(a.Groups["family"].Value)=="HPLASERJET" && (model is "P2055D" or "P2055DN" or "P2055X") &&
            (code=="P2055" || (code=="P2050" && Regex.IsMatch(driver,@"\bP2050\s+Series\b",RegexOptions.IgnoreCase,Limit)));
    }

    static string? ReadSnmp(IPAddress address)
    {
        if(!OperatingSystem.IsWindows())return null;
        dynamic? agent=null;
        try
        {
            var type=Type.GetTypeFromProgID("OlePrn.OleSNMP");
            if(type==null)return null;
            agent=Activator.CreateInstance(type)!;
            agent.Open(address.ToString(),"public",1,850);
            // hrDeviceDescr.1 describes the printer itself on these HP devices.
            object value=agent.Get(".1.3.6.1.2.1.25.3.2.1.3.1");
            return (value is byte[] data?Encoding.ASCII.GetString(data):value.ToString())?.Trim('\0',' ');
        }
        catch(Exception){return null;}
        finally
        {
            if(agent!=null)
            {
                try {agent.Close();}catch(Exception){}
                Marshal.FinalReleaseComObject((object)agent);
            }
        }
    }
    static readonly HttpClient Client=new(new HttpClientHandler{UseCookies=false,UseProxy=false,AllowAutoRedirect=false})
        {Timeout=TimeSpan.FromSeconds(3),MaxResponseContentBufferSize=512*1024};
    static async Task<string?> ReadWeb(IPAddress address)
    {
        try
        {
            using var response=await Client.GetAsync($"http://{address}/");
            if(!response.IsSuccessStatusCode)return null;
            return FromTitle(await response.Content.ReadAsStringAsync());
        }
        catch(Exception){return null;}
    }
    public static async Task<PrinterIdentity> Read(IPAddress address)
    {
        var snmp=Task.Run(()=>ReadSnmp(address));
        var web=ReadWeb(address);
        return Compare(await snmp,await web);
    }
}
