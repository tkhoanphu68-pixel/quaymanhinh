# ScreenRec 3.0.0

## Changes
- Windows 10: same Acrylic, controls, settings, capture engine and drag behavior. Only the four large home tiles share Reveal light while hovered. Small buttons, settings controls and installer retain 2.0 Reveal behavior; dropdown row rendering is unchanged.
- Windows 11 22H2 (build 22621) and later: native DWM Mica (DWMWA_SYSTEMBACKDROP_TYPE = DWMSBT_MAINWINDOW) for the main app and installer windows. Existing saved backdrop toggle is respected; new installs on supported builds default to Mica.
- Windows 11 21H2 or when the public DWM API cannot configure Mica: use the existing Acrylic path. Windows may display a solid system fallback when transparency is disabled, in high contrast, or when other system policies require it.
- The native Mica material uses system colors, rather than a custom Acrylic tint. Accent controls, selected items and the original background/opacity settings are retained. The latter apply to non-Mica backgrounds and Acrylic popups where applicable. Transient drop-downs remain Acrylic.
- Native Mica uses Windows caption movement; no repeated manual window location updates during that drag. Acrylic keeps the previous drag path.
- Both OS versions: the four large Home tiles respond to mouse-down with a soft expanding Ripple (bright center to fading ring, ~1.48 s) and a subtle click-position-dependent tilt of the icon and text. The tile outline stays fixed. Small controls retain their previous effects.
- Home-to-detail and detail-to-Home navigation: the whole content page scales from 94.6% to 100% and fades in over ~340 ms; the title bar and window backdrop remain stationary. Existing settings tab and dropdown behavior is unchanged.
- Motion uses the existing shared timer, cached small pulse textures, a cached premultiplied text sprite and two page snapshots per navigation. No live control relayout per animation frame. The tilt is a small-angle affine approximation; snapshots fall back to immediate navigation if capture fails. System menu animation preference is respected for page transitions.
- No change to ScreenRecorderLib, recording, file formats, output paths, saved settings, hotkeys, update or installer logic. Both project versions are 3.0.0.

## Build
Extract into the repository root (including the hidden .github folder) and push to GitHub. The existing Windows workflow publishes the self-contained x64 app, includes the VC++ runtime, builds the installer and tests startup. A new major/minor series starts from patch 0, then advances within that series.

## Verify on real Windows
The startup smoke test tests cross-tile Reveal geometry and exclusive hover for small buttons and checks the native Mica attribute when supported and configured. It also exercises switching the backdrop off/on, a pressed tile paint and full-page snapshot/overlay cleanup. A GitHub Actions runner does not prove the visual effect or real input performance, so additionally test:
- Windows 10: existing Acrylic settings and dragging, cursor over tile edge / gap / far from adjacent tiles.
- Windows 11: Mica visible with transparency enabled; minimize, restore, drag by mouse and touchpad; toggle background off/on; confirm wallpaper/theme changes and correct text contrast.
- On both: click and hold the center and all four corners of the Home tiles, click quickly, verify the ring fades and the tilt releases; open Capture source/Settings and go back. Only the page (not the title bar) should scale, and small settings controls should not gain the new effects.
- On both: recording with audio, hotkey F9, drop-downs, settings persistence, installer and updater.
