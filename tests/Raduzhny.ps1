# Standalone integration checks. Only reads the WORs configured locally.
param([string]$InputPath=(Join-Path $PSScriptRoot '..\Local\raduzhny.json'))
$ErrorActionPreference='Stop'
$cli=Join-Path $PSScriptRoot '..\App\AudionPrintTools.dll'
function Assert-Case($condition,$message){
    if(!$condition){throw $message}
    Write-Output "OK $message"
}
$source=Get-Content -LiteralPath $InputPath -Raw -Encoding UTF8|ConvertFrom-Json
$original=@(Get-FileHash -LiteralPath $source.files).Hash
$base=dotnet $cli plan $InputPath |ConvertFrom-Json
Assert-Case ($LASTEXITCODE -eq 0 -and $base.calculationOnly -and !$base.stockConfirmed) 'plan only, unknown stock'
$a=$base.sheets[0].sheet
$b=$base.sheets[1].sheet
Assert-Case ($a.objects -eq 47 -and $b.objects -eq 350 -and !$a.outside -and !$b.outside) 'objects without digitizer coordinates'
Assert-Case ($a.frame.width -eq 489.9914 -and $a.frame.height -eq 669.99612) '02 border'
Assert-Case ($b.frame.width -eq 1601.92974 -and $b.frame.height -eq 2224.52692) '03 border'
Assert-Case ($a.stamp.width -gt 169 -and $b.stamp.width -gt 169) 'stamp candidates'
Assert-Case ([Math]::Abs(2895*25.4/150-$a.bounds.width) -lt 0.3 -and [Math]::Abs(3958*25.4/150-$a.bounds.height) -lt 0.3) '02 compared with 150 dpi crop'
Assert-Case ([Math]::Abs(18922*25.4/300-$b.bounds.width) -lt 0.2 -and [Math]::Abs(26275*25.4/300-$b.bounds.height) -lt 0.2) '03 compared with 300 dpi crop'
Assert-Case ($base.selected[0].layout.key -eq '0:595' -and $base.selected[1].layout.key -eq '90:900+900+900') 'solo 03 same roll'
$parts=$base.selected[1].layout.parts
Assert-Case ($base.input.overlap -eq 0 -and $parts[0].start -eq 0 -and $parts[0].end -eq $parts[1].start -and
    $parts[1].end -eq $parts[2].start -and $parts[2].end -eq $b.bounds.height) '03 continuous from edge to edge'
Assert-Case ([Math]::Abs(($base.usage | Measure-Object -Sum used).Sum - 5475.78534) -lt 0.00001) 'total feed'
$again=dotnet $cli plan @($source.files)|ConvertFrom-Json
Assert-Case ($again.selected[1].layout.key -eq $base.selected[1].layout.key) 'explicit paths'
Assert-Case ($again.input.overlap -eq 0) 'explicit paths default to zero overlap'
Assert-Case ((@(Get-FileHash -LiteralPath $source.files).Hash -join '') -eq ($original -join '')) 'originals unchanged'
