# Read-only integration check for a Kyocera KX queue. Only document-proof.
param(
    [Parameter(Mandatory)][string]$Printer,
    [Parameter(Mandatory)][string]$Pdf
)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$file=(Resolve-Path -LiteralPath $Pdf).Path
$dir=Join-Path $root ("work\kx-proof-"+[guid]::NewGuid().ToString("N"))
[void](New-Item -ItemType Directory -Path $dir)
foreach($case in 'normal','gradation','gloss') {
    $screen=if($case -eq 'normal'){'Обычная'}else{'Приоритет градации'}
    $settings=@{'Качество Kyocera'=$screen;'Страницы'='1';'Масштаб'='Вписать'}
    if($case -eq 'gloss'){
        $settings['Глянцевый режим']='Включить'
        $settings['Тип бумаги']='Плотная'
        $settings['Режим Kyocera']='Текст и фотографии'
        $settings['EcoPrint']='Выключить'
    }
    $path=Join-Path $dir "$case.json"
    @{device=$Printer;format='PDF';media='sheet';copies=1;files=@($file);settings=$settings} |
        ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $path -Encoding utf8
    $answer=& (Join-Path $root 'print_cli.cmd') document-proof $path
    if($LASTEXITCODE){throw ($answer -join ' ')}
    $proof=($answer -join "`n")|ConvertFrom-Json
    if(!$proof.calculationOnly -or $proof.device -ne $Printer -or $proof.sheets -ne 1 -or
        !$proof.deviceSummary.EndsWith("Экран полутонов KX · $screen")){throw "KX proof failed ($case)"}
    [pscustomobject]@{Queue=$proof.device;Test=$case;Result=$proof.deviceSummary}
}
