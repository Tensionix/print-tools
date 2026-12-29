using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace Audion.Print;

public record JobInfo(int Id, string? Title, string? Status, int? Total, int? Done, long? Bytes, string? Submitted, int? Position);
public record QueueInfo(string Name, string Status, int? Count, JobInfo[] Jobs, bool Unavailable, string Driver, string Version, string Port, string? Ip)
{
    // A display projection only. The raw queue still guards driver operations and form cleanup.
    internal QueueInfo Live()
    {
        static bool Pending(JobInfo job)
        {
            var states=(job.Status??"").Split(',',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries)
                .Select(s=>s.ToLowerInvariant()).ToArray();
            if(states.Any(s=>s is "deleted" or "cancelled" or "canceled" or "aborted"))return false;
            if(states.Any(s=>s is "restarted" or "restarting" or "printing" or "spooling" or "paused" or "blocked" or "error" or "paperout" or "offline" or "deleting"))return true;
            return !states.Any(s=>s is "printed" or "completed" or "complete" or "retained");
        }
        var pending=Jobs.Where(Pending).ToArray();
        if(pending.Length==Jobs.Length)return this;
        return this with {Jobs=pending,Count=Count.HasValue?Math.Max(pending.Length,Count.Value-Jobs.Length+pending.Length):null};
    }
    public bool Active => IsActive(Status);
    public static bool IsActive(string status) => !status.Split(',', StringSplitOptions.TrimEntries).Any(s => s is "Offline" or "NotAvailable" or "ServerUnknown" or "PendingDeletion" or "Paused" or "WorkOffline" or "Error");
    // Fixed read-only script. No file names or user input are interpolated.
    const string Script = """
        $ErrorActionPreference='Stop'
        [Console]::OutputEncoding=[Text.UTF8Encoding]::new($false)
        $versions=@{}
        foreach($d in Get-PrinterDriver){
          $v=[long]$d.DriverVersion
          $versions[$d.Name]=((48,32,16,0 | ForEach-Object {($v -shr $_) -band 65535}) -join '.')
        }
        $ips=@{};foreach($pt in Get-PrinterPort -ErrorAction SilentlyContinue){if($pt.PrinterHostAddress){$ips[$pt.Name]=$pt.PrinterHostAddress}}
        $list=foreach($p in Get-Printer | Sort-Object Name){
          $address=$ips[$p.PortName]
          if(!$address -and $p.PortName -match '^\d+\.\d+\.\d+\.\d+$'){$address=$p.PortName}
          $failed=$false
          $jobs=@()
          try {
            $jobs=@(foreach($j in (Get-PrintJob -PrinterObject $p -ErrorAction Stop)){
              [ordered]@{Id=$j.Id;Title=$j.DocumentName;Status=[string]$j.JobStatus;Total=$j.TotalPages;Done=$j.PagesPrinted;
                Bytes=$j.Size;Submitted=$(if($j.SubmittedTime){$j.SubmittedTime.ToString('dd.MM HH:mm')});Position=$j.Position}
            })
          } catch {$failed=$true}
          [ordered]@{Name=$p.Name;Status=$(if($p.WorkOffline){'WorkOffline'}else{[string]$p.PrinterStatus});Count=$p.JobCount;Jobs=$jobs;Unavailable=$failed;Driver=$p.DriverName;Version=$versions[$p.DriverName];Port=$p.PortName;Ip=$address}
        }
        [Console]::Write((ConvertTo-Json -InputObject @($list) -Depth 5 -Compress))
        """;
    public static async Task<QueueInfo[]> Read()=>JsonSerializer.Deserialize<QueueInfo[]>(await PowerShell(Script),Program.Json)??[];
    internal static async Task<string> PowerShell(string script,int seconds=20,string? share=null)
    {
        var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8
        };
        foreach (var s in new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-Command", script }) psi.ArgumentList.Add(s);
        if(share!=null)psi.Environment["AUDION_PRINT_SHARE"]=share;
        using var proc = Process.Start(psi) ?? throw new IOException("Не удалось опросить Windows");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
        var output = proc.StandardOutput.ReadToEndAsync();
        var error = proc.StandardError.ReadToEndAsync();
        try { await proc.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) { if (!proc.HasExited) proc.Kill(); throw new IOException($"Время ожидания Windows превысило {seconds} с."); }
        if (proc.ExitCode != 0) throw new IOException(share==null?"Windows не вернула список очередей.":"Windows не подтвердила изменение подключения. Проверь права и драйвер.");
        await error;
        return await output;
    }
    internal static void OpenReadSession(dynamic client,System.Net.IPAddress address) => client.Open(address.ToString(), "public", 1, 500);
    // Only poll a printer registered with Windows. Never use an address from a plan or typed text.
    public async Task<Supply[]> Levels()
    {
        if (!OperatingSystem.IsWindows() || !Active || !System.Net.IPAddress.TryParse(Ip, out var address) ||
           address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork) return [];
        var result = new List<Supply>();
        try
        {
            await Task.Run(() =>
            {
                if (!OperatingSystem.IsWindows()) return;
                var type = Type.GetTypeFromProgID("OlePrn.OleSNMP");
                if (type == null) return;
                dynamic client = Activator.CreateInstance(type)!;
                try
                {
                    OpenReadSession(client,address);
                    string Value(string oid) => Convert.ToString(client.Get(oid)) ?? "";
                    string[] colors = ["", "Голубой", "Пурпурный", "Жёлтый", "Серый", "Тёмно-серый", "Чёрный матовый"];
                    for (int i = 1; i <= 32; i++)
                    {
                        string Field(int key) => Value($".1.3.6.1.2.1.43.11.1.1.{key}.1.{i}");
                        string name = Field(6).Trim();
                        if (name.Length == 0) break;
                        int maximum = int.Parse(Field(8)), level = int.Parse(Field(9));
                        int? percent=Supply.Remaining(level,maximum);
                        string? colorant=null;
                        if (name.Contains("REAL CARTRIDGE"))
                        {
                            if (name.Contains("PART 2 of 2")) continue;
                            int index = int.Parse(Field(3));
                            string code = System.Text.RegularExpressions.Regex.Match(name, @"CM\d{3}A").Value;
                            name = Driver.Contains("HP DesignJet") && index > 0 && index < colors.Length ? colors[index] + " · " + code : code;
                        }
                        if (name.Contains("Waste Toner", StringComparison.OrdinalIgnoreCase))
                        {
                            name = "Бункер отходов · свободно";
                        }
                        try
                        {
                            if(int.TryParse(Field(3),out int slot) && slot>0 && Field(5) is ("3" or "5" or "6" or "21"))
                                colorant=Value($".1.3.6.1.2.1.43.12.1.1.4.1.{slot}");
                        }
                        catch(Exception){ /* Some drivers expose labels only. */ }
                        result.Add(new(name,percent,Colorant:colorant));
                    }
                }
                finally
                {
                    try {client.Close();} finally {System.Runtime.InteropServices.Marshal.FinalReleaseComObject((object)client);}
                }
            });
        }
        catch (Exception) { /* The last index is normally followed by noSuchName. */ }
        if (Driver.Contains("HP DesignJet", StringComparison.OrdinalIgnoreCase))
        {
            using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false, UseCookies = false })
            {
                Timeout = TimeSpan.FromSeconds(15)
            };
            try
            {
                client.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AudionPrintTools/0.2");
                client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("en-US");
                var html = await client.GetStringAsync($"http://{address}/hp/device/webAccess/index.htm?content=supplies");
                var match = System.Text.RegularExpressions.Regex.Match(html, @"(?is)Maintenance cartridge</caption>.{0,3000}?<tbody>.{0,512}?<td[^>]*>([^<]{0,60})</td>\s*<td[^>]*>\s*(\d{1,3})\s*%\s*</td>\s*<td[^>]*>([a-z0-9-]+)</td>");
                if (match.Success && int.TryParse(match.Groups[2].Value, out var pct) && pct <= 100)
                    result.Add(new("Обслуживание · " + match.Groups[3].Value, pct, match.Groups[1].Value));
                else result.Add(new("Картридж обслуживания", null));
            }
            catch (Exception) { result.Add(new("Картридж обслуживания", null)); }
        }
        return result.ToArray();
    }
}
