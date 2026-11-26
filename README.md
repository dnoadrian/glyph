# glyph

Animated ASCII wallpapers for the Windows desktop, made of glyphs, in a terminal look.
Like Wallpaper Engine, but tiny: about 20–40 MB of RAM and practically 0 % CPU (the GPU draws).

![the app](docs/app.png)

## Install

Download **GlyphSetup.exe** from the [latest release](../../releases/latest) and run it.
It needs nothing else: no .NET, no admin rights. If it can reach GitHub it installs the newest
release; offline it installs the copy it carries. Run it again on a PC that has glyph and it offers
to uninstall (or to reinstall / update instead).

glyph goes to `%LOCALAPPDATA%\Programs\glyph`:

```
glyphd.exe     tray program: keeps the wallpaper running, starts with Windows
glyph.exe      terminal app (everything clickable) + command line
Uninstall.exe  removes glyph again (also under Settings → Apps)
```

## Use

- Start menu → **glyph** starts the tray program and opens the app in Windows Terminal.
- Tray icon: **left click** opens the app, **right click** shows "Open glyph" and "Quit".
- In the app: pick a wallpaper, animation on/off per wallpaper, scan your own wallpaper, speed
  (slow / medium / fast), pause behind full-screen windows, start with Windows.
- From any shell: `glyph status`, `glyph set flower poppy`, `glyph open`, `glyph quit`

## How it works

- **3D flowers → glyphs.** Each flower is a 3D model of petal surfaces, rasterised at an angle from above
  (4×4 samples per character cell) with shadows between petals, edge light, a tone curve and a palette,
  then turned into one character per cell by brightness.
- **Wind (24 s seamless loop).** Gusts built from harmonics of the loop length, a wave that runs across the
  bloom, flutter per petal, follow-through behind the head, which leans, nods and turns.
- **Baking.** 288 keyframes (12 per second) are computed once in a short helper process and stored,
  compressed, in `%USERPROFILE%\.glyph\cache`.
- **GPU playback.** A window behind the desktop icons (Windows 11 "raised desktop": a layered child of
  Progman below `SHELLDLL_DefView`) with OpenGL. Per frame the CPU sets two uniforms; a shader draws glyphs
  from a font atlas, blends keyframes, flips characters with a stagger, and adds glow and scanlines.
  A check every second puts the window back if switching virtual desktops or a wallpaper change moved it.
- **Real wallpaper and lock screen.** Whenever the look changes, glyph saves a still of the exact frame and
  makes it the Windows wallpaper (on every virtual desktop) and the lock screen picture, so it is there
  before glyph starts and behind the lock screen. Turning glyph off or uninstalling puts back what you had.
- **Scanning a wallpaper.** A live wallpaper (Wallpaper Engine, Lively, …) is copied straight from its
  window until the first picture comes back; a normal Windows wallpaper is read from its image file. Windows
  in front do not matter, and you can keep using the PC.
- **Starts with Windows** through a scheduled task at logon, and **pauses** behind full-screen windows and
  while the PC is locked.

## Build

Needs Windows and the .NET 10 SDK.

```
powershell -ExecutionPolicy Bypass -File build.ps1
```

Result: `dist\GlyphSetup.exe` (~12 MB) and `dist\glyph-win-x64.zip`. Both programs are published as one
self-contained file each with a trimmed .NET runtime; the setup uses the .NET Framework 4.8 that ships with
Windows.

**Release:** raise `<Version>` in `src/glyphd/glyphd.csproj` and `src/glyph/glyph.csproj`, commit, then push a
tag (`git tag v1.1.0` and `git push origin v1.1.0`). GitHub Actions builds and publishes the release, and
every GlyphSetup.exe installs it from then on.

`tools\make-icon.ps1` draws the icon (the halftone planet), `tools\shots.ps1` takes screenshots of every
flower on the desktop, `tools\measure.ps1` measures CPU and RAM while animating. `wallpapers\` holds the four
flowers as stills (2560×1440).
