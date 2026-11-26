# Builds glyph and packs it into dist\GlyphSetup.exe (setup exe + appended zip of the app).
#   powershell -ExecutionPolicy Bypass -File build.ps1 [-Version 1.2.0]
# Each program is published as one self-contained file (its own trimmed .NET runtime; two trimmed
# runtimes must not share a folder, or the second overwrites what the first needs). The setup targets
# .NET Framework 4.8, which every Windows 10/11 has: GlyphSetup.exe needs nothing else installed.
# Also writes dist\glyph-win-x64.zip, the file a GitHub release carries (the setup downloads it).
param([string]$Version = "")
$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$dist = Join-Path $root "dist"
$app = Join-Path $dist "app"
$zip = Join-Path $dist "glyph-win-x64.zip"

# a running glyph from an earlier build would lock the files
Get-Process glyphd, glyph -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$dist*" } | Stop-Process -Force

Remove-Item $app, $zip, (Join-Path $dist "setup"), (Join-Path $dist "GlyphSetup.exe") -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force $dist | Out-Null

if ($Version -eq "") {
    $Version = ([xml](Get-Content (Join-Path $root "src\glyphd\glyphd.csproj"))).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
}

foreach ($proj in "src\glyphd\glyphd.csproj", "src\glyph\glyph.csproj") {
    Write-Host "Publishing $proj (self-contained, win-x64)..."
    dotnet publish (Join-Path $root $proj) -c Release -r win-x64 --self-contained true `
        -p:PublishSingleFile=true -p:PublishTrimmed=true -p:TrimMode=full -p:DebugType=none -p:SatelliteResourceLanguages=en `
        -p:Version=$Version -o $app -nologo -v q
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed: $proj" }
}
Set-Content (Join-Path $app "version.txt") $Version -NoNewline

Write-Host "Compressing app files..."
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($app, $zip, [IO.Compression.CompressionLevel]::Optimal, $false)

Write-Host "Building setup..."
$setupOut = Join-Path $dist "setup"
dotnet build (Join-Path $root "installer\GlyphSetup\GlyphSetup.csproj") -c Release -o $setupOut -nologo -v q
if ($LASTEXITCODE -ne 0) { throw "setup build failed" }

# GlyphSetup.exe = setup exe + payload zip + [payload length: int64] + "GLYPHPKG"
$out = Join-Path $dist "GlyphSetup.exe"
$fs = [IO.File]::Create($out)
try {
    foreach ($part in @((Join-Path $setupOut "GlyphSetup.exe"), $zip)) {
        $in = [IO.File]::OpenRead($part); $in.CopyTo($fs); $in.Dispose()
    }
    $len = (Get-Item $zip).Length
    $fs.Write([BitConverter]::GetBytes([int64]$len), 0, 8)
    $magic = [Text.Encoding]::ASCII.GetBytes("GLYPHPKG")
    $fs.Write($magic, 0, 8)
} finally { $fs.Dispose() }

Remove-Item $setupOut -Recurse -Force
Write-Host ("Done: {0} ({1:N1} MB), glyph {2}" -f $out, ((Get-Item $out).Length / 1MB), $Version)
