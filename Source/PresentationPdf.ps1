# Runs in a dedicated Windows PowerShell process. All paths are data, never command text.
$ErrorActionPreference='Stop'
$ProgressPreference='SilentlyContinue'
[Console]::OutputEncoding=[Text.UTF8Encoding]::new($false)
$presentation=$null
$app=$null
$owned=$false
$security=$null
$printer='Microsoft Print to PDF'
try {
    $source=$env:AUDION_PPT_SOURCE
    $target=$env:AUDION_PPT_PDF
    if (!$target -or [IO.Path]::GetExtension($target) -ne '.pdf' -or (Test-Path -LiteralPath $target)) {
        throw 'Нужен новый файл PDF.'
    }
    $existing=@(Get-Process -Name POWERPNT -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Id)
    $app=New-Object -ComObject PowerPoint.Application
    $owned=$existing.Count -eq 0
    $security=$app.AutomationSecurity
    $app.AutomationSecurity=3
    # Untitled, read-only copy, no PowerPoint window. Do not alter an open presentation.
    $presentation=$app.Presentations.Open($source,-1,-1,0)
    $app.AutomationSecurity=$security
    $security=$null
    $slides=$presentation.Slides
    $first=[int]$env:AUDION_PPT_FIRST
    $last=[int]$env:AUDION_PPT_LAST
    if (!$last){$last=$slides.Count}
    if ($first -lt 1 -or $last -lt $first -or $last -gt $slides.Count){throw 'Проверь диапазон слайдов.'}
    $includeHidden=$env:AUDION_PPT_HIDDEN -eq '1'
    $expected=0
    for ($i=$first;$i -le $last;$i++){
        if ($includeHidden -or !$slides.Item($i).SlideShowTransition.Hidden){$expected++}
    }
    if (!$expected){throw 'Нет слайдов для печати.'}
    $options=$presentation.PrintOptions
    $options.ActivePrinter=$printer
    $options.OutputType=1
    $options.RangeType=1
    $options.FitToPage=-1
    $options.PrintInBackground=0
    $options.PrintHiddenSlides=if ($includeHidden){-1}else{0}
    $options.FrameSlides=0
    $options.PrintColorType=1
    if ($env:AUDION_PPT_HQ -ne 'keep'){
        $requested=[int]$env:AUDION_PPT_HQ
        $options.HighQuality=$requested
        if ([int]$options.HighQuality -ne $requested){throw 'PowerPoint не подтвердил качество макета.'}
    }
    $queue=Get-Printer -Name $printer
    if ($queue.Name -ne $printer -or $queue.DriverName -ne $printer -or $queue.PortName -ne 'PORTPROMPT:' -or
        $queue.Type -ne 'Local' -or $options.ActivePrinter -ne $printer -or $options.OutputType -ne 1 -or
        !$options.FitToPage -or $options.PrintInBackground) {
        throw 'PowerPoint не подтвердил параметры Microsoft Print to PDF. Вывод остановлен.'
    }
    $presentation.PrintOut($first,$last,$target,1,0)
    [Console]::WriteLine($expected)
}
catch {
    [Console]::Error.WriteLine($_.Exception.Message)
    exit 1
}
finally {
    if ($null -ne $security) { $app.AutomationSecurity=$security }
    if ($presentation) { $presentation.Saved=-1; $presentation.Close() }
    if ($owned -and $app -and $app.Presentations.Count -eq 0) { $app.Quit() }
}
