# A fixed allowlist keeps cleanup independent of user-selected paths and the current directory.
$ErrorActionPreference = 'Stop'
$cacheOnly = $false
$dry = $false
$yes = $false
foreach ($option in $args) {
    switch ($option) {
        '--build-cache' { $cacheOnly = $true; continue }
        { $_ -in '/DRYRUN','/DRY-RUN','--dry-run' } { $dry = $true; continue }
        { $_ -in '/Y','/YES','-Y','-YES','--yes' } { $yes = $true; continue }
        { $_ -in '/?','-h','--help' } {
            Write-Host 'CleanUp.cmd [--dry-run] [--build-cache] [/Y]'
            Write-Host 'Empties input, output, work, workspace, logs, report, runtime, wheelhouse and install\download.'
            Write-Host 'Removes generated build directories. Keeps App, Start.exe, sources, configs, docs, licenses and Local.'
            exit 0
        }
        default { throw "Unknown argument: $option" }
    }
}
$root = (Resolve-Path -LiteralPath (Split-Path -Parent $PSScriptRoot)).Path
if ($root -eq [IO.Path]::GetPathRoot($root)) { throw 'Project may not be a drive root.' }
function Assert-PlainFolder([string]$path) {
    $item = Get-Item -LiteralPath $path -Force
    if (!$item.PSIsContainer -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw "Unsafe folder: $path" }
}
function Assert-ProjectPath([string]$relative) {
    $expected = [IO.Path]::GetFullPath((Join-Path $root $relative))
    if (!$expected.StartsWith($root + '\',[StringComparison]::OrdinalIgnoreCase)) { throw "Unexpected path: $expected" }
    $cursor = $root
    foreach ($part in $relative.Split('\')) {
        $cursor = Join-Path $cursor $part
        if (!(Test-Path -LiteralPath $cursor)) { return $false }
        Assert-PlainFolder $cursor
    }
    if ((Resolve-Path -LiteralPath $cursor).Path -ne $expected) { throw "Unexpected target: $cursor" }
    return $true
}
function Assert-PlainTree([string]$path) {
    Assert-PlainFolder $path
    foreach ($item in Get-ChildItem -LiteralPath $path -Force) {
        if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Link in cleanup target: $($item.FullName)" }
        if ($item.PSIsContainer) { Assert-PlainTree $item.FullName }
    }
}
Assert-PlainFolder $root
foreach ($marker in 'Source\AudionPrintTools.csproj','CleanUp.cmd','config\version.json','install\Build.ps1') {
    if (!(Test-Path -LiteralPath (Join-Path $root $marker) -PathType Leaf)) { throw "Missing project marker: $marker" }
}
$empty = @('input','output','work','workspace','logs','report','runtime','wheelhouse','install\download')
$remove = @('Source\bin','Source\obj','system_core\start_launcher\bin','system_core\start_launcher\obj','build','dist')
Write-Host "Audion Print Tools | Project cleanup | $root"
if ($cacheOnly) {
    $empty = @()
    $remove = @('Source\bin','Source\obj','system_core\start_launcher\obj','runtime\pdfium')
    # Only the version-pinned PDFium download belongs to this build.
    $archive = Join-Path $root 'wheelhouse\pdfium-8218-win-x64.tgz'
    if ((Assert-ProjectPath 'wheelhouse') -and (Test-Path -LiteralPath $archive -PathType Leaf)) {
        if ((Get-Item -LiteralPath $archive -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Unexpected archive link.' }
        if ((Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash -ne 'b2618ee0062c49b784d42457f8ec9a7fa600f2068f3a3da29abed81966eae6ec') { throw 'Unexpected PDFium cache.' }
    }
} else {
    Write-Host 'WARNING: input and output documents are included. Move any documents you need out of the project first.'
}
# Only a release job in its explicitly selected staging folder may retire our generated binaries.
$sourceOnly = !$cacheOnly -and $env:AUDION_PRINT_SOURCE_CLEANUP -eq '1' -and $env:AUDION_RELEASE_ROOT -and
    ($root -eq [IO.Path]::GetFullPath((Join-Path $env:AUDION_RELEASE_ROOT 'Audion Print Tools')))
$launcher = Join-Path $root 'Start.exe'
$hasLauncher = $sourceOnly -and (Test-Path -LiteralPath $launcher -PathType Leaf)
if ($sourceOnly) {
    if (Test-Path -LiteralPath (Join-Path $root 'Local')) { throw 'Local data found in the release tree.' }
    $remove += 'App'
    if ($hasLauncher) {
        if ((Get-Item -LiteralPath $launcher -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Unexpected launcher link.' }
        Write-Host "[remove] $launcher"
    }
    Write-Host 'Release staging only. Recycle the generated application and launcher.'
}
if (!$sourceOnly) { Write-Host 'Protected: App, Start.exe, Local, config, source files, docs, licenses and Skill.' }
$targets = @()
foreach ($relative in ($empty + $remove)) {
    if (!(Assert-ProjectPath $relative)) { continue }
    $path = Join-Path $root $relative
    Assert-PlainTree $path
    $keep = $relative -in $empty
    if ($keep -and !(Get-ChildItem -LiteralPath $path -Force | Select-Object -First 1)) { continue }
    $targets += $relative
    if ($keep) { Write-Host "[empty] $path" } else { Write-Host "[remove] $path" }
}
$hasArchive = $cacheOnly -and (Test-Path -LiteralPath $archive -PathType Leaf)
if ($hasArchive) { Write-Host "[remove] $archive" }
if ($dry) { Write-Host 'Dry run. No changes.'; exit 0 }
if (!$targets.Count -and !$hasArchive -and !$hasLauncher) { Write-Host 'Already clean.'; exit 0 }
$prompt = if ($cacheOnly) { 'Recycle build cache only? [Y/N]' } else { 'Move the listed data, INCLUDING INPUT AND OUTPUT, to the Recycle Bin? [Y/N]' }
if (!$yes -and (Read-Host $prompt) -ne 'Y') { exit 0 }
Add-Type -AssemblyName Microsoft.VisualBasic
$ui = [Microsoft.VisualBasic.FileIO.UIOption]::OnlyErrorDialogs
$recycle = [Microsoft.VisualBasic.FileIO.RecycleOption]::SendToRecycleBin
$cancel = [Microsoft.VisualBasic.FileIO.UICancelOption]::ThrowException
if ($hasLauncher) { [Microsoft.VisualBasic.FileIO.FileSystem]::DeleteFile($launcher,$ui,$recycle,$cancel) }
if ($hasArchive) { [Microsoft.VisualBasic.FileIO.FileSystem]::DeleteFile($archive,$ui,$recycle,$cancel) }
foreach ($relative in $targets) {
    if (!(Assert-ProjectPath $relative)) { throw "Missing target: $relative" }
    $path = Join-Path $root $relative
    Assert-PlainTree $path
    if ($relative -in $empty) {
        $items = @(Get-ChildItem -LiteralPath $path -Force)
    } else {
        $items = @(Get-Item -LiteralPath $path -Force)
    }
    foreach ($item in $items) {
        $actual = (Resolve-Path -LiteralPath $item.FullName).Path
        if ($actual -ne $item.FullName -or ($actual -ne $path -and (Split-Path -Parent $actual) -ne $path)) { throw "Unexpected target: $actual" }
        if ($item.PSIsContainer) {
            Assert-PlainTree $actual
            [Microsoft.VisualBasic.FileIO.FileSystem]::DeleteDirectory($actual,$ui,$recycle,$cancel)
        } else {
            [Microsoft.VisualBasic.FileIO.FileSystem]::DeleteFile($actual,$ui,$recycle,$cancel)
        }
    }
}
Write-Host 'Cleanup complete. Run Build.cmd to rebuild the application and restore PDFium.'
