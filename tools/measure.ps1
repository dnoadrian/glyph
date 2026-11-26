param([int]$Seconds = 6, [string]$OutDir = "$PSScriptRoot\..\shots")
# Shows the desktop, measures glyphd CPU/RAM while it animates, grabs two frames, restores.
Add-Type -AssemblyName System.Drawing, System.Windows.Forms
function Grab($path) {
  $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
  $bmp = New-Object System.Drawing.Bitmap $b.Width, $b.Height
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $g.CopyFromScreen($b.Location, [System.Drawing.Point]::Empty, $b.Size)
  $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png); $g.Dispose(); $bmp.Dispose()
}
$shell = New-Object -ComObject Shell.Application
$shell.MinimizeAll()
Start-Sleep -Milliseconds 1500
$p = Get-Process glyphd
$c0 = $p.TotalProcessorTime; $t0 = Get-Date
Grab "$OutDir\anim_a.png"
Start-Sleep -Milliseconds 700
Grab "$OutDir\anim_b.png"
Start-Sleep -Seconds ($Seconds - 1)
$p.Refresh()
$cpu = ($p.TotalProcessorTime - $c0).TotalSeconds / ((Get-Date) - $t0).TotalSeconds / [Environment]::ProcessorCount * 100
$status = & "$PSScriptRoot\..\dist\app\glyph.exe" status 2>$null
$shell.UndoMinimizeALL()
"CPU while animating: {0:0.00}% of all cores   RAM: {1} MB   private: {2} MB" -f $cpu, [int]($p.WorkingSet64/1MB), [int]($p.PrivateMemorySize64/1MB)
