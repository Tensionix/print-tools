$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$archive = Join-Path $root 'wheelhouse\pdfium-8218-win-x64.tgz'
$dest = Join-Path $root 'runtime\pdfium'
$hash = 'b2618ee0062c49b784d42457f8ec9a7fa600f2068f3a3da29abed81966eae6ec'
$uri = 'https://github.com/bblanchon/pdfium-binaries/releases/download/chromium/8218/pdfium-win-x64.tgz'
function Get-PdfiumDigest([string]$path) {
    $sha = [Security.Cryptography.SHA256]::Create()
    $stream = [IO.File]::OpenRead($path)
    try { [BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-', '') }
    finally { $stream.Dispose(); $sha.Dispose() }
}
if (!(Test-Path -LiteralPath $archive)) {
    New-Item -ItemType Directory -Force -Path (Split-Path $archive) | Out-Null
    $temp = $archive + ".$([Guid]::NewGuid()).tmp"
    Invoke-WebRequest -Uri $uri -OutFile $temp -UseBasicParsing
    if ((Get-PdfiumDigest $temp) -ne $hash) { throw 'Invalid PDFium download.' }
    Move-Item -LiteralPath $temp -Destination $archive
}
if ((Get-PdfiumDigest $archive) -ne $hash) { throw 'Invalid PDFium SHA-256.' }
New-Item -ItemType Directory -Force -Path $dest | Out-Null
& "$env:SystemRoot\System32\tar.exe" -xf $archive -C $dest bin/pdfium.dll LICENSE licenses
if ($LASTEXITCODE -ne 0 -or @(Get-ChildItem -LiteralPath "$dest\licenses" -File).Count -ne 20) { throw 'Incomplete PDFium package.' }
