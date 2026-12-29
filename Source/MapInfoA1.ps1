# Executed by the embedded worker in a dedicated Windows PowerShell x86 process.
$ErrorActionPreference = 'Stop'
[Threading.Thread]::CurrentThread.CurrentCulture=[Globalization.CultureInfo]::InvariantCulture
[Console]::OutputEncoding=[Text.UTF8Encoding]::new($false)
Add-Type -TypeDefinition @'
using System;
using System.Reflection;
using System.Runtime.InteropServices;
public sealed class ReportSession {
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h,int command);
    public void Restore(int hwnd){ ShowWindow(new IntPtr(hwnd),9); }
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
    Type t=Type.GetTypeFromProgID("MapInfo.Application.1500",true);
    object app;
    public ReportSession(){app=Activator.CreateInstance(t);}
    public void Command(string s){t.InvokeMember("Do",BindingFlags.InvokeMethod,null,app,new object[]{s});}
    public string Query(string s){return (string)t.InvokeMember("Eval",BindingFlags.InvokeMethod,null,app,new object[]{s});}
    public uint Owner(int hwnd){uint pid;GetWindowThreadProcessId(new IntPtr(hwnd),out pid);return pid;}
    public void Release(){Marshal.FinalReleaseComObject(app);}
}
'@
$own=$false
$app=$null
$result=0
$strip=$null
if($env:AUDION_STRIP){$strip=ConvertFrom-Json $env:AUDION_STRIP}
function Test-ReportSettings {
    if($app.Owner([int]$app.Query("SystemInfo(9)")) -ne $engine.Id){throw 'MapInfo process changed'}
    if($app.Query("WindowInfo($report,3)") -ne '3'){throw 'Missing report'}
    if($strip){
        $count=[int]$app.Query("NumTables()")
        if($count -lt $strip.Tables){throw "Only $count tables, expected at least $($strip.Tables)"}
        $settings=@(foreach($code in 21..30){$app.Query("WindowInfo($report,$code)")})
        if($settings[0] -ne $queue -or [int]$settings[1] -ne $strip.Orientation -or $settings[2] -ne '1' -or $settings[3] -ne "$form"){throw "Printer settings rejected: $settings"}
        for($j=0;$j -lt 4;$j++){
            if([Math]::Abs([double]$settings[4+$j]-$strip.Margins[$j]) -gt 0.051){throw "Margins rejected: $settings"}
        }
        if($settings[8] -notin 'F','OFF','0' -or $settings[9] -notin 'T','ON','1'){throw 'Border or TrueColor mismatch'}
        return ($settings -join '|')+"|tables=$count"
    }
    if([int]$app.Query("NumTables()") -ne 14){throw 'Expected 14 tables'}
    $settings=@(foreach($code in 21..30){$app.Query("WindowInfo($report,$code)")})
    if($settings[0] -ne $queue -or $settings[1] -ne '1' -or $settings[2] -ne '1' -or $settings[3] -ne "$form"){throw "Printer settings rejected: $settings"}
    foreach($m in $settings[4..7]){if([Math]::Abs([double]$m-6) -gt 0.01){throw "Margins rejected: $settings"}}
    if($settings[8] -notin 'F','OFF','0' -or $settings[9] -notin 'T','ON','1'){throw 'Border or TrueColor mismatch'}
    return ($settings -join '|')
}
try {
    $queue=$env:AUDION_A1_TARGET
    if($queue -cnotin 'HP 7100 L','HP 7100 R'){throw 'Unexpected target'}
    $form=[int]$env:AUDION_A1_FORM
    $file=Join-Path ([Environment]::CurrentDirectory) 'report.wor'
    if(!(Test-Path -LiteralPath $file) -or $form -le 0){throw 'Missing prepared input'}
    $existing=@(Get-Process Mapinfow -ErrorAction SilentlyContinue|ForEach-Object {$_.Id})
    $app=New-Object ReportSession
    $new=@(Get-Process Mapinfow|Where-Object {$existing -notcontains $_.Id})
    if($new.Count -ne 1){throw 'No unique new MapInfo process'}
    $engine=$new[0]
    if($app.Owner([int]$app.Query('SystemInfo(9)')) -ne $engine.Id){throw 'MapInfo process mismatch'}
    if([int]$app.Query('NumTables()') -ne 0 -or [int]$app.Query('NumWindows()') -ne 0){throw 'Nonempty session'}
    $own=$true
    [Console]::WriteLine("OWN $($engine.Id) $($engine.StartTime.ToFileTimeUtc())")
    $app.Command('Run Application "'+$file+'"')
    $windows=[int]$app.Query('NumWindows()')
    $reports=@(for($i=1;$i -le $windows;$i++){
        $w=[int]$app.Query("WindowID($i)")
        if($app.Query("WindowInfo($w,3)") -eq '3'){$w}
    })
    if($reports.Count -ne 1){throw 'Expected a single layout'}
    $report=[int]$reports[0]
    $title=$env:AUDION_A1_TITLE
    if(!$title -or $title.IndexOfAny([IO.Path]::GetInvalidFileNameChars()) -ge 0 -or $title -notmatch '\.wor$'){throw 'Invalid report title'}
    $app.Command('Set Window '+$report+' Title "'+$title+'"')
    if($app.Query("WindowInfo($report,1)") -ne $title){throw 'Unexpected layout title'}
    $app.Command('Set Paper Units "mm"')
    $app.Command('Set CoordSys Layout Units "mm"')
    if($strip){
        $orient=if($strip.Orientation -eq 1){'Portrait'}else{'Landscape'}
        $m=$strip.Margins
        $app.Command('Set Window '+$report+' Printer Name "'+$queue+'" Orientation '+$orient+' Copies 1 Papersize '+$form+' Border Off TrueColor On Margins Left '+$m[0]+' Right '+$m[1]+' Top '+$m[2]+' Bottom '+$m[3]+' Units "mm"')
    }else{
    $app.Command('Set Window '+$report+' Printer Name "'+$queue+'" Orientation Portrait Copies 1 Papersize '+$form+' Border Off TrueColor On Margins Left 6 Right 6 Top 6 Bottom 6 Units "mm"')
    }
    $app.Command("Set Layout Window $report Extents (1,1) Pagebreaks On Frame Contents On")
    $settings=Test-ReportSettings
    if($env:AUDION_A1_RENDER -ceq '1'){
        if($env:AUDION_A1_ACTION -cne 'inspect'){throw 'Render only'}
        $png=Join-Path ([Environment]::CurrentDirectory) 'page.png'
        if(Test-Path -LiteralPath $png){throw 'Existing render'}
        $app.Command("Set Window $report Printer Export TrueColor On Dither Halftone Transparency Raster ROP Vector Device Antialiasing Off Threshold 0 MaskSize 2 Filter 2")
        $app.Command("Set Layout Window $report Extents (1,1) Pagebreaks Off Frame Contents On")
        $app.Command('Save Window '+$report+' As "'+$png+'" Type "PNG" Width 594 Units "mm" Height 841 Units "mm" Resolution 300')
        $settings=Test-ReportSettings
    }
    [Console]::WriteLine("READY $report $settings")
    $decision=[Console]::ReadLine()
    if($decision -eq "SEND $report" -and $env:AUDION_A1_ACTION -ceq 'confirmed'){
        $null=Test-ReportSettings
        [Console]::WriteLine('SUBMITTING')
        if($strip -and $strip.Interactive){
            $app.Restore([int]$app.Query("SystemInfo(9)"))
            $app.Command("PrintWin Window $report Interactive")
        }else{
            $app.Command("PrintWin Window $report")
        }
        [Console]::WriteLine('RETURNED')
    }
} catch {
    [Console]::Error.WriteLine($_.Exception.GetBaseException().Message)
    $result=2
} finally {
    if($own){try{$app.Command('End MapInfo')}catch{[Console]::Error.WriteLine($_.Exception.Message);$result=3}}
    if($app){$app.Release()}
}
exit $result
