# YAFE UI direction (gate G1, [43] phase 2a)

**Concept: the fractal is the screen.** The fractal fills the display at every size. The controls are a thin solid layer on top
of it: one navy family, one accent, line icons, iOS spacing. Each control helps you explore, read the state, or keep a result.

## Layout per size class
| Size class | Layout |
|---|---|
| **Compact** (iPhone portrait, iPad Split View ½) | Nav bar: page menu, help, more. Toolbar with 5 labelled tabs: Options, Colour, Saved, Share, Export. Above it: the read-out chip with **Reset**, and a **PiP of the other set** (tap = swap Mandelbrot/Julia). Panels are a **bottom sheet**: medium 52 % (options, export, first run), 64 % (palette; the live fractal above it is the preview), large (gallery). |
| **Compact height** (iPhone landscape) | Same bars inside the 59 pt insets. The sheet becomes a 380 pt side panel. |
| **Regular** (iPad 11"/13", both orientations) | Floating **islands**: top left = sidebar + pages; top right = Reset, Share, Save view, Export, Colour, Inspector. Bottom: read-out chip + view mode (Both / Mandelbrot / Julia). **Sidebar** = library (saved, gallery, palettes); **inspector** = options. Both push the fractal at ≥ 1100 pt and overlay it below 1100 pt. The views are side by side in landscape and stacked in portrait. |
| **Desktop / web** | As regular, denser (36 px buttons, 15 px body, one-line slider rows, tooltips with keys). Windows under 600 px use compact. |

## Navigation
- Pages: page menu (compact) or page control (regular). One tap from anywhere.
- Options and Colour open one panel at its tab (View · Colour · Compute; 3D: Shape · Light · Quality). The palette editor is a
  screen in that panel ("‹ Colour"), not a dialog on a scrim.
- Immersive: touch = tap the fractal (as in Photos); pointer = F, and the top edge brings the controls back. Because tap now
  toggles the controls, the Julia seed on touch is picked by **press and hold** (open choice 1).
- Export (regular): a click exports with the last settings; hold or right-click opens the options popover. Phone: export sheet.

## Token changes (from DESIGN.md)
- **Colour:** the colours do not change. New: `Chrome` = Surface 94 % (bars, islands) and `Chip` = Ground 80 % (read-out). No blur, so the
  contrast is checked over white and black pixels. Segmented controls: Ground track, Control thumb.
- **Type:** Ubuntu, tabular digits. Touch 13/15/17/22 (iOS footnote, subhead, body, title 2); pointer 13/14/15/20. Never below 13.
- **Space:** 4 pt grid; margins 16 compact / 20 regular; rows 48 pt touch / 36 px pointer; targets ≥ 44 pt on touch.
- **Radii:** controls 6 (was 4), islands 10, sheets and popovers 12 (was 8). Only the switch, knob and grabber are round.
- **Motion:** sheet detents 300 ms ease-out `(0.32,0.72,0,1)`; controls fade 160 ms; popover 180 ms; selections are instant;
  Reduce Motion leaves a 100 ms fade only. No decorative or looping motion.
- **Depth:** no shadows, no blur. The only gradients are gradients that show data (palettes, colour tracks). Edges are 1 pt Line/Border.

## Icons
Keep `LineIconShapes`: 24 grid, one 2 pt stroke, round caps. The shapes follow SF Symbols metaphors (sliders, share box, download tray,
sidebar, inspector), so iOS users know them. They are drawn with Painter2D or imported as VectorImage. Toolbar tabs have labels;
icon-only buttons have a tooltip or a long-press title. No emoji.

## Why
- **Immersive:** no frame around the fractal. One tap or key gives the full screen. The chrome is solid, so the fractal is never
  smeared behind glass.
- **Native:** iPhone uses bars and sheets with detents; iPad and desktop use islands, a sidebar and an inspector. iOS type and
  44 pt targets. The design respects the real safe areas.
- **Useful:** the PiP and "Both" keep Mandelbrot and Julia linked. The read-out shows c, zoom, iterations, backend and fps. You pick
  colour modes as visible swatches and 3D types from real renders. The palette editor previews on the real fractal. No task needs
  more taps than today, and changing the colormap on a phone needs 2 taps (was 3).
