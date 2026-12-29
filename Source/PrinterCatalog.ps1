$ErrorActionPreference='Stop'
[Console]::OutputEncoding=[Text.UTF8Encoding]::new($false)
# Read registered printers and the organisation's published printQueue objects.
$local=@(Get-Printer)
$servers=@{}
$warnings=@()
$entries=@()
$domain=@()
foreach($p in $local){
    if($p.Name -match '^\\\\([^\\]+)\\' -and $p.PortName -notmatch '^USB'){$servers[$Matches[1]]=$true}
}
if($env:USERDNSDOMAIN){
    try{
        $search=[adsisearcher]'(objectCategory=printQueue)'
        $search.PageSize=300
        $search.ClientTimeout=[TimeSpan]::FromSeconds(6)
        [void]$search.PropertiesToLoad.AddRange([string[]]@('uncname','drivername'))
        $results=$search.FindAll()
        try{
            foreach($obj in $results){
                $name=[string]$obj.Properties['uncname'][0]
                if($name -notmatch '^\\\\([A-Za-z0-9.-]+)\\[^\\]+$'){continue}
                $server=$Matches[1]
                if($server.EndsWith('.'+$env:USERDNSDOMAIN,[StringComparison]::OrdinalIgnoreCase)){$servers[$server]=$true}
                $domain+=[ordered]@{Name=$name;Driver=[string]$obj.Properties['drivername'][0];Source='Directory'}
            }
        }finally{$results.Dispose();$search.Dispose()}
    }catch{$warnings+='Directory'}
}
foreach($server in $servers.Keys){
    if($server -notmatch '^[A-Za-z0-9.-]+$'){continue}
    try{
        $remote=@(Get-Printer -ComputerName $server | Where-Object {$_.Shared -and $_.ShareName})
    }catch{$warnings+=$server;continue}
    $ports=@{}
    try{foreach($p in Get-PrinterPort -ComputerName $server){
        if($p.PrinterHostAddress){$ports[$p.Name]=$p.PrinterHostAddress}
    }}catch{$warnings+=($server+' / ports')}
    $versions=@{}
    try{foreach($d in Get-PrinterDriver -ComputerName $server){
        $v=[long]$d.DriverVersion
        $versions[$d.Name]=((48,32,16,0|ForEach-Object {($v -shr $_) -band 65535}) -join '.')
    }}catch{$warnings+=($server+' / drivers')}
    foreach($p in $remote){
        $entries+=[ordered]@{Name=('\\'+$server+'\'+$p.ShareName);Driver=$p.DriverName;Version=$versions[$p.DriverName];
            Source='Server';Port=$p.PortName;Ip=$ports[$p.PortName];Status=[string]$p.PrinterStatus;Jobs=$p.JobCount}
    }
}
[Console]::Write((ConvertTo-Json -InputObject ([ordered]@{Entries=@($entries+$domain);Warnings=@($warnings)}) -Depth 4 -Compress))
