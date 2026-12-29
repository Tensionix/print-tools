# Read-only snapshot of installed queues, GUI and form schema. No spool jobs.
param(
    [Parameter(Mandatory)][string]$Directory,
    [Parameter(Mandatory)][string]$Printer,
    [string]$Plan,[string]$PdfDraft,[string]$ImageDraft,[string]$DiscPrinter
)
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot
$exe=Join-Path $root 'App\AudionPrintTools.exe'
$cli=Join-Path $root 'App\AudionPrintTools.dll'
$directoryPath=[IO.Path]::GetFullPath($Directory)
if(Test-Path -LiteralPath $directoryPath){throw 'Choose a new snapshot folder.'}
[IO.Directory]::CreateDirectory($directoryPath)|Out-Null
function Save-PrintSnapshot([string]$Name,[string]$Mode,[string[]]$Parameters) {
    $image=Join-Path $directoryPath ($Name+'.png')
    $values=if($Mode -eq '--draft-shot'){@($Parameters)+$image}else{@($image)+$Parameters}
    if($values -match '"'){throw 'Unexpected quote.'}
    $arguments=$Mode+' '+(($values|ForEach-Object {'"'+$_+'"'}) -join ' ')
    $p=Start-Process -FilePath $exe -ArgumentList $arguments -WindowStyle Hidden -PassThru
    [pscustomobject]@{ Process=$p; File=$image }
}
$schema=dotnet $cli describe $Printer
if($LASTEXITCODE){throw ($schema -join ' ')}
$schema|Set-Content -LiteralPath (Join-Path $directoryPath 'describe.json') -Encoding UTF8
$shots=@(
    if($Plan){Save-PrintSnapshot 'layout' '--snapshot' @((Resolve-Path -LiteralPath $Plan).Path)}
    if($PdfDraft){Save-PrintSnapshot 'pdf' '--draft-shot' @((Resolve-Path -LiteralPath $PdfDraft).Path)}
    if($ImageDraft){Save-PrintSnapshot 'image' '--draft-shot' @((Resolve-Path -LiteralPath $ImageDraft).Path)}
    Save-PrintSnapshot 'slides' '--print-shot' @($Printer,'PowerPoint')
    Save-PrintSnapshot 'text' '--print-shot' @($Printer,'Word')
    Save-PrintSnapshot 'book' '--print-shot' @($Printer,'Excel')
    Save-PrintSnapshot 'mixed' '--print-shot' @($Printer,'Смешанный комплект')
    if($DiscPrinter){Save-PrintSnapshot 'disc' '--print-shot' @($DiscPrinter,'CorelDRAW','disc')}
    if($Plan){Save-PrintSnapshot 'stats' '--stats-shot' @((Resolve-Path -LiteralPath $Plan).Path)}
    else{Save-PrintSnapshot 'stats' '--stats-shot' @()}
    Save-PrintSnapshot 'history' '--history-shot' @()
    Save-PrintSnapshot 'queue' '--queue-shot' @()
    Save-PrintSnapshot 'devices' '--setup-shot' @()
)
foreach($shot in $shots){
    if(!$shot.Process.WaitForExit(45000) -or $shot.Process.ExitCode -ne 0 -or (Get-Item -LiteralPath $shot.File).Length -lt 1000){
        throw ('No snapshot: '+$shot.File)
    }
    Write-Output ('OK '+$shot.File)
}
