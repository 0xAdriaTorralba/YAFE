# YAFE interface design

This page describes the earlier uGUI interface (removed on 2026-12-14). The loading screen of the web page still uses
its colour tokens. The design of the interface in use is in `docs/design`.

The fractal is the subject. The interface is a quiet frame around it: one navy palette, one accent, line icons,
flat surfaces. Every token below is in `UIStyle.cs`; code uses the tokens, never raw colours or sizes.

## Colour

| Token | Hex | Use |
|---|---|---|
| Ground | `#0E1631` | behind the fractal views, welcome page, loading screen |
| Surface | `#1C2B5A` | tab bar, rail, panel, status bar, cards (the brand navy) |
| Raised | `#26386F` | fields, tracks, list rows, disabled fills |
| Control | `#2E4280` | secondary buttons |
| HoverFill / PressFill | `#364B8E` / `#3F5598` | hover and pressed fills |
| Line | `#33467F` | dividers and card edges (decoration only) |
| Border | `#7183BF` | edges of fields (3:1 on Surface and Raised) |
| TextPrimary / TextSecondary | `#F3F5FC` / `#AEB9DD` | text; secondary text and resting icons |
| TextDisabled | `#7A86AE` | disabled controls only |
| Accent | `#5ED6CA` | the one accent: selection, indicators, focus ring, links in help |
| AccentStrong (+Hover, Press) | `#00757F` | fill of the primary button and selected segments |
| Warning / Error | `#F5BD62` / `#FF968C` | status text only |
| Danger (+Hover, Press) | `#B3261E` | fill of a destructive confirm button only |
| Scrim / ScrimLight | Ground 80 % / 55 % | behind dialogs; behind the palette editor |

No gradients, no glass, no shadows. Radius 4 for controls, 8 for cards and dialogs; nothing is a pill.

## Contrast (WCAG 2.x AA, measured)

`UIStyle.ContrastPairs` holds every pair; `UiRedesignPlayModeTests` checks each one and every button state.

| Pair | Ratio | Min |
|---|---|---|
| TextPrimary on Ground / Surface / Raised / Control | 16.37 / 12.50 / 10.27 / 8.73 | 4.5 |
| TextPrimary on HoverFill / PressFill | 7.55 / 6.50 | 4.5 |
| TextPrimary on AccentStrong / Hover / Press | 5.01 / 6.24 / 7.09 | 4.5 |
| TextPrimary on Danger / Hover / Press | 6.00 / 7.32 / 8.84 | 4.5 |
| TextSecondary on Ground / Surface / Raised / Control | 9.16 / 6.99 / 5.74 / 4.89 | 4.5 |
| Accent on Ground / Surface / Raised | 10.14 / 7.75 / 6.36 | 4.5 |
| Warning on Ground / Surface | 10.48 / 8.00 | 4.5 |
| Error on Ground / Surface | 8.48 / 6.48 | 4.5 |
| InkOnLight on white / on Warning (loading banner) | 15.68 / 9.21 | 4.5 |
| Border on Surface / Raised (field edges) | 3.70 / 3.04 | 3 |
| Accent on HoverFill / PressFill (selected rail icon) | 4.68 / 4.03 | 3 |
| TextDisabled on Surface / Raised (disabled, exempt) | 3.79 / 3.11 | 3 |

Not allowed: TextSecondary on HoverFill (4.22) as text, Error on any fill, TextDisabled on Control (2.65).

## Type

Ubuntu Regular and Medium (two weights). Three sizes from the body size: small 13 pt (status, captions, section
titles), body 16 pt (labels, values, buttons), title 20 pt (dialog and panel titles). Never below 13 pt.
Ubuntu digits have one width, so numbers are tabular (tested). Section titles: small, Medium, upper case, tracked.

## Space and size

A 4 pt grid: 4, 8, 12, 16, 24, 32. Rows 40 pt (52 pt with touch); every row in a list has the same height.
Touch targets are at least 44 pt on touch screens (rail buttons, rows, dialog buttons).

## Icons

Line icons on a 24 grid, one 2 pt stroke (`LineIconShapes`, drawn at run time). No emoji and no pictograms in
text (tested). Icon buttons have a tooltip with the name and the key.

## States

| Kind | Rest | Hover | Pressed | Disabled |
|---|---|---|---|---|
| Primary | AccentStrong | AccentStrongHover | AccentStrongPress | Raised, TextDisabled |
| Secondary | Control | HoverFill | PressFill | Raised, TextDisabled |
| Quiet | clear | HoverFill | PressFill | TextDisabled |
| Rail icon | clear, TextSecondary | HoverFill, TextPrimary | PressFill | TextDisabled |
| Danger | Danger | DangerHover | DangerPress | Raised, TextDisabled |

A rail button that is on (panel open, controls hidden) has a Raised fill and an Accent icon. Keyboard focus shows
an Accent ring. Desktop: tooltips on hover. Phones: tooltips on long press, and no hover state after a tap (the
browser's mouse events after a touch are ignored for a moment).

## Layout

- Top: the YAFE wordmark (home) and the three page tabs; the selected tab has an Accent underline.
- Right edge (landscape) or bottom bar (portrait): the rail. Frequent tasks first: options, colour, export, share,
  bookmarks; then reset, hide controls, help, full screen. Colour and Export open the panel at their group.
  When a phone bar is too short for 44 pt buttons, full screen, then help, then reset leave it.
- The panel groups options by task: View, Colour, Compute, Export, Share & bookmarks, More. Frequent rows first.
  Compute and More start folded; the folded state of each group stays for the session. Slider and dropdown rows
  share one label column (38 % of the row); a long label takes a second line, and the control keeps the rest.
- Bottom of each 2D page: the status bar. Left: the last message. Right: zoom, iterations, backend, progress or
  frame rate. Parts that do not fit leave, the least important first. The 3D page shows a small chip instead.
- Hide controls (U, Esc or the rail button): only the fractal stays, with one button to bring the controls back.
- Portrait: the open panel is a bottom sheet of 45 % of the page; the views keep the larger part.
- Dialogs (help, bookmarks, palette editor) are one flat card on a scrim: title, close button, content, actions.
  When the palette editor card is lower than its content, its status and actions stay at the bottom of the card
  and only the controls above them scroll.

## Shortcuts

`Shortcuts.Table` is the one list: M panel, K colour, X export, L copy link, B bookmarks, R reset, U hide
controls, F1 help (also H on the 2D pages), Esc close. App keys never take a key of the fractal views (tested). Help shows the table.

## Loading screen

`WebGLTemplates/YAFE`: Ground background, the wordmark, a 4 px Accent progress bar and a tabular percentage.
The PWA manifest uses Ground as the splash colour and Surface as the theme colour.
