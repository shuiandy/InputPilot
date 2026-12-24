# Switches a test instance (own settings, switching off) between the languages and checks that every page follows. ASCII only.
param([Parameter(Mandatory)]$Exe, [Parameter(Mandatory)]$Out)
Add-Type -AssemblyName System.Drawing,UIAutomationClient,UIAutomationTypes
Add-Type @'
using System;using System.Runtime.InteropServices;
public static class L{
[StructLayout(LayoutKind.Sequential)]public struct R{public int L,T,Rt,B;}
[DllImport("user32.dll")]public static extern bool GetWindowRect(IntPtr h,out R r);
[DllImport("user32.dll")]public static extern bool PrintWindow(IntPtr h,IntPtr dc,uint f);
[DllImport("user32.dll",CharSet=CharSet.Unicode)]public static extern IntPtr FindWindowExW(IntPtr p,IntPtr a,string c,string t);
[DllImport("user32.dll")]public static extern uint GetWindowThreadProcessId(IntPtr h,out uint p);
[DllImport("user32.dll")]public static extern bool SetProcessDpiAwarenessContext(IntPtr v);
public static IntPtr Find(string c,int pid){IntPtr h=IntPtr.Zero;while((h=FindWindowExW(IntPtr.Zero,h,c,null))!=IntPtr.Zero){uint p;GetWindowThreadProcessId(h,out p);if(p==pid)return h;}return h;}
}
'@
[void][L]::SetProcessDpiAwarenessContext([IntPtr]-4)
$A=[Windows.Automation.AutomationElement]; $any=[Windows.Automation.Condition]::TrueCondition
$texts=@{}; foreach($f in Get-ChildItem "$PSScriptRoot\..\src\InputPilot.Core\Languages\*.json"){ $texts[$f.BaseName]=Get-Content $f -Raw -Encoding utf8 | ConvertFrom-Json }
$data=Join-Path $Out 'data'; New-Item -ItemType Directory -Force $data | Out-Null
'{"Enabled":false,"Language":"zh-Hans","Apps":[{"Process":"chrome.exe","Name":"Google Chrome","State":"Chinese"},{"Process":"bad.exe","Name":"Bad","State":"Nonsense"}],"Sites":[{"Pattern":"github.com","State":"English"}],"Terminal":[{"Program":"pwsh","State":"English"}]}' | Set-Content "$data\config.json"
Remove-Item "$data\error.log" -ErrorAction SilentlyContinue
$env:INPUTPILOT_DATA=$data
$script:bad=0
function Check($name,$ok){ if(-not $ok){$script:bad++}; "$(if($ok){'ok  '}else{'FAIL'}) $name" }
function All($root){ $root.FindAll('Descendants',$any) }
function Shot($h,$n){$r=New-Object L+R;[void][L]::GetWindowRect($h,[ref]$r);$b=New-Object Drawing.Bitmap ($r.Rt-$r.L),($r.B-$r.T);$g=[Drawing.Graphics]::FromImage($b);$dc=$g.GetHdc();[void][L]::PrintWindow($h,$dc,2);$g.ReleaseHdc($dc);$b.Save("$Out\$n.png")}
function Open($i){ $nav=@(All $root | Where-Object {$_.Current.ClassName -match 'NavigationViewItem$'}); $nav[$i].GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select(); Start-Sleep -Milliseconds 700 }
$p=Start-Process $Exe -PassThru
try {
 $h=0; for($i=0;$i -lt 40 -and $h -eq 0;$i++){Start-Sleep -Milliseconds 250;$h=[L]::Find('WinUIDesktopWin32WindowClass',$p.Id)}
 if($h -eq 0){ 'FAIL no window; another test instance may be running'; exit 1 }
 Start-Sleep 2; $root=$A::FromHandle($h)
 $order=@($texts.Keys | Sort-Object -CaseSensitive); $pages='apps','sites','terminal','appearance','settings'
 foreach($code in @('zh-Hans')+@($order | Where-Object {$_ -ne 'zh-Hans'})+'zh-Hans'){
  $t=$texts[$code]
  Open 4
  $names=@(All $root | ForEach-Object {$_.Current.Name})
  if((Get-Content "$data\config.json" -Raw | ConvertFrom-Json).Language -ne $code){
   $combo=All $root | Where-Object {$_.Current.ClassName -eq 'ComboBox'} | Select-Object -First 1
   $combo.GetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern).Expand(); Start-Sleep -Milliseconds 400
   $mine=New-Object Windows.Automation.PropertyCondition ($A::ProcessIdProperty),($p.Id)
   $item=@($A::RootElement.FindAll('Children',$mine) | ForEach-Object { All $_ } | Where-Object {$_.Current.ClassName -eq 'ComboBoxItem' -and $_.Current.Name -eq $t.'language.name'})[0]
   $item.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select(); Start-Sleep 1
   Check "$code is saved" ((Get-Content "$data\config.json" -Raw | ConvertFrom-Json).Language -eq $code)
   $names=@(All $root | ForEach-Object {$_.Current.Name})
   Check "$code settings page changed at once" ($names -contains $t.'settings.startup')
  }
  $names=@(All $root | ForEach-Object {$_.Current.Name})
  Check "$code warning about the invalid rule" (@($names | Where-Object {$_ -like "*$($t.'problem.title')*"}).Count -gt 0)
  for($i=0;$i -lt 5;$i++){
   Open $i; Shot $h "$code-$($pages[$i])"
   $names=@(All $root | ForEach-Object {$_.Current.Name})
   Check "$code $($pages[$i])" (@($names | Where-Object {$_ -eq $t."$($pages[$i]).title"}).Count -ge 2)
   if($code -eq 'en'){ $left=@($names | Where-Object {$_ -match '[\u4e00-\u9fff]'} | Select-Object -Unique); if($left){ "     still Chinese: $($left -join ' | ')" } }
   if($i -ge 3){
    $scroll=All $root | Where-Object {$_.Current.ClassName -eq 'ScrollViewer' -and $_.GetCurrentPropertyValue([Windows.Automation.ScrollPattern]::VerticallyScrollableProperty)} | Select-Object -First 1
    if($scroll){ $scroll.GetCurrentPattern([Windows.Automation.ScrollPattern]::Pattern).SetScrollPercent(-1,100); Start-Sleep -Milliseconds 500; Shot $h "$code-$($pages[$i])-end" }
   }
  }
 }
 # Started in English, the texts that come with WinUI have to be English as well.
 Stop-Process -Id $p.Id; $p.WaitForExit()
 (Get-Content "$data\config.json" -Raw) -replace '"Language": "[^"]*"','"Language": "en"' | Set-Content "$data\config.json"
 $p=Start-Process $Exe -PassThru
 $h=0; for($i=0;$i -lt 40 -and $h -eq 0;$i++){Start-Sleep -Milliseconds 250;$h=[L]::Find('WinUIDesktopWin32WindowClass',$p.Id)}
 if($h -eq 0){ 'FAIL no window after the restart; another test instance may be running'; exit 1 }
 Start-Sleep 2; $root=$A::FromHandle($h); Open 4; Shot $h 'restart-en-settings'
 $bars=@(All $root | Where-Object {$_.Current.ClassName -eq 'ScrollBar'} | ForEach-Object {$_.Current.Name})
 Check "WinUI texts follow after a restart ($($bars -join ', '))" (-not ($bars -match '[\u4e00-\u9fff]'))
 Check 'no logged errors' (-not (Test-Path "$data\error.log"))
 if(Test-Path "$data\error.log"){Get-Content "$data\error.log" -TotalCount 20}
} finally { if(-not $p.HasExited){Stop-Process -Id $p.Id} }
exit $script:bad
