param([string]$Exe, [string]$Out, [string]$What = 'all')
New-Item -ItemType Directory -Force $Out | Out-Null
try { Set-DisplayResolution -Width 1920 -Height 1080 -Force } catch { Write-Host "resolution: $_" }
Add-Type -AssemblyName System.Drawing, System.Windows.Forms, UIAutomationClient, UIAutomationTypes
Add-Type 'using System; using System.Runtime.InteropServices; public static class W { public struct R { public int L, T, Rr, B; } [DllImport("user32")] public static extern bool GetWindowRect(IntPtr h, out R r); [DllImport("user32")] public static extern bool SetProcessDPIAware(); [DllImport("user32")] public static extern bool SetForegroundWindow(IntPtr h); [DllImport("user32")] public static extern bool SetCursorPos(int x, int y); [DllImport("user32")] public static extern void mouse_event(uint f, int x, int y, uint d, UIntPtr e); [DllImport("user32", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string c, string t); }'
[W]::SetProcessDPIAware() | Out-Null
$ErrorActionPreference = 'Continue'
function Grab($name, $x, $y, $w, $h) { $b = New-Object Drawing.Bitmap $w, $h; $g = [Drawing.Graphics]::FromImage($b); $g.CopyFromScreen($x, $y, 0, 0, $b.Size); $b.Save("$Out\$name.png"); $g.Dispose(); $b.Dispose() }
function Stop-Island { Get-Process Island -ErrorAction SilentlyContinue | Stop-Process -Force; Start-Sleep -Milliseconds 400 }
function Win($title) { for ($i = 0; $i -lt 40; $i++) { $h = [W]::FindWindow($null, $title); if ($h -ne [IntPtr]::Zero) { return $h }; Start-Sleep -Milliseconds 250 }; Write-Host "no window $title"; [IntPtr]::Zero }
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
Stop-Island
Copy-Item "$env:LOCALAPPDATA\Island\log.txt" $Out -ErrorAction SilentlyContinue; Get-Content "$env:LOCALAPPDATA\Island\log.txt" -ErrorAction SilentlyContinue | Select-Object -Last 40
