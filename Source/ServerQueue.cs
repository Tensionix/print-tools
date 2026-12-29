using System.Text.Json;
namespace Audion.Print;

internal record ServerQueue(DateTime At,int Checked,QueueInfo[] Queues,string[] Warnings)
{
    // Query shared spoolers already connected on this PC. Don't collect owners or filenames.
    const string Script="""
        $ErrorActionPreference='Stop'
        [Console]::OutputEncoding=[Text.UTF8Encoding]::new($false)
        $servers=@{};$installed=@{};$warnings=@();$queues=@();$checked=0
        foreach($q in Get-Printer){
            $installed[$q.Name]=$true
            if($q.PortName -notmatch '^USB' -and $q.Name -match '^\\\\([A-Za-z0-9.-]+)\\'){$servers[$Matches[1]]=$true}
        }
        foreach($server in $servers.Keys){
            try{$shared=@(Get-Printer -ComputerName $server | Where-Object {$_.Shared -and $_.ShareName})}
            catch{$warnings+=$server;continue}
            foreach($p in $shared){
                $name='\\'+$server+'\'+$p.ShareName
                if($installed[$name]){continue}
                $checked++
                if($p.JobCount -eq 0){continue}
                $failed=$false;$jobs=@()
                try{
                    $jobs=@(foreach($j in Get-PrintJob -ComputerName $server -PrinterName $p.Name){
                        [ordered]@{Id=$j.Id;Status=[string]$j.JobStatus;Total=$j.TotalPages;Done=$j.PagesPrinted;
                            Bytes=$j.Size;Submitted=$(if($j.SubmittedTime){$j.SubmittedTime.ToString('dd.MM HH:mm')});Position=$j.Position}
                    })
                }catch{$failed=$true}
                $queues+=[ordered]@{Name=$name;Status=[string]$p.PrinterStatus;Count=$p.JobCount;Jobs=$jobs;Unavailable=$failed;Driver=$p.DriverName;Port=$p.PortName}
            }
        }
        [Console]::Write((ConvertTo-Json -InputObject ([ordered]@{Checked=$checked;Queues=$queues;Warnings=$warnings}) -Depth 6 -Compress))
        """;
    public static async Task<ServerQueue> Read()
    {
        var result=JsonSerializer.Deserialize<ServerQueue>(await QueueInfo.PowerShell(Script,25),Program.Json)
            ??throw new IOException("Сервер не вернул данные об очередях.");
        return result with {At=DateTime.Now,Queues=result.Queues.Select(q=>q.Live())
            .Where(q=>q.Unavailable || q.Count!=0 || q.Jobs.Length!=0).ToArray()};
    }
}
