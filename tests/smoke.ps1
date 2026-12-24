# Starts a program, takes a picture of the screen, and fails if it closed by itself or wrote a crash log.
param([string]$Exe, [string]$Shot, [string]$CrashLog, [int]$Seconds = 12)
$ErrorActionPreference = 'Stop'
$path = Resolve-Path $Exe
$p = Start-Process -FilePath $path -WorkingDirectory (Split-Path $path) -PassThru
Start-Sleep -Seconds $Seconds
$p.Refresh()
Add-Type -AssemblyName System.Drawing, System.Windows.Forms
$b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
$bmp = New-Object System.Drawing.Bitmap $b.Width, $b.Height
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.CopyFromScreen($b.Location, [System.Drawing.Point]::Empty, $b.Size)
$bmp.Save((Join-Path (Get-Location) $Shot), [System.Drawing.Imaging.ImageFormat]::Png)
$bad = $false
if ($CrashLog -and (Test-Path $CrashLog)) { Write-Host '--- crash.log'; Get-Content $CrashLog; $bad = $true }
if ($p.HasExited) { Write-Host "It closed by itself with code $($p.ExitCode)"; $bad = $true }
else { Write-Host "Running, window: '$($p.MainWindowTitle)', $([math]::Round($p.WorkingSet64 / 1MB)) MB"; Stop-Process -Id $p.Id -Force }
if ($bad) { exit 1 }
