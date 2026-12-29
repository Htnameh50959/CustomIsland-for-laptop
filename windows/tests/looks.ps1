# Photographs the settings pages and every island view with sample content, on a Windows machine meant for testing.
#   powershell -File looks.ps1 <Island.exe> <folder for the pictures>
param([string]$Exe, [string]$Out)
New-Item -ItemType Directory -Force $Out | Out-Null
try { Set-DisplayResolution -Width 1920 -Height 1080 -Force } catch { Write-Host "resolution: $_" }
Add-Type -AssemblyName System.Drawing, System.Windows.Forms, UIAutomationClient, UIAutomationTypes
Add-Type 'using System; using System.Runtime.InteropServices; public static class W { public struct R { public int L, T, Rr, B; } [DllImport("user32")] public static extern bool GetWindowRect(IntPtr h, out R r); [DllImport("user32")] public static extern bool SetProcessDPIAware(); [DllImport("user32")] public static extern bool SetForegroundWindow(IntPtr h); [DllImport("user32")] public static extern bool SetCursorPos(int x, int y); [DllImport("user32")] public static extern void mouse_event(uint f, int x, int y, uint d, UIntPtr e); [DllImport("user32", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string c, string t); }'
[W]::SetProcessDPIAware() | Out-Null
$ErrorActionPreference = 'Continue'
function Grab($name, $x, $y, $w, $h) { $b = New-Object Drawing.Bitmap $w, $h; $g = [Drawing.Graphics]::FromImage($b); $g.CopyFromScreen($x, $y, 0, 0, $b.Size); $b.Save("$Out\$name.png"); $g.Dispose(); $b.Dispose() }
function Stop-Island { Get-Process Island -ErrorAction SilentlyContinue | Stop-Process -Force; Start-Sleep -Milliseconds 400 }
function Win($title) { for ($i = 0; $i -lt 40; $i++) { $h = [W]::FindWindow([NullString]::Value, $title); if ($h -ne [IntPtr]::Zero) { return $h }; Start-Sleep -Milliseconds 250 }; Write-Host "no window $title"; [IntPtr]::Zero }
function Settings($name, $page, $look, $click) {
  Stop-Island; Start-Process $Exe "--settings $page --look $look"; $h = Win 'Custom Island'; [W]::SetForegroundWindow($h) | Out-Null; [W]::SetCursorPos(5, 500) | Out-Null; Start-Sleep 2
  if ($click) {
    $e = [Windows.Automation.AutomationElement]::FromHandle($h).FindFirst('Descendants', (New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::NameProperty), $click))
    if ($e) { $e.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke() } else { Write-Host "no $click" }; Start-Sleep 1
  }
  $r = New-Object W+R; [W]::GetWindowRect($h, [ref]$r) | Out-Null; Write-Host "$name $($r.L) $($r.T) $($r.Rr - $r.L) x $($r.B - $r.T)"; Grab "settings-$name" $r.L $r.T ($r.Rr - $r.L) ($r.B - $r.T)
}
foreach ($s in 'dark', 'light') { foreach ($p in 0, 1, 2) { Settings "$s-$p" $p $s }; Settings "$s-0-down" '0:2000' $s; Settings "$s-2-down" '2:2000' $s }
Settings 'search' 'search:show' dark; Settings 'combo' 0 dark 'Where the island sits'; Settings 'reset' 2 dark 'Reset all settings'
# the island: the same 680 x 330 cut as on Linux, at the top, or above the clock
[W]::SetCursorPos(5, 500) | Out-Null
$sw = [Windows.Forms.Screen]::PrimaryScreen.Bounds.Width; $sh = [Windows.Forms.Screen]::PrimaryScreen.Bounds.Height; Write-Host "screen $sw x $sh"
function View($name, $more, $corner) {
  Stop-Island; Start-Process $Exe "--tray $more"; Start-Sleep 5
  if ($corner) { Grab "island-$name" ($sw - 680) ($sh - 330) 680 330 } else { Grab "island-$name" ([int]($sw / 2 - 340)) 0 680 330 }
}
foreach ($v in 'idle', 'compact', 'expanded', 'osd', 'brightness', 'charge', 'status', 'dnd', 'unlocked', 'privacy', 'link', 'email', 'phone', 'text', 'secret', 'transfer', 'transfer-open', 'transfer-done', 'transfer-under', 'expanded-long', 'notif', 'notif-open', 'call') { View $v "--demo $v" }
foreach ($v in 'idle', 'compact', 'notif', 'expanded') { View "beside-$v" "--position beside-clock --demo $v" $true; View "replace-$v" "--position replace-clock --demo $v" $true }
View 'still-compact' '--demo compact --still'; View 'still-notif-open' '--demo notif-open --still'
Stop-Island
if (Select-String -Path "$env:LOCALAPPDATA\Island\log.txt" -Pattern 'CRASH|error:' -Quiet) { Write-Host 'FAIL  errors in the log'; $bad = 1 }
Copy-Item "$env:LOCALAPPDATA\Island\log.txt" $Out -ErrorAction SilentlyContinue; Get-Content "$env:LOCALAPPDATA\Island\log.txt" -ErrorAction SilentlyContinue | Select-Object -Last 40
exit [int]$bad
