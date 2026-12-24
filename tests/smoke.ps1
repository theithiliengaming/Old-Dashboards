# Starts a program, takes a picture of the screen, and fails if it closed by itself or wrote a crash log.
param([string]$Exe, [string]$Shot, [string]$CrashLog, [int]$Seconds = 12, [string[]]$With = @(), [string[]]$Keys = @())
$ErrorActionPreference = 'Stop'
$path = Resolve-Path $Exe
$start = @{ FilePath = $path; WorkingDirectory = (Split-Path $path); PassThru = $true }
if ($With.Count) { $start.ArgumentList = $With }
$p = Start-Process @start
Start-Sleep -Seconds $Seconds
$p.Refresh()
Add-Type -AssemblyName System.Drawing, System.Windows.Forms
function Take([string]$Name) {
  $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
  $bmp = New-Object System.Drawing.Bitmap $b.Width, $b.Height
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $g.CopyFromScreen($b.Location, [System.Drawing.Point]::Empty, $b.Size)
  $bmp.Save((Join-Path (Get-Location) $Name), [System.Drawing.Imaging.ImageFormat]::Png)
  # The same picture in the log, as Co-Driver-App's build does, so it can be seen without a download.
  $jpg = New-Object System.IO.MemoryStream
  $bmp.Save($jpg, [System.Drawing.Imaging.ImageFormat]::Jpeg)
  $b64 = [Convert]::ToBase64String($jpg.ToArray())
  for ($i = 0; $i -lt $b64.Length; $i += 3000) { Write-Host ("SHOT|$Name|{0:D4}|{1}" -f ($i / 3000), $b64.Substring($i, [Math]::Min(3000, $b64.Length - $i))) }
}
Take $Shot
# Hotkeys, pressed while another window has focus: each step is a list of keys, then a picture.
$step = 0
if ($Keys.Count) { $other = Start-Process notepad -PassThru; Start-Sleep -Seconds 4 }
foreach ($press in $Keys) {
  $step++
  foreach ($k in $press.Split(' ')) { [System.Windows.Forms.SendKeys]::SendWait($k); Start-Sleep -Milliseconds 700 }
  Start-Sleep -Seconds 2
  Take ($Shot -replace '\.png$', "-keys$step.png")
}
if ($Keys.Count) { Stop-Process -Name notepad -Force -ErrorAction SilentlyContinue }
$p.Refresh()
$bad = $false
if ($CrashLog -and (Test-Path $CrashLog)) { Write-Host '--- crash.log'; Get-Content $CrashLog; $bad = $true }
if ($p.HasExited) { Write-Host "It closed by itself with code $($p.ExitCode)"; $bad = $true }
else { Write-Host "Running, window: '$($p.MainWindowTitle)', $([math]::Round($p.WorkingSet64 / 1MB)) MB"; Stop-Process -Id $p.Id -Force }
if ($bad) { exit 1 }
