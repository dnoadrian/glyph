param([string]$OutDir = "$PSScriptRoot\..\shots", [string[]]$Flowers = @("rose", "poppy", "daffodil", "hibiscus"))
# Cycles the live wallpaper through the flowers and saves a centre crop of each.
Add-Type -AssemblyName System.Drawing, System.Windows.Forms
$glyph = "$PSScriptRoot\..\dist\app\glyph.exe"
New-Item -ItemType Directory -Force $OutDir | Out-Null
$shell = New-Object -ComObject Shell.Application
$shell.MinimizeAll()
Start-Sleep -Milliseconds 1200
foreach ($f in $Flowers) {
  & $glyph set flower $f | Out-Null
  Start-Sleep -Milliseconds 2500
  $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
  $bmp = New-Object System.Drawing.Bitmap $b.Width, $b.Height
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $g.CopyFromScreen($b.Location, [System.Drawing.Point]::Empty, $b.Size)
  $g.Dispose()
  $cw = 1100; $ch = 900
  $crop = $bmp.Clone((New-Object System.Drawing.Rectangle (($b.Width - $cw) / 2), (($b.Height - $ch) / 2), $cw, $ch), $bmp.PixelFormat)
  $crop.Save("$OutDir\$f.png", [System.Drawing.Imaging.ImageFormat]::Png)
  $crop.Dispose(); $bmp.Dispose()
}
$shell.UndoMinimizeALL()
"shots in $OutDir"
