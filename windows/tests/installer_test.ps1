# Installs, starts, updates and removes Island on a Windows machine meant for testing (it changes the account it runs in).
#   powershell -File installer_test.ps1 <Island-Setup.exe> <folder for screenshots>
param([string]$Setup, [string]$Shots)
$bad = 0
function Check($ok, $what) { if ($ok) { Write-Host "PASS  $what" } else { Write-Host "FAIL  $what"; $script:bad++ } }
function Shot($name) {
  Add-Type -AssemblyName System.Windows.Forms, System.Drawing
  $r = [System.Windows.Forms.SystemInformation]::VirtualScreen; $b = New-Object System.Drawing.Bitmap $r.Width, $r.Height
  $g = [System.Drawing.Graphics]::FromImage($b)
  try { $g.CopyFromScreen($r.Location, [System.Drawing.Point]::Empty, $r.Size); $b.Save((Join-Path $Shots "$name.png")) } catch { Write-Host "no screenshot: $_" }
}
function Text($window) {
  $all = $window.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
  ($all | ForEach-Object { $_.Current.Name; $p = $null; if ($_.TryGetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern, [ref]$p)) { $p.Current.Value } }) -join "`n"
}
function Windows($id) { [System.Windows.Automation.AutomationElement]::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children, (New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::ProcessIdProperty), $id)) }
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
New-Item -ItemType Directory -Force $Shots | Out-Null
$exe = "$env:LOCALAPPDATA\Programs\Island\Island.exe"; $data = "$env:LOCALAPPDATA\Island"
$start = "$env:APPDATA\Microsoft\Windows\Start Menu\Programs\Island.lnk"; $desk = Join-Path ([Environment]::GetFolderPath('Desktop')) 'Island.lnk'
$reg = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\Island'; $run = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'

$p = Start-Process $Setup '/S' -PassThru -Wait
Check ($p.ExitCode -eq 0 -and (Test-Path $exe)) 'installs without questions'
Check (Test-Path $start) 'is in the Start menu'
$r = Get-ItemProperty $reg -ErrorAction SilentlyContinue
Check ($r.DisplayName -eq 'Island' -and (Get-Item $exe).VersionInfo.ProductVersion.StartsWith($r.DisplayVersion)) "is listed under installed apps ($($r.DisplayVersion))"

New-Item -ItemType Directory -Force $data | Out-Null; Set-Content "$data\settings.json" '{"RespectDnd":false}'       # Do Not Disturb is on on these machines
Start-Process $start
$text = ''; for ($i = 0; $i -lt 40 -and $text -notmatch 'Notifications'; $i++) {
  Start-Sleep 1; $app = Get-Process Island -ErrorAction SilentlyContinue | Select-Object -First 1
  if ($app) { $text = (Windows $app.Id | ForEach-Object { Text $_ }) -join "`n" }
}
Start-Sleep 2; Shot 'installed'
Check ($null -ne $app) 'starts from the Start menu'
Check ($text -match 'Notifications') 'and shows its settings'
$m = $null; Check ([Threading.Mutex]::TryOpenExisting('Local\Island-running', [ref]$m)) 'says that it is running'; if ($m) { $m.Dispose() }
Check ((Get-ItemProperty $run).Island -eq "`"$exe`" --tray") 'starts with Windows'

# PhoneLink hands its notifications over, and the buttons answer it.
Add-Type 'using System.Runtime.InteropServices; public static class Mouse { [DllImport("user32")] public static extern bool SetCursorPos(int x, int y); [DllImport("user32")] public static extern void mouse_event(uint f, int x, int y, uint d, System.IntPtr e); }'
function Find($name) { Windows $app.Id | ForEach-Object { $_.FindFirst([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::NameProperty), $name)) } | Select-Object -First 1 }
try {
  $pipe = New-Object System.IO.Pipes.NamedPipeClientStream '.', 'staad.Island.notes', 'InOut', 'Asynchronous'; $pipe.Connect(3000)
  $r = New-Object System.IO.StreamReader $pipe; $w = New-Object System.IO.StreamWriter $pipe; $w.AutoFlush = $true
  $w.Write('{"app":"Chat","title":"Asha","text":"Lunch?","reply":true,"open":true,"dismiss":true}' + "`n")
  $said = $r.ReadLineAsync(); Check ($said.Wait(4000) -and $said.Result -eq 'shown') 'shows a notification from PhoneLink'
  Start-Sleep 2; $at = (Find 'Asha').Current.BoundingRectangle; [Mouse]::SetCursorPos([int]($at.X + 5), [int]($at.Y + 5)) | Out-Null; Start-Sleep -Milliseconds 300
  [Mouse]::mouse_event(2, 0, 0, 0, [IntPtr]::Zero); [Mouse]::mouse_event(4, 0, 0, 0, [IntPtr]::Zero); Start-Sleep 2; Shot 'from-phone'
  $b = Find 'Dismiss'; $said = $r.ReadLineAsync(); $b.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
  Check ($said.Wait(4000) -and $said.Result -eq 'dismiss') 'and tells PhoneLink which button was pressed'; $pipe.Dispose()
} catch { Check $false "PhoneLink's notifications: $_" }

Set-Content "$data\keep.txt" 'x'; if (-not (Test-Path $run)) { New-Item $run | Out-Null }; Set-ItemProperty $run Island '"C:\old\Island.exe" --tray'
$p = Start-Process $Setup '/S' -PassThru -Wait
Check ($p.ExitCode -eq 0 -and $app.HasExited) 'an update closes the running app'
Check (Test-Path "$data\keep.txt") 'and keeps the settings'
Check ((Get-ItemProperty $run).Island -eq "`"$exe`" --tray") 'starting with Windows leads to the installed app'
Check (-not (Test-Path $desk)) 'nothing is put on the desktop unless asked'
Remove-ItemProperty $run Island; $p = Start-Process $Setup '/S' -PassThru -Wait
Check ($null -eq (Get-ItemProperty $run).Island) 'an update leaves starting with Windows off when it was turned off'

Start-Process "$env:LOCALAPPDATA\Programs\Island\Uninstall.exe" '/S' -Wait
for ($i = 0; $i -lt 20 -and (Test-Path (Split-Path $exe)); $i++) { Start-Sleep 1 }       # it goes on as a copy of itself
Check (-not (Test-Path (Split-Path $exe)) -and -not (Test-Path $start) -and -not (Test-Path $reg)) 'uninstalling removes it'
Check ($null -eq (Get-ItemProperty $run).Island) 'also from starting with Windows'
Check (Test-Path "$data\keep.txt") 'and leaves the settings unless asked'
Copy-Item "$data\log.txt" $Shots -ErrorAction SilentlyContinue; Get-Content "$data\log.txt" -ErrorAction SilentlyContinue
if ($bad) { Write-Host "installer: $bad FAILED" } else { Write-Host 'installer: all passed' }
exit $bad
