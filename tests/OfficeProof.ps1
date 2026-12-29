# Optional desktop Office integration test. Use an installed sheet queue with duplex support.
param([Parameter(Mandatory)][string]$Queue)
$ErrorActionPreference='Stop'
$root=(Resolve-Path "$PSScriptRoot\..").Path
$cli="$root\App\AudionPrintTools.dll"
if(Get-Process WINWORD,EXCEL,POWERPNT -ErrorAction SilentlyContinue){throw 'Run this isolated fixture test with Office closed.'}
$dir=(New-Item -ItemType Directory -Path (Join-Path $root ('Local\office-qa-'+[guid]::NewGuid().ToString('N')))).FullName

$dir
$word=New-Object -ComObject Word.Application
try{
 $doc=$word.Documents.Add()
 $doc.Sections.Item(1).PageSetup.PaperSize=7
 $word.Selection.TypeText('Audion Print Tools | Section 1 | A4 portrait')
 $word.Selection.InsertBreak(2)
 $doc.Sections.Item(2).PageSetup.Orientation=1
 $doc.Sections.Item(2).PageSetup.PaperSize=6
 $word.Selection.TypeText('Section 2 | A3 landscape')
 $doc.SaveAs2("$dir\Разделы.docx",16)
 $doc.Close(0)
} finally {$word.Quit(0)}
$excel=New-Object -ComObject Excel.Application
try{
 $excel.DisplayAlerts=$false
 $book=$excel.Workbooks.Add(-4167)
 $first=$book.Worksheets.Item(1)
 $first.Name='First'
 $first.Cells.Item(1,1)='First'
 $second=$book.Worksheets.Add()
 $second.Name='Second'
 $second.Cells.Item(1,1)='Second'
 $second.Cells.Item(115,1)='Last row'
 $second.Cells.Item(1,19)='Last column'
 $second.PageSetup.PrintArea='$A$1:$F$15'
 $book.SaveAs("$dir\Листы.xlsx",51)
 $book.Close($false)
}finally{$excel.Quit()}
if(Get-Process -Name POWERPNT -ErrorAction SilentlyContinue){throw "PowerPoint busy"}
$ppt=New-Object -ComObject PowerPoint.Application
try {
 $deck=$ppt.Presentations.Add(0)
 foreach($n in 1..3){
  $slide=$deck.Slides.Add($n,12)
  $box=$slide.Shapes.AddTextbox(1,100,145,700,160)
  $box.TextFrame.TextRange.Text="Audion   /   Slide $n"
  $box.TextFrame.TextRange.Font.Size=50
  if($n -eq 2){$slide.SlideShowTransition.Hidden=-1}
 }
 $deck.SaveAs("$dir\Слайды.pptx",24);$deck.Close()
} finally{if($ppt.Presentations.Count -eq 0){$ppt.Quit()}}

function Assert-OfficeCase($condition,$message){
 if(!$condition){throw $message}
 Write-Output "OK $message"
}
function Get-OfficeProof($format,$source,$tag,$settings,$side=1){
 $file="$dir\$tag.json"
 @{format=$format;device=$Queue;files=@($source);settings=$settings;media='sheet';copies=1} | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $file -Encoding UTF8
 $result=dotnet $cli document-preview $file "$dir\$tag.png" 1 $side | ConvertFrom-Json
 if($LASTEXITCODE -ne 0 -or !$result.calculationOnly -or $result.proof.submitted -ne $false){throw "$tag $($result.error)"}
 return $result.proof
}
$docx="$dir\Разделы.docx"
$xlsx="$dir\Листы.xlsx"
$pptx="$dir\Слайды.pptx"
$original=(Get-FileHash -LiteralPath @($docx,$xlsx,$pptx)).Hash
$wordProof=Get-OfficeProof Word $docx word @{} 2
$pages=$wordProof.files[0].pages
Assert-OfficeCase ($pages.Count -eq 2 -and [Math]::Abs($pages[0].original.mmX-210) -lt 1 -and [Math]::Abs($pages[1].original.mmX-420) -lt 1) 'A4 portrait and A3 landscape sections'
$unified=Get-OfficeProof Word $docx unified @{'Разделы'='Единый формат бумаги';'Страницы'='2,1';'Содержимое'='Документ с исправлениями'}
$pages=$unified.files[0].pages
Assert-OfficeCase ($pages[0].number -eq 2 -and $pages[0].original.mmX -eq $pages[1].original.mmX) 'Word unified size and reverse range'
$area=Get-OfficeProof Excel $xlsx area @{'Листы книги'='1'}
Assert-OfficeCase ($area.pages -eq 1 -and $area.office[0].detail.Contains('$F$15')) 'workbook print area'
$wide=Get-OfficeProof Excel $xlsx wide @{'Листы книги'='1';'Область'='Используемые ячейки';'Разбиение'='Все столбцы на странице'}
$fit=Get-OfficeProof Excel $xlsx fit @{'Листы книги'='1';'Область'='Используемые ячейки';'Разбиение'='Лист на странице'}
Assert-OfficeCase ($wide.pages -gt 1 -and $fit.pages -eq 1) 'Excel fit width versus fit sheet'
$slides=Get-OfficeProof PowerPoint $pptx deck @{'Стороны'='Дуплекс · короткий край';'Ориентация'='Альбомная';'Высокое качество макета'='Включить'} 2
Assert-OfficeCase ($slides.sheets -eq 1 -and $slides.sets[0].sides[1].back -and $slides.files[0].pages[1].number -eq 3) 'back side skips hidden slide'
$handout=Get-OfficeProof PowerPoint $pptx handout @{'Скрытые слайды'='Включить';'Слайды'='3,1-2';'Слайдов на стороне'='3';'Рамка слайда'='Да'}
Assert-OfficeCase ($handout.sheets -eq 1 -and $handout.sets[0].sides[0].items.Count -eq 3 -and $handout.files[0].pages[0].number -eq 3) '3 slides on one side in requested order'
$notes=Get-OfficeProof PowerPoint $pptx notes @{'Материал'='Страницы заметок'}
Assert-OfficeCase ($notes.pages -eq 2 -and $notes.sheets -eq 2) 'speaker notes'
# Exercise the production dispatcher with a memory DC. No StartDoc, spooler job or journal file.
function Get-MemoryOutput($tag,[int]$side=0){
 $extra=@()
 if($side -gt 0){$extra+=@("$side")}
 $r=dotnet $cli self-test --office-output "$dir\$tag.json" @extra | ConvertFrom-Json
 if($LASTEXITCODE -ne 0 -or $r.output -ne 'memory' -or !$r.doubleBlocked -or $r.submitted -ne $false){throw "$tag $($r.error)"}
 return $r
}
foreach($tag in 'word','area','deck','handout','notes'){
 $r=Get-MemoryOutput $tag
 $expected=if($tag -in 'word','deck','notes'){2}else{1}
 Assert-OfficeCase ($r.rendered -eq $expected -and $r.names.Count -eq 1) "memory output and duplicate prevention · $tag"
}
$r=Get-MemoryOutput deck 2
Assert-OfficeCase ($r.rendered -eq 1 -and $r.sources[0].range -eq '3' -and $r.deviceSummary.Contains('Односторонняя')) 'reprint back only, original slide 3'
$odd=Get-Content -LiteralPath "$dir\deck.json" -Raw | ConvertFrom-Json
$odd.copies=2
$odd.settings|Add-Member -NotePropertyName 'Скрытые слайды' -NotePropertyValue 'Включить'
$odd.settings|Add-Member -NotePropertyName 'Разбор по копиям' -NotePropertyValue 'Нет'
$odd|ConvertTo-Json -Depth 8|Set-Content -LiteralPath "$dir\odd.json" -Encoding UTF8
$r=Get-MemoryOutput odd
Assert-OfficeCase ($r.rendered -eq 7 -and $r.sheets -eq 4 -and $r.names.Count -eq 1) 'duplex separator between odd copies'
Assert-OfficeCase (!(Compare-Object $original (Get-FileHash -LiteralPath @($docx,$xlsx,$pptx)).Hash)) 'source files unchanged'
