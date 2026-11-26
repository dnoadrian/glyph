# glyph app icon: a halftone planet. Grayscale only, transparent background.
#
# A sphere drawn as a 22 x 22 grid of round dots. Light comes from the upper left; on the lit
# side the dots are large and white, toward the night side they shrink and fade to dark grey
# (halftone). A tilted equator band is left out, which curves across the disc and makes the
# ball read as a planet. The same formula draws the logo inside the app with braille dots.
# Sizes >= 48 are drawn directly; 16..32 are scaled down from the 256 master.
# Writes src\glyph.ico, tools\logo-256.png and tools\logo-sheet.png.
Add-Type -AssemblyName System.Drawing
Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition @'
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
public static class HalftonePlanet
{
    static double[] Nrm(double x, double y, double z) { double l = Math.Sqrt(x*x+y*y+z*z); return new[]{x/l,y/l,z/l}; }
    static readonly double[] Light = Nrm(-0.62, -0.58, 0.53);
    static readonly double[] Axis = Nrm(0.30, -0.92, 0.26);
    const double BandW = 0.075;

    // brightness 0..1 at unit-disc position, or -1 where there is no dot
    public static double At(double dx, double dy)
    {
        double d2 = dx*dx + dy*dy;
        if (d2 > 1) return -1;
        double nz = Math.Sqrt(1 - d2);
        double lat = dx*Axis[0] + dy*Axis[1] + nz*Axis[2];
        if (Math.Abs(lat) < BandW) return -1;
        double lam = dx*Light[0] + dy*Light[1] + nz*Light[2];
        double t = Math.Max(0, Math.Min(1, (lam + 0.15) / 1.15));
        return t*t*(3 - 2*t);
    }

    public static Bitmap Render(int S, int N, double pad)
    {
        var bmp = new Bitmap(S, S, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.Transparent);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            double inner = S * (1 - 2 * pad), pitch = inner / N, o = S * pad;
            for (int j = 0; j < N; j++)
                for (int i = 0; i < N; i++)
                {
                    double dx = (i + 0.5) / N * 2 - 1, dy = (j + 0.5) / N * 2 - 1;
                    double b = At(dx * 1.04, dy * 1.04);
                    if (b < 0) continue;
                    double r = pitch * (0.13 + 0.34 * Math.Sqrt(b));
                    int v = (int)(58 + 196 * b);
                    using (var br = new SolidBrush(Color.FromArgb(v, v, v)))
                        g.FillEllipse(br, (float)(o + (i + 0.5) * pitch - r), (float)(o + (j + 0.5) * pitch - r), (float)(2*r), (float)(2*r));
                }
        }
        return bmp;
    }

    public static Bitmap Down(Bitmap src, int S)
    {
        var bmp = new Bitmap(S, S, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.Transparent);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(src, 0, 0, S, S);
        }
        return bmp;
    }
}
'@

$master = [HalftonePlanet]::Render(256, 22, 0.03)
$master.Save("$PSScriptRoot\logo-256.png", [System.Drawing.Imaging.ImageFormat]::Png)

$sizes = 16, 20, 24, 32, 48, 64, 128, 256
$pngs = @()
foreach ($s in $sizes) {
  $bmp = if ($s -ge 128) { [HalftonePlanet]::Render($s, 22, 0.03) }
         elseif ($s -ge 48) { [HalftonePlanet]::Render($s, [Math]::Max(11, [int]($s / 4.5)), 0.03) }
         else { [HalftonePlanet]::Down($master, $s) }
  $ms = New-Object System.IO.MemoryStream
  $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
  $bmp.Dispose()
  $pngs += , $ms.ToArray()
}
$o2 = New-Object System.IO.MemoryStream
$w = New-Object System.IO.BinaryWriter $o2
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
  $s = $sizes[$i]; $b = if ($s -ge 256) { 0 } else { $s }
  $w.Write([byte]$b); $w.Write([byte]$b); $w.Write([byte]0); $w.Write([byte]0)
  $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$pngs[$i].Length); $w.Write([uint32]$offset)
  $offset += $pngs[$i].Length
}
foreach ($p in $pngs) { $w.Write($p) }
[System.IO.File]::WriteAllBytes("$PSScriptRoot\..\src\glyph.ico", $o2.ToArray())

# preview sheet of all sizes on the terminal background, for checking
$sheet = New-Object System.Drawing.Bitmap 680, 300
$g = [System.Drawing.Graphics]::FromImage($sheet); $g.Clear([System.Drawing.Color]::FromArgb(11, 11, 11))
$x = 10
foreach ($i in 0..($sizes.Count - 1)) {
  $ms = New-Object System.IO.MemoryStream (, $pngs[$i]); $im = [System.Drawing.Image]::FromStream($ms)
  $g.DrawImage($im, $x, 20, $im.Width, $im.Height); $x += $im.Width + 12; $im.Dispose()
}
$g.Dispose(); $sheet.Save("$PSScriptRoot\logo-sheet.png", [System.Drawing.Imaging.ImageFormat]::Png); $sheet.Dispose()
"icon written"
