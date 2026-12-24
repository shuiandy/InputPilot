# Drives an isolated test instance (own settings, switching off) and checks tray, pages and saving.
param([Parameter(Mandatory)]$Exe, [Parameter(Mandatory)]$Out)
Add-Type -AssemblyName System.Drawing,UIAutomationClient,UIAutomationTypes
Add-Type @'
using System;using System.Runtime.InteropServices;
public static class W{
[StructLayout(LayoutKind.Sequential)]public struct R{public int L,T,Rt,B;}
[StructLayout(LayoutKind.Sequential)]public struct ID{public int cb;public IntPtr h;public uint id;public Guid g;}
[DllImport("user32.dll")]public static extern bool GetWindowRect(IntPtr h,out R r);
[DllImport("user32.dll")]public static extern bool PrintWindow(IntPtr h,IntPtr dc,uint f);
[DllImport("user32.dll",CharSet=CharSet.Unicode)]public static extern IntPtr FindWindowW(string c,string t);
[DllImport("user32.dll")]public static extern bool PostMessageW(IntPtr h,uint m,IntPtr w,IntPtr l);
[DllImport("user32.dll")]public static extern bool SetProcessDpiAwarenessContext(IntPtr v);
[DllImport("user32.dll")]public static extern uint GetWindowThreadProcessId(IntPtr h,out uint p);
[DllImport("user32.dll")]public static extern IntPtr GetForegroundWindow();
[DllImport("user32.dll")]public static extern void keybd_event(byte vk,byte scan,uint flags,IntPtr extra);
[DllImport("shell32.dll")]public static extern int Shell_NotifyIconGetRect(ref ID i,out R r);
public static int Tray(IntPtr h){var i=new ID{h=h,id=1};i.cb=Marshal.SizeOf(i);R r;return Shell_NotifyIconGetRect(ref i,out r);}
}
'@
[void][W]::SetProcessDpiAwarenessContext([IntPtr]-4)
$A=[Windows.Automation.AutomationElement]
$data=Join-Path $Out 'data'; New-Item -ItemType Directory -Force $data | Out-Null
'{"Enabled":false,"Apps":[{"Process":"chrome.exe","Name":"Google Chrome","State":"Chinese","EnglishPunctuation":true},{"Process":"notrunning.exe","Name":"Not running","State":"English"}],"Sites":[{"Pattern":"github.com","State":"English"}]}' | Set-Content "$data\config.json"
Remove-Item "$data\error.log" -ErrorAction SilentlyContinue
$env:INPUTPILOT_DATA=$data
$script:bad=0
function Check($name,$ok){ if(-not $ok){$script:bad++}; "$(if($ok){'ok  '}else{'FAIL'}) $name" }
function Shot($h,$n){$r=New-Object W+R;[void][W]::GetWindowRect($h,[ref]$r);$b=New-Object Drawing.Bitmap ($r.Rt-$r.L),($r.B-$r.T);$g=[Drawing.Graphics]::FromImage($b);$dc=$g.GetHdc();[void][W]::PrintWindow($h,$dc,2);$g.ReleaseHdc($dc);$b.Save("$Out\$n.png")}
function All($root){ $root.FindAll('Descendants',[Windows.Automation.Condition]::TrueCondition) }
$p=Start-Process $Exe -PassThru
try {
 $h=0; for($i=0;$i -lt 40 -and $h -eq 0;$i++){Start-Sleep -Milliseconds 250;$h=[W]::FindWindowW('WinUIDesktopWin32WindowClass','InputPilot')}
 Check 'window opens' ($h -ne 0)
 Start-Sleep 2
 $tray=[W]::FindWindowW('InputPilot.Tray',[NullString]::Value)
 $rect=[W]::Tray($tray)
 Check "tray icon registered (hwnd $tray, result 0x$($rect.ToString('X')))" ($tray -ne 0 -and $rect -ge 0)
 Shot $h 'apps'
 $root=$A::FromHandle($h)
 $add=All $root | Where-Object {$_.Current.ClassName -eq 'Button' -and $_.Current.Name -eq "$([char]0x6DFB)$([char]0x52A0)$([char]0x7A0B)$([char]0x5E8F)"} | Select-Object -First 1
 $add.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep 1
 $mine=New-Object Windows.Automation.PropertyCondition ($A::ProcessIdProperty),($p.Id)
 $items=@($A::RootElement.FindAll('Children',$mine) | ForEach-Object { All $_ } | Where-Object {$_.Current.ClassName -eq 'MenuFlyoutItem'})
 Check "add-program menu lists $($items.Count) entries" ($items.Count -gt 1)
 if($items.Count){ $items[0].GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep 1 }
 Check 'picked program is saved' ((Get-Content "$data\config.json" -Raw | ConvertFrom-Json).Apps.Count -eq 3)
 $toggle=[Windows.Automation.TogglePattern]::Pattern
 $boxes=@(All $root | Where-Object {$_.Current.ClassName -eq 'CheckBox'})
 Check 'saved punctuation setting is shown' ($boxes.Count -eq 4 -and $boxes[1].GetCurrentPattern($toggle).Current.ToggleState -eq 'On' -and $boxes[2].GetCurrentPattern($toggle).Current.ToggleState -eq 'Off')
 $boxes[2].GetCurrentPattern($toggle).Toggle(); Start-Sleep 1
 Check 'punctuation setting is saved' ((Get-Content "$data\config.json" -Raw | ConvertFrom-Json).Apps[1].EnglishPunctuation -eq $true)
 $nav=@(All $root | Where-Object {$_.Current.ClassName -match 'NavigationViewItem$'})
 $nav[1].GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select(); Start-Sleep 1
 $box=All $root | Where-Object {$_.Current.ClassName -eq 'TextBox'} | Select-Object -First 1
 $box.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue('https://zhihu.com/hot?x=1')
 $btn=All $root | Where-Object {$_.Current.ClassName -eq 'Button' -and $_.Current.Name -eq "$([char]0x6DFB)$([char]0x52A0)"} | Select-Object -First 1
 $btn.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep 1
 Check 'typed website is saved' ((Get-Content "$data\config.json" -Raw | ConvertFrom-Json).Sites.Pattern -contains 'zhihu.com/hot')
 Shot $h 'sites'
 $nav[2].GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select(); Start-Sleep 1
 $box=All $root | Where-Object {$_.Current.ClassName -eq 'TextBox'} | Select-Object -First 1
 $btn=All $root | Where-Object {$_.Current.ClassName -eq 'Button' -and $_.Current.Name -eq "$([char]0x6DFB)$([char]0x52A0)"} | Select-Object -First 1
 foreach($name in 'Claude.exe','pwsh','C:\bad path'){ $box.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue($name); $btn.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep -Milliseconds 500 }
 Check 'terminal programs are saved, a path is refused' (((Get-Content "$data\config.json" -Raw | ConvertFrom-Json).Terminal.Program -join ',') -eq 'Claude,pwsh')
 Shot $h 'terminal'
 $nav[3].GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select(); Start-Sleep 1
 $keys=All $root | Where-Object {$_.Current.ClassName -eq 'Button' -and $_.Current.Name -match "$([char]0x70B9)$([char]0x51FB)"} | Select-Object -First 1
 $keys.SetFocus(); $keys.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep 1
 if([W]::GetForegroundWindow() -eq $h){
  foreach($k in 0x11,0x10,0x78){[W]::keybd_event($k,0,0,0)}; foreach($k in 0x78,0x10,0x11){[W]::keybd_event($k,0,2,0)}; Start-Sleep 1
  $s=(Get-Content "$data\config.json" -Raw | ConvertFrom-Json).Shortcuts
  Check "recorded shortcut is saved ($($s.Action) $($s.Keys))" ($s.Action -eq 'Chinese' -and $s.Keys -eq 'Ctrl+Shift+F9')
 } else { Check 'recorded shortcut (window was not in front)' $false }
 Shot $h 'settings'
 [void][W]::PostMessageW($tray,0x8001,[IntPtr]0,[IntPtr]0x205); Start-Sleep 1
 $menu=[W]::FindWindowW('#32768',[NullString]::Value); $owner=0; if($menu -ne 0){[void][W]::GetWindowThreadProcessId($menu,[ref]$owner)}
 Check 'tray menu opens' ($owner -eq $p.Id)
 if($owner -eq $p.Id){ Shot $menu 'traymenu'; [void][W]::PostMessageW($tray,0x001F,[IntPtr]0,[IntPtr]0) }
 [void][W]::PostMessageW($h,0x0010,[IntPtr]0,[IntPtr]0); Start-Sleep 2; $p.Refresh()
 Check 'closing the window keeps it running' (-not $p.HasExited)
 "memory after closing: private $([int]($p.PrivateMemorySize64/1MB)) MB"
 Check 'no logged errors' (-not (Test-Path "$data\error.log"))
 if(Test-Path "$data\error.log"){Get-Content "$data\error.log" -TotalCount 20}
} finally { if(-not $p.HasExited){Stop-Process -Id $p.Id} }
exit $script:bad
