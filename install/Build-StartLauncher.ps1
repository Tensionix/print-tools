$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (!(Test-Path -LiteralPath $compiler)) { $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
$version = [Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $root 'App\AudionPrintTools.dll')).FileVersion
if ($version -notmatch '^\d+\.\d+\.\d+\.\d+$') { throw "Invalid application version $version" }
$source = Join-Path $root 'system_core\start_launcher'
$metadata = Join-Path $source 'obj\Version.cs'
New-Item -ItemType Directory -Path (Split-Path $metadata) -Force | Out-Null
Set-Content -LiteralPath $metadata -Encoding ASCII -Value ('[assembly:System.Reflection.AssemblyVersion("' + $version + '")]')
$manifest = Join-Path $source 'obj\Start.manifest'
[xml]$template = Get-Content -LiteralPath (Join-Path $source 'Start.manifest') -Raw -Encoding UTF8
$template.assembly.assemblyIdentity.version = $version
$template.Save($manifest)
$exe = Join-Path $root 'Start.exe'
& $compiler /nologo /target:winexe /platform:anycpu /optimize+ /codepage:65001 /reference:System.Windows.Forms.dll "/win32icon:$root\Source\Icons\v4\app.ico" "/win32manifest:$manifest" "/out:$exe" "$source\Start.cs" $metadata
if ($LASTEXITCODE -ne 0) { throw 'Launcher compilation failed.' }
$check = Start-Process -FilePath $exe -ArgumentList '--self-test' -Wait -PassThru -WindowStyle Hidden
if ($check.ExitCode -ne 0) { throw 'Launcher self-test failed.' }
Write-Host "Start.exe $version OK"
