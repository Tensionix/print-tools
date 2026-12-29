$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Push-Location -LiteralPath $root
try {
    foreach ($name in 'App','input','output','licenses','logs','report','runtime','wheelhouse','work','workspace') {
        if (!(Test-Path -LiteralPath $name)) { New-Item -ItemType Directory -Path $name | Out-Null }
    }
    $sdk = $env:AUDION_DOTNET_ROOT
    if (!$sdk -and (Test-Path -LiteralPath 'Local\dotnet-sdk.txt')) {
        $hint = (Get-Content -LiteralPath 'Local\dotnet-sdk.txt' -Encoding UTF8 -Raw).Trim()
        if ($hint -and (Test-Path -LiteralPath (Join-Path $hint 'dotnet.exe'))) { $sdk = $hint }
    }
    if ($sdk) {
        $env:DOTNET_ROOT = $sdk
        $env:PATH = "$sdk;$env:PATH"
    }
    if (!(dotnet --list-sdks | Where-Object { $_ -match '^1[0-9]\.' })) { throw 'Install the .NET 10 SDK or set AUDION_DOTNET_ROOT.' }
    & "$PSScriptRoot\Prepare-Pdfium.ps1"
    dotnet publish Source\AudionPrintTools.csproj -c Release -o App -p:DebugType=None --nologo
    if ($LASTEXITCODE -ne 0) { throw 'Publication failed.' }
    # Publish overlays an existing directory. Retire only known stale symbols from older builds.
    $app = Join-Path $root 'App'
    if ((Get-Item -LiteralPath $app -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) {
        throw 'Unexpected App directory link.'
    }
    foreach ($name in 'libSkiaSharp.pdb','libHarfBuzzSharp.pdb','AudionPrintTools.pdb') {
        $path = Join-Path $app $name
        if (!(Test-Path -LiteralPath $path -PathType Leaf)) { continue }
        if ((Get-Item -LiteralPath $path -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) {
            throw "Unexpected symbol file link: $path"
        }
        Add-Type -AssemblyName Microsoft.VisualBasic
        [Microsoft.VisualBasic.FileIO.FileSystem]::DeleteFile($path,
            [Microsoft.VisualBasic.FileIO.UIOption]::OnlyErrorDialogs,
            [Microsoft.VisualBasic.FileIO.RecycleOption]::SendToRecycleBin,
            [Microsoft.VisualBasic.FileIO.UICancelOption]::ThrowException)
    }
    if ((Get-ChildItem -LiteralPath $app -Filter '*.pdb' -File -Force -Recurse) -or
        (Select-String -LiteralPath "$app\AudionPrintTools.deps.json" -Pattern '\.pdb"' -Quiet)) {
        throw 'Unexpected PDB in the release or dependency manifest.'
    }
    dotnet App\AudionPrintTools.dll self-test
    if ($LASTEXITCODE -ne 0) { throw 'Application self-test failed.' }
    & "$PSScriptRoot\Build-StartLauncher.ps1"
} finally { Pop-Location }
