# Drives an isolated test instance (own settings, switching off) and checks tray, pages and saving.
param([Parameter(Mandatory)]$Exe, [Parameter(Mandatory)]$Out, $Probe)
Add-Type -AssemblyName System.Drawing,UIAutomationClient,UIAutomationTypes
Add-Type @'
using System;using System.Runtime.InteropServices;
public static class W{
[StructLayout(LayoutKind.Sequential)]public struct R{public int L,T,Rt,B;}
[StructLayout(LayoutKind.Sequential)]public struct ID{public int cb;public IntPtr h;public uint id;public Guid g;}
[DllImport("user32.dll")]public static extern bool GetWindowRect(IntPtr h,out R r);
[DllImport("user32.dll")]public static extern uint GetDpiForWindow(IntPtr h);
[DllImport("user32.dll")]public static extern bool PrintWindow(IntPtr h,IntPtr dc,uint f);
[DllImport("user32.dll",CharSet=CharSet.Unicode)]public static extern IntPtr FindWindowExW(IntPtr p,IntPtr a,string c,string t);
[DllImport("user32.dll")]public static extern bool IsWindowVisible(IntPtr h);
[DllImport("user32.dll")]public static extern bool SetWindowPos(IntPtr h,IntPtr a,int x,int y,int w,int t,uint f);
[DllImport("user32.dll")]public static extern bool SetForegroundWindow(IntPtr h);
public static IntPtr Find(string c,int pid){IntPtr h=IntPtr.Zero;while((h=FindWindowExW(IntPtr.Zero,h,c,null))!=IntPtr.Zero){uint p;GetWindowThreadProcessId(h,out p);if(p==pid)return h;}return h;}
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
'{"Enabled":false,"Language":"zh-Hans","Apps":[{"Process":"chrome.exe","Name":"Google Chrome","State":"Chinese","EnglishPunctuation":true},{"Process":"bad.exe","Name":"Bad","State":"Nonsense"},{"Process":"notrunning.exe","Name":"Not running","State":"English"}],"Sites":[{"Pattern":"github.com","State":"English"}]}' | Set-Content "$data\config.json"
Remove-Item "$data\error.log" -ErrorAction SilentlyContinue
$env:INPUTPILOT_DATA=$data
$script:bad=0; $script:total=0
function Check($name,$ok){ $script:total++; if(-not $ok){$script:bad++}; "$(if($ok){'ok  '}else{'FAIL'}) $name" }
function Shot($h,$n){$r=New-Object W+R;[void][W]::GetWindowRect($h,[ref]$r);$b=New-Object Drawing.Bitmap ($r.Rt-$r.L),($r.B-$r.T);$g=[Drawing.Graphics]::FromImage($b);$dc=$g.GetHdc();[void][W]::PrintWindow($h,$dc,2);$g.ReleaseHdc($dc);$b.Save("$Out\$n.png")}
function Config { Get-Content "$data\config.json" -Raw | ConvertFrom-Json }
function U([int[]]$codes){ -join ($codes | ForEach-Object { [char]$_ }) }
function Pick($combo,$index){ $e=$combo.GetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern); $e.Expand(); Start-Sleep -Milliseconds 400
 $items=@($A::RootElement.FindAll('Children',$mine) | ForEach-Object { All $_ } | Where-Object {$_.Current.ClassName -eq 'ComboBoxItem'})
 if($items.Count -gt $index){ $items[$index].GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select() }; Start-Sleep -Milliseconds 100; try{$e.Collapse()}catch{} }
function All($root){ $root.FindAll('Descendants',[Windows.Automation.Condition]::TrueCondition) }
$p=Start-Process $Exe -PassThru
try {
 $h=0; for($i=0;$i -lt 40 -and $h -eq 0;$i++){Start-Sleep -Milliseconds 250;$h=[W]::Find('WinUIDesktopWin32WindowClass',$p.Id)}
 Check 'window opens' ($h -ne 0)
 Start-Sleep 2
 $tray=[W]::Find('InputPilot.Tray',$p.Id)
 $rect=[W]::Tray($tray)
 Check "tray icon registered (hwnd $tray, result 0x$($rect.ToString('X')))" ($tray -ne 0 -and $rect -ge 0)
 Shot $h 'apps'
 $root=$A::FromHandle($h)
 Check 'the invalid rule is named, the others are there' (@(All $root | Where-Object {$_.Current.Name -match 'Apps\[1\]'}).Count -gt 0 -and @(All $root | Where-Object {$_.Current.Name -eq 'Not running'}).Count -gt 0)
 $add=All $root | Where-Object {$_.Current.ClassName -eq 'Button' -and $_.Current.Name -eq "$([char]0x6DFB)$([char]0x52A0)$([char]0x7A0B)$([char]0x5E8F)"} | Select-Object -First 1
 $add.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep 1
 $mine=New-Object Windows.Automation.PropertyCondition ($A::ProcessIdProperty),($p.Id)
 $items=@($A::RootElement.FindAll('Children',$mine) | ForEach-Object { All $_ } | Where-Object {$_.Current.ClassName -eq 'MenuFlyoutItem'})
 Check "add-program menu lists $($items.Count) entries" ($items.Count -gt 1)
 if($items.Count){ $items[0].GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep 1 }
 Check 'picked program is saved' ((Config).Apps.Count -eq 3)
 $toggle=[Windows.Automation.TogglePattern]::Pattern
 $boxes=@(All $root | Where-Object {$_.Current.ClassName -eq 'CheckBox'})
 Check 'saved punctuation setting is shown' ($boxes.Count -eq 8 -and $boxes[2].GetCurrentPattern($toggle).Current.ToggleState -eq 'On' -and $boxes[4].GetCurrentPattern($toggle).Current.ToggleState -eq 'Off')
 $boxes[5].GetCurrentPattern($toggle).Toggle(); Start-Sleep 1
 Check 'hiding the badge for a program is saved' ((Config).Apps[1].HideIndicator -eq $true)
 $boxes=@(All $root | Where-Object {$_.Current.ClassName -eq 'CheckBox'})
 $boxes[4].GetCurrentPattern($toggle).Toggle(); Start-Sleep 1
 Check 'punctuation setting is saved' ((Config).Apps[1].EnglishPunctuation -eq $true)
 $nav=@(All $root | Where-Object {$_.Current.ClassName -match 'NavigationViewItem$'})
 $nav[1].GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select(); Start-Sleep 1
 $box=All $root | Where-Object {$_.Current.ClassName -eq 'TextBox'} | Select-Object -First 1
 $box.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue('https://zhihu.com/hot?x=1')
 $btn=All $root | Where-Object {$_.Current.ClassName -eq 'Button' -and $_.Current.Name -eq "$([char]0x6DFB)$([char]0x52A0)"} | Select-Object -First 1
 $btn.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep 1
 Check 'typed website is saved' ((Config).Sites.Pattern -contains 'zhihu.com/hot')
 $combo=@(All $root | Where-Object {$_.Current.ClassName -eq 'ComboBox'})
 Pick $combo[0] 2
 $value=$box.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern); $press=$btn.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern)
 $value.SetValue('mail\.(('); $press.Invoke(); Start-Sleep -Milliseconds 400
 $value.SetValue('^mail\.example\.com/.*compose'); $press.Invoke(); Start-Sleep 1
 $sites=(Config).Sites
 Check 'expression is saved, a broken one refused' ($sites.Count -eq 3 -and $sites[2].Kind -eq 'Regex')
 $on=@(All $root | Where-Object {$_.Current.ClassName -eq 'ToggleSwitch'})
 $on[0].GetCurrentPattern($toggle).Toggle(); Start-Sleep 1
 Check 'switching a rule off is saved' ((Config).Sites[0].Enabled -eq $false -and (Config).Sites[0].State -eq 'English')
 Shot $h 'sites'
 $nav[2].GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select(); Start-Sleep 1
 $box=All $root | Where-Object {$_.Current.ClassName -eq 'TextBox'} | Select-Object -First 1
 $btn=All $root | Where-Object {$_.Current.ClassName -eq 'Button' -and $_.Current.Name -eq "$([char]0x6DFB)$([char]0x52A0)"} | Select-Object -First 1
 foreach($name in 'Claude.exe','pwsh','C:\bad path'){ $box.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue($name); $btn.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep -Milliseconds 500 }
 Check 'terminal programs are saved, a path is refused' (((Config).Terminal.Program -join ',') -eq 'Claude,pwsh')
 Shot $h 'terminal'
 $nav[3].GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select(); Start-Sleep 1
 Shot $h 'appearance'
 $combo=@(All $root | Where-Object {$_.Current.ClassName -eq 'ComboBox'})
 $badge=[W]::Find('InputPilot.Indicator',$p.Id); $wr=New-Object W+R; [void][W]::GetWindowRect($h,[ref]$wr)
 $names='Caret','Mouse','WindowTop','WindowCenter','BottomCenter','ScreenTopRight','ScreenBottomRight'; $seen=@()
 foreach($i in 1,2,3,4,5,6,0){
  Pick $combo[3] $i
  $shown=$false; for($t=0;$t -lt 12 -and -not $shown;$t++){ $shown=[W]::IsWindowVisible($badge); if(-not $shown){Start-Sleep -Milliseconds 50} }
  $b=New-Object W+R; [void][W]::GetWindowRect($badge,[ref]$b); $seen+="$($b.L),$($b.T)"
  Check "badge at $($names[$i]): $($b.L),$($b.T) size $($b.Rt-$b.L)x$($b.B-$b.T)" ($shown -and (Config).Indicator -eq $names[$i])
  if($i -eq 3){ $bmp=New-Object Drawing.Bitmap ($b.Rt-$b.L),($b.B-$b.T); [Drawing.Graphics]::FromImage($bmp).CopyFromScreen($b.L,$b.T,0,0,$bmp.Size); $bmp.Save("$Out\badge.png") }
 }
 Check 'each fixed position is a different place' (@($seen[1..5] | Select-Object -Unique).Count -eq 5)
 function Snap($name){ $shown=$false; for($t=0;$t -lt 20 -and -not $shown;$t++){ $shown=[W]::IsWindowVisible($badge); if(-not $shown){Start-Sleep -Milliseconds 50} }
  Start-Sleep -Milliseconds 100; $b=New-Object W+R; [void][W]::GetWindowRect($badge,[ref]$b); $script:width=$b.Rt-$b.L
  $bmp=New-Object Drawing.Bitmap $script:width,($b.B-$b.T); [Drawing.Graphics]::FromImage($bmp).CopyFromScreen($b.L,$b.T,0,0,$bmp.Size); $bmp.Save("$Out\badge-$name.png"); $script:middle=$bmp.GetPixel([int](3*$bmp.Height/26),[int]($bmp.Height/2)).Name }
 Pick $combo[1] 1; Snap 'name'
 Check "badge shows the name, $width wide" ($width -gt 60 -and (Config).IndicatorContent -eq 'Name')
 Pick $combo[0] 4; Snap 'dark'
 Check "dark scheme ($middle)" ($middle -eq 'ff2b2b2b' -and (Config).IndicatorScheme -eq 'Dark')
 $plain=$width; Pick $combo[2] 1; Snap 'icon'
 Check "icon is shown, $($width-$plain) wider" ($width -gt $plain -and (Config).IndicatorIcon -eq $true)
 Pick $combo[2] 2; Snap 'icon-tinted'
 Check 'icon in the color of the text is saved' ((Config).IndicatorIcon -eq $true -and (Config).IndicatorIconTinted -eq $true)
 $own=All $root | Where-Object {$_.Current.ClassName -eq 'TextBox'} | Select-Object -First 1
 $own.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue('Hello'); Start-Sleep -Milliseconds 700; Snap 'own'
 Check 'own text is saved' (@((Config).IndicatorTexts)[0].Text -eq 'Hello')
 # the first 11 colors are for all states, the next 11 for the first state
 $colors=@(All $root | Where-Object {$_.Current.ClassName -eq 'Button' -and $_.Current.Name -match '#[0-9A-F]{6}.*#[0-9A-F]{6}'})
 $colors[2].GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep -Milliseconds 100; Snap 'all'
 Check "one color for all states ($middle)" ($middle -eq 'ff2e8b57' -and (Config).IndicatorScheme -eq 'Custom' -and (Config).IndicatorCustom.Color -eq '#2E8B57')
 $colors[11+8].GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep -Milliseconds 100; Snap 'state'
 $chosen=@((Config).IndicatorColors)[0]
 Check "a color for one state ($($chosen.Color) $($chosen.TextColor))" ($chosen.Color -eq '#FFD54A' -and $chosen.TextColor -eq '#000000')
 Shot $h 'appearance-changed'
 $scroll=All $root | Where-Object {$_.Current.ClassName -eq 'ScrollViewer' -and $_.GetCurrentPropertyValue([Windows.Automation.ScrollPattern]::VerticallyScrollableProperty)} | Select-Object -First 1
 if($scroll){ $scroll.GetCurrentPattern([Windows.Automation.ScrollPattern]::Pattern).SetScrollPercent(-1,100); Start-Sleep 1 }
 Shot $h 'appearance-end'
 Start-Sleep 2; Check 'badge disappears again' (-not [W]::IsWindowVisible($badge))
 $nav[4].GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select(); Start-Sleep 1
 Shot $h 'settings'
 $keys=All $root | Where-Object {$_.Current.ClassName -eq 'Button' -and $_.Current.Name -match "$([char]0x70B9)$([char]0x51FB)"} | Select-Object -First 1
 $keys.SetFocus(); $keys.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep 1
 if([W]::GetForegroundWindow() -eq $h){
  foreach($k in 0x11,0x10,0x78){[W]::keybd_event($k,0,0,0)}; foreach($k in 0x78,0x10,0x11){[W]::keybd_event($k,0,2,0)}; Start-Sleep 1
  $s=(Config).Shortcuts
  Check "recorded shortcut is saved ($($s.Action) $($s.Keys))" ($s.Action -eq 'Chinese' -and $s.Keys -eq 'Ctrl+Shift+F9')
 } else { Check 'recorded shortcut (window was not in front)' $false }
 $keys=All $root | Where-Object {$_.Current.ClassName -eq 'Button' -and $_.Current.Name -match "$([char]0x70B9)$([char]0x51FB)"} | Select-Object -First 1
 $keys.SetFocus(); $keys.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep 1
 if([W]::GetForegroundWindow() -eq $h){
  [W]::keybd_event(0xA3,0x1D,1,0); Start-Sleep -Milliseconds 40; [W]::keybd_event(0xA3,0x1D,3,0); Start-Sleep 2
  Check "single modifier tap is recorded ($((Config).Shortcuts[1].Keys))" ((Config).Shortcuts[1].Keys -eq 'RCtrl')
 } else { Check 'recorded tap (window was not in front)' $false }
 $scroll=All $root | Where-Object {$_.Current.ClassName -eq 'ScrollViewer' -and $_.GetCurrentPropertyValue([Windows.Automation.ScrollPattern]::VerticallyScrollableProperty)} | Select-Object -First 1
 if($scroll){ $scroll.GetCurrentPattern([Windows.Automation.ScrollPattern]::Pattern).SetScrollPercent(-1,100); Start-Sleep 1 }
 Shot $h 'settings-end'
 if($Probe){
  $nav[3].GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select(); Start-Sleep 1
  $combo=@(All $root | Where-Object {$_.Current.ClassName -eq 'ComboBox'}); Pick $combo[3] 4
  $always=@(All $root | Where-Object {$_.Current.ClassName -eq 'ToggleSwitch'})[0]; $always.GetCurrentPattern($toggle).Toggle(); Start-Sleep 1
  Check 'always showing is saved' ((Config).IndicatorAlways -eq $true)
  $other=Start-Process $Probe 'window' -PassThru
  try {
   $w=0; for($i=0;$i -lt 40 -and $w -eq 0;$i++){ Start-Sleep -Milliseconds 100; $other.Refresh(); $w=$other.MainWindowHandle }
   [W]::keybd_event(0x87,0,0,0); [W]::keybd_event(0x87,0,2,0); [void][W]::SetForegroundWindow($w); Start-Sleep 3
   if([W]::GetForegroundWindow() -eq $w){
    $r1=New-Object W+R; [void][W]::GetWindowRect($badge,[ref]$r1); $o=New-Object W+R; [void][W]::GetWindowRect($w,[ref]$o)
    Check 'lasting badge stays, inside the window' ([W]::IsWindowVisible($badge) -and $r1.L -gt $o.L -and $r1.Rt -lt $o.Rt -and $r1.T -gt $o.T -and $r1.B -lt $o.B)
    [void][W]::SetWindowPos($w,[IntPtr]0,$o.L-150,$o.T-120,0,0,0x15); Start-Sleep -Milliseconds 600
    $r2=New-Object W+R; [void][W]::GetWindowRect($badge,[ref]$r2)
    Check "it follows the window ($($r2.L-$r1.L),$($r2.T-$r1.T))" ($r2.L-$r1.L -eq -150 -and $r2.T-$r1.T -eq -120)
    [void][W]::SetForegroundWindow($h); Start-Sleep 1
    Check 'it hides behind other windows' (-not [W]::IsWindowVisible($badge))
   } else { Check 'lasting badge (window was not in front)' $false }
  } finally { if(-not $other.HasExited){ Stop-Process -Id $other.Id } }
 }
 # Recheck controls that used to be present in the UI tree but clipped in a narrow window.
 $scale=[W]::GetDpiForWindow($h)/96
 [void][W]::SetWindowPos($h,[IntPtr]0,0,0,[int](610*$scale),[int](610*$scale),0x16)
 Start-Sleep -Milliseconds 500
 foreach($i in 1,2){
  $nav[$i].GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select(); Start-Sleep -Milliseconds 500
  $field=All $root | Where-Object {$_.Current.ClassName -eq 'TextBox'} | Select-Object -First 1
  $name=if($i -eq 1){'sites'}else{'terminal'}
  Check "narrow $name input has room for typing" ($field.Current.BoundingRectangle.Width / $scale -ge 165)
  Shot $h "$name-narrow"
 }
 $nav[3].GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select(); Start-Sleep -Milliseconds 500
 $own=All $root | Where-Object {$_.Current.ClassName -eq 'TextBox'} | Select-Object -First 1
 $own.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue(([string][char]0x6587)*24); Start-Sleep 1
 $scroll=All $root | Where-Object {$_.Current.ClassName -eq 'ScrollViewer' -and $_.GetCurrentPropertyValue([Windows.Automation.ScrollPattern]::VerticallyScrollableProperty)} | Select-Object -First 1
 if($scroll){
  $pattern=$scroll.GetCurrentPattern([Windows.Automation.ScrollPattern]::Pattern)
  $view=$scroll.Current.BoundingRectangle
  $travel=$view.Height*(100/$pattern.Current.VerticalViewSize-1)
  $percent=$pattern.Current.VerticalScrollPercent+100*($own.Current.BoundingRectangle.Top-$view.Top-60*$scale)/$travel
  $pattern.SetScrollPercent(-1,[Math]::Clamp([double]$percent,0.0,100.0)); Start-Sleep -Milliseconds 500
 }
 $right=$root.Current.BoundingRectangle.Right
 foreach($suffix in (U @(0x6062,0x590D,0x9ED8,0x8BA4,0x989C,0x8272)), (U @(0x66F4,0x591A,0x989C,0x8272))){
  $button=All $root | Where-Object {$_.Current.ClassName -eq 'Button' -and $_.Current.Name.EndsWith($suffix) -and -not $_.Current.IsOffscreen -and $_.Current.BoundingRectangle.Top -ge $own.Current.BoundingRectangle.Top-2} | Select-Object -First 1
  $bounds=$button.Current.BoundingRectangle
  Check "narrow appearance button within window ($suffix)" ($button -and $bounds.Width / $scale -ge 75 -and $bounds.Right -le $right)
 }
 Shot $h 'appearance-narrow'
 [void][W]::PostMessageW($tray,0x8001,[IntPtr]0,[IntPtr]0x205); Start-Sleep 1
 $menu=[W]::Find('#32768',$p.Id)
 Check 'tray menu opens' ($menu -ne 0)
 if($menu -ne 0){ Shot $menu 'traymenu'; [void][W]::PostMessageW($tray,0x001F,[IntPtr]0,[IntPtr]0) }
 [void][W]::PostMessageW($h,0x0010,[IntPtr]0,[IntPtr]0); Start-Sleep 2; $p.Refresh()
 Check 'closing the window keeps it running' (-not $p.HasExited)
 "memory after closing: private $([int]($p.PrivateMemorySize64/1MB)) MB"
 Check 'no logged errors' (-not (Test-Path "$data\error.log"))
 "UI: $($script:total-$script:bad)/$script:total passed"
 if(Test-Path "$data\error.log"){Get-Content "$data\error.log" -TotalCount 20}
} finally { if(-not $p.HasExited){Stop-Process -Id $p.Id} }
exit $script:bad
