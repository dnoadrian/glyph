# glyph — notes for Claude

The user writes German. The app is entirely in English, lowercase, terminal style. The repo is
github.com/dnoadrian/glyph (public); the setup's updater reads its releases.

## Design rules from the user (keep them)
- App UI: only black, greys and white. The only colour is each wallpaper's own dot.
  No gradients. Nothing may overlap or be cut off. Keep it simple.
- It must work in the default terminal size and smaller; the layout adapts down to 60×16.
  The Terminal profile uses the default font size.
- Logo: the halftone dot planet. It is drawn by tools/make-icon.ps1, and src/glyph/Logo.cs uses the
  same formula to show it as a sixel image.
- Tray menu: only "Open glyph" and "Quit".
- Preview: 16:9, 1:1 with the real wallpaper, always animated, at the chosen speed.
- Colour settings only for scanned (custom) wallpapers.
- Speed is a setting with slow / medium / fast (0.4 / 0.7 / 1.0). The frame rate is fixed at 30.
- Setup: same layout as the Orbit setup (D:\Orbit Projekt\installer): rounded 28 px card, Segoe UI,
  logo on top, pill buttons. Greys only.

## Architecture
- glyphd (WinExe) draws into a layered child of Progman, behind SHELLDLL_DefView, with OpenGL 3.3.
  - The window is H+1 tall so NVIDIA does not promote it to fullscreen, which would hide the taskbar.
  - KeepAttached() runs once a second and repairs the z-order or rebuilds the window after a virtual
    desktop switch or an explorer restart.
  - CreateWindow() waits until Progman and DefView exist (needed for early logon), sends the 0x052C
    message every live wallpaper sends (without it explorer may not show the window live) and uses
    PFD_SUPPORT_COMPOSITION. A watchdog compares a 32x32 patch as drawn and as the window holds it
    every 3 s and rebuilds the window if it stays black (seen once: frames only showed in task view).
  - The tray icon is re-added until Shell_NotifyIcon succeeds.
  - IPC: pipe "glyph.ipc". Mutex: Local\glyph.daemon. Autostart: scheduled task "glyph" at logon.
    The Run key is not used because Windows skipped it on the user's PC.
- glyph never moves explorer's windows, only its own (async, after explorer settled; never while
  explorer hangs). Moving explorer's WorkerW layers made explorer and the Settings app hang.
- When the look changes, glyphd reads back the drawn frame into a BMP (~/.glyph/wallpaper-*.bmp), writes
  it on a worker thread and, a second after the last switch, sets it as the real wallpaper right away.
  During that it guards its window for 4 s (re-raised within 8 ms over explorer's cross-fade layer).
  A wallpaper the user picks in Windows' settings is not fought: `glyph adopt-original` keeps it as
  "their own" for when glyph is turned off.
  It then runs `glyph apply-wallpaper <bmp>`, which:
  - sets the desktop wallpaper with SPI and in the per-virtual-desktop registry values;
  - sets the lock screen via WinRT LockScreen;
  - saves the originals once in ~/.glyph/original/.
  `glyph restore-wallpaper` puts the originals back. It runs when glyph is turned off and on uninstall.
- glyph (console):
  - Targets net10.0-windows10.0.19041.0 for WinRT (lock screen, image decode).
  - VT TUI with mouse support, started via `wt -p glyph` (the WT fragment is written by glyphd).
- Scanner (src/glyph/Scanner.cs) reads its source in this order:
  1. A live wallpaper window, via PrintWindow PW_RENDERFULLCONTENT. On Windows 11 this copy often
     comes back black or frozen; in that case it falls through to step 3, the screen.
  2. The Windows wallpaper file, decoded via WinRT and laid out like Windows does.
  3. The screen (old way, hides icons).
  The daemon can kill a running scan (scancancel).
- Loop detection records until the picture has moved away and come back to the first frame, for at
  most 2 min. It stores the measured fps so the loop plays at its real pace. Test it with
  `glyph scan-selftest <seconds>`, which feeds a made-up loop of that length and prints the result.
- Data lives in %USERPROFILE%\.glyph, not AppData, because Windows Terminal virtualises AppData.
  Wallpaper files keep the `.bloom` extension and "BLM1" magic. Older names (bloom, meteor, tylos)
  are migrated on start.

## Build
- `build.ps1 [-Version x.y.z]` publishes both programs single-file + trimmed. Two trimmed runtimes in
  one folder break each other, hence single-file.
- It writes dist\GlyphSetup.exe (net48 WPF + payload zip + "GLYPHPKG" trailer) and dist\glyph-win-x64.zip.
- The setup removes old tylos installs and build folders. It logs to %TEMP%\GlyphSetup.log.
- Releases: push a tag `vX.Y.Z` and .github/workflows/release.yml builds and publishes.
- From Git Bash, set MSYS_NO_PATHCONV=1 before passing /install, /silent or /v, or Git Bash rewrites
  them into paths.
- Stop glyphd and glyph before publishing into a folder they run from.
