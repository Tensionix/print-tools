$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Push-Location -LiteralPath $root
try {
    $version = (Get-Content -Raw -LiteralPath 'config\version.json' | ConvertFrom-Json).version
    foreach ($path in 'App\AudionPrintTools.dll','App\AudionPrintTools.exe','Start.exe') {
        if ((Get-Item -LiteralPath $path).VersionInfo.FileVersion -ne "$version.0") { throw "Version mismatch: $path" }
    }
    foreach ($path in 'App\pdfium.dll','App\libSkiaSharp.dll','App\libHarfBuzzSharp.dll','App\third-party\pdfium\LICENSE','App\third-party\pdfium\licenses\pdfium.txt','Skill\CLI.md','SKILL.md','NOTICE','LICENSE') {
        if ((Get-Item -LiteralPath $path).Length -lt 1) { throw "Empty file: $path" }
    }
    if (@(Get-ChildItem 'App\third-party\pdfium\licenses' -File).Count -ne 20) { throw 'Incomplete PDFium notices' }
    if ((Get-ChildItem App -Recurse -Filter *.pdb -Force) -or (Select-String -LiteralPath 'App\AudionPrintTools.deps.json' -Pattern '\.pdb"' -Quiet)) { throw 'Unexpected PDB' }
    if (Test-Path -LiteralPath 'runtime\pdfium\bin\pdfium.dll') {
        if ((Get-FileHash 'runtime\pdfium\bin\pdfium.dll').Hash -ne (Get-FileHash 'App\pdfium.dll').Hash) { throw 'Stale PDFium' }
    }
    foreach ($pair in @(@('liblcms2-2.dll','liblcms2-2.dll'), @('LICENSE','third-party\lcms2\LICENSE'))) {
        $source = Join-Path 'Source\ThirdParty\LittleCMS' $pair[0]
        $published = Join-Path 'App' $pair[1]
        if ((Get-FileHash -LiteralPath $source).Hash -ne (Get-FileHash -LiteralPath $published).Hash) { throw "Little CMS mismatch: $published" }
    }
    if ((Get-FileHash 'App\liblcms2-2.dll').Hash -ne '54CE5A43219A39A52EAFD10F40180F75B659DDA59C40204795D9BE13350055A2') { throw 'Unexpected Little CMS 2.20 build' }
    if (Get-ChildItem App -Recurse -File -Include '*.icc','*.icm') { throw 'Personal colour profile in App' }
    $cli = (Get-Content 'Skill\CLI.md' -Raw -Encoding UTF8).Replace('../docs/PROOFS_RU.md','PROOFS_RU.md').Replace("`r`n","`n")
    # Orchestrator adds a generated contents list to the documentation copy.
    $published = (Get-Content 'docs\CLI.md' -Raw -Encoding UTF8).Replace("`r`n","`n")
    $toc = '(?m)\A(#[^\n]+\n\n)\*\*(?:Contents|\p{L}+)\*\*\n\n(?:[ ]*- \[[^\n]+\]\(#[^\n]+\)\n)+\n'
    if ($cli.TrimEnd() -cne ($published -creplace $toc,'$1').TrimEnd()) { throw 'Stale docs\CLI.md' }
    Write-Host "Verified Print Tools $version, PDFium, Little CMS, CLI guide and symbols."
} finally { Pop-Location }
