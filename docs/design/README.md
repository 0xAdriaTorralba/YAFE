# UI design ([43])

The approved direction of the new interface (gate G1, issue 44) and the notes of the UI Toolkit shell that builds it.

- [DIRECTION.md](DIRECTION.md): the direction: tokens, type, layout per size class, controls, motion.
- [CHECKLIST.md](CHECKLIST.md): the automatic checks of the mockups (touch targets, clipped text, safe areas).
- [CONTRAST.md](CONTRAST.md): WCAG contrast of the token pairs.
- [LANGUAGES.md](LANGUAGES.md): English, Catalan and Spanish: how the texts work and how to add one.
- [ACCESSIBILITY.md](ACCESSIBILITY.md): keyboard, focus, contrast, text size and screen readers: what works, how it is checked, what is not covered.
- [VIDEO.md](VIDEO.md): the video export: what moves, where it works, how each frame is drawn.
- [FEASIBILITY.md](FEASIBILITY.md): what UI Toolkit can do, and how the fractal views stay under the panel.
- [sheets/](sheets/): contact sheets of the mockups (phone, iPad, desktop) and two side-by-side comparisons.

## Decisions of G1 (issue 44)

1. Julia seed on touch: press and hold on the Mandelbrot view, then drag. A tap shows or hides the controls.
2. iPhone: native bars. A nav bar (page menu, help, more) and a toolbar with 5 labelled tabs.
3. Desktop: the inspector is closed at start.
4. First open: the 2D GPU page (Seahorse) with a welcome sheet.
5. Export on iPad and desktop: a click exports with the last settings; hold or right-click opens the options.

## The switch (phase 2b)

The uGUI interface is removed ([task E](#task-e-the-ugui-interface-is-removed-2026-12-14), 2026-12-14). The UI Toolkit
shell is the only interface. There is no switch any more:

- `ui=tk` and `ui=ugui` in the address (query or hash) and the saved PlayerPrefs key `yafe.ui.toolkit` of the apps
  are accepted and ignored. Old links and old app installs open the shell.
- Browser checks only: `tkinsets=top,bottom,left,right` simulates the safe-area insets in points
  (`ToolkitSwitch.TryGetInsets`; `ToolkitSwitch` now only reads the address).

Before task E the shell was the default since gate G2, and `ui=ugui` (or the saved key 0) opened the uGUI interface.
The milestone notes below keep the words of their time ("the switch on", "the uGUI overlay").

Code: `Assets/YAFE/UI/Toolkit/` (`Core/` holds the address reader and the layout math, with EditMode tests).

## Milestone 1

The shell per size class, the inspector from the option descriptors, immersive mode, gestures and test hooks.

- Compact (iPhone portrait, Split View, under 600 pt): nav bar, toolbar (Options, Colour, Saved, Share, Export),
  read-out chip with Reset, PiP of the other set (a tap swaps), bottom sheet with medium (52 %, 45 % on tall
  screens) and large detents.
- Compact height (iPhone landscape): the same bars; the sheet is a 380 pt side panel.
- Regular (iPad, desktop, web): floating islands, sidebar (library), inspector (options; push at 1100 pt and up,
  overlay below). The inspector starts closed.
- The fractal views are the existing uGUI views. The shell tells `ResponsiveLayout` where to place them
  (`ResponsiveLayout.IViewHost`); the renderers do not change. When the two views overlap (the PiP),
  `ResponsiveLayout` puts the small view after the other one in their page, so the small view is drawn in front
  (`ShellLayout.InFront`). Before that the order was the order of the scene, with the Julia view in front: with
  Julia as the main view the PiP frame was empty (local issue 58).
- Immersive: a tap on the fractal (touch), F or U on every page (pointer). Esc exits.
- Test hooks: `DescribeUi` answers for shell elements ("Tk ..." names), `DumpState` adds `ui`,
  `YAFE Toolkit Shell` takes `Command`, `DumpState` and `DescribeTargets` through `SendMessage`.

## Milestone 2

- Full bleed: each view fills its cell edge to edge (Both mode and single views). A 2D view draws a square window of
  the plane, so the cell shows the cover crop of that square: GPU views crop with `RawImage.uvRect`, CPU views with a
  sprite rect (`FractalCPU.DisplayCrop`). Gestures, seed picking, the coordinate read-out and the CPU preview layers
  map a point through the crop (`ViewCrop`, `ShellLayout.CropToFull`). The shared link keeps the square window.
- Inspector rows follow the mockups through presentation hints on the option descriptors (`OptionHints`, set in
  `ShellHints.cs`; the uGUI panel ignores them): subheads (FRACTAL, ORBIT IMAGE), the colour-mode swatch strip, the
  3D type grid with app renders (`Resources/YafeToolkit/Types/`), steppers (Degree, Power), segmented Inside and Fog,
  colour cycling with play / pause, and an Edit palettes row. A Save palette button is under the swatch strip while the
  page shows the palette of a link: that palette is temporary until the user saves it. A bookmark or a gallery place
  that the user opens is a choice of the user: the page, the colormap and the iterations that it names become the
  settings, also when the page shows them already from a link (local issues 57 and 60). A temporary palette is not
  saved. A link without a colormap keeps the colormap of the page, also the colormap of an earlier link (local
  issue 59). Each link that the app writes for a 2D page names the colormap of the page.
- The CPU orbit image rows (Exposure, Gamma, Stop accumulation) are in the View tab under ORBIT IMAGE; the read-out
  shows "Buddhabrot · 45.8 M samples".
- Slider values are editable fields: type a value and press Return; Esc reverts.
- Welcome: on the first open without a link the shell opens the 2D GPU page on the Seahorse view with a welcome
  (bottom sheet on compact screens, popover at the bottom left on regular screens). Closing it saves
  `yafe.welcome.seen`; a shared link skips it.
- Keys: the 3D fog moves from F to G (both interfaces). In the shell, F hides the controls on every page. The uGUI
  table keeps U only (one key per action).

## Milestone 3

- Library: on regular screens the sidebar has Saved views, Gallery and Palettes sections; on compact screens the Saved
  tab opens a large sheet with Saved / Gallery tabs and two cards per line. The data is the existing
  `BookmarkStore` (IndexedDB in the browser) and `BookmarkGallery`. `BookmarkController` draws through a surface
  interface (`IBookmarkSurface`, `IBookmarkDialogView`): the uGUI overlay when the switch is off, the shell's library
  and dialogs when it is on (`BookmarkController.ShellSurface`). The library does not pause the page; the dialogs do.
  Rename and delete are in the row or card menu (⋯). On touch screens in the browser the name comes from the browser
  prompt, as in the uGUI dialog.
- Two tabs of the web version: each tab adds its own changes to the stored views (`bookmarks.json`) and palettes
  (`palettes.json`), see `YAFEStorage.jslib`. A tab shows the work of another tab after a reload. For settings, the tab
  that stores last decides.
- Palette editor: a panel screen (the inspector on regular screens, a 64 % sheet on compact screens) on the existing
  `PaletteEditSession` and `PaletteStore`: Palette menu (new, duplicate, import, export, delete), name, gradient bar
  (a click adds a stop), stop handles (drag), stop position, colour hex, hue / saturation / brightness sliders, add and
  delete stop, and a footer with "Not saved", Revert and Save. Back returns to the Colour options and asks first when
  there are unsaved changes. `PaletteRuntime.ShellEditor` routes the "Edit palettes" row and the browser file import
  to the shell.
- Export (decision 5): on regular screens a click on the export button exports at once with the last settings; a
  press and hold or a right-click opens the options popover (view, size, format, "Export 4K PNG"). On compact
  screens the Export tab opens the options sheet. The shell starts the existing export descriptors (the same
  pipeline and downloads as the uGUI buttons). Sizes the platform cannot make show greyed ("desktop app only").
- Colour modes: the swatch strip lists the gradients first, then custom palettes, orbit traps and the legacy
  Sin / Cos / Tan modes last (`OptionHints.rank`); touch screens show "Swipe for orbit traps and Sin / Cos / Tan."
  (`OptionHints.note`). Number formats come from `OptionHints.format` (threshold 0.0, palette offset 0.00).
- With the switch on, the Saved, Palettes and Export entries never open the uGUI overlays.

Out of scope (next milestones): help, haptics, a live preview of the palette on the fractal while editing, crop
restore (G2), and the removal of the uGUI interface.

## Milestone 4

Decisions of the M3 review (all as recommended):

1. 3D camera: a right press that starts over a control of the shell does not lock the pointer and does not turn the
   camera (`ShellPointer.Probe`, set by the shell; `SimpleCameraController` asks it on the press). Without the shell
   the probe is empty and the camera works as before. The wheel (movement speed) is not changed.
2. Live palette preview: while the palette editor has changes that are not saved (a new palette: once it differs
   from the first colours), the 2D page shows them as a temporary colormap `Editing (preview)` after the saved
   palettes (`PaletteRuntime.PreviewOn`, at most every 0.15 s on the GPU page and 0.3 s on the CPU page). Back,
   discard, Revert and a page change end it and the page shows the colormap it had before; Save ends it with the
   saved palette. The name is reserved, the preview is never stored.
3. The editor footer shows only "Not saved"; the messages of the session (saved, reverted, warnings) come as a toast
   (warnings in the warning colour).
4. The Palettes count of the library is the built-in colour modes of the page plus the saved palettes. The Palettes
   section lists both (BUILT-IN, SAVED); the colormap in use is marked; a built-in row uses that colour mode.
5. Export sizes: compact screens list only the sizes the device can make; regular screens show the others greyed
   ("desktop app only").

New in the shell:

- Help: phones get the large sheet (title "Help"), iPad and desktop a card in the middle of the screen. It opens
  with the help button (nav bar on phones, left island on regular screens), F1, and H on the 2D pages (H is the
  shadows key on the 3D page). Esc or the close button closes it. The content is `HelpTopics` (data): the uGUI
  overlay writes the same data as rich text (unchanged text, checked byte for byte), the shell shows the shell
  variant (F hides the controls, a tap shows or hides them, a press and hold picks the Julia constant, G is the 3D
  fog). `ResponsiveLayout.ToggleHelp` goes to the shell while the shell is on: the uGUI help never opens.
- Current place: the gallery row or card of the place the view shows is marked ("You are here", teal name and
  picture border). `CurrentPlace.Find`: a Mandelbrot place matches the Mandelbrot view, a Julia place the Julia view
  with the same constant (within 1e-3); the centre of the view must be inside the window of the place and the half
  size ratio view / place from 1/16 to 4; the smallest matching place wins. 3D places are not marked.
- Haptics (`ShellHaptics` → `YAFE.Platform.Haptics`, iOS only; counters for tests and checks):
  Selection on a user change of a segmented control (sections, pages, view mode, library tabs, export view and
  format), a toolbar tab, a stepper step, a picture choice (colour mode, 3D type) and an export size;
  ImpactLight when a press and hold starts to pick the Julia constant and when a pinch, a double tap or the wheel
  hits the zoom limit (`FractalGestureInput.ZoomLimitReached`, once per reach, at most every 0.6 s);
  Success when an export finishes well (`ExportPipeline.Last`) and when a bookmark is saved
  (`BookmarkController.Saved`).

### Gate G2 readiness (switch on)

uGUI that the user can still see with the switch on: none found. Help, bookmarks (list, dialogs, messages), the
palette editor, export, options and the welcome are shell surfaces. What stays uGUI under the shell, not shown as
controls:

- The fractal views (by design) and their uGUI option controls as the data source of the shell rows
  (`OptionsPanelBindings`: TMP dropdowns, toggles, sliders, the "Edit palettes" button, the export buttons). The
  read-outs read the FPS and progress TMP labels. Moving these to models is clean-up after G2, not a blocker (done:
  [Option rows on models](#option-rows-on-models)).
- Fallback code that runs only without the shell: `PaletteEditor.Open` in the "Edit palettes" row,
  `BookmarkOverlay` in `BookmarkController.EnsureOverlay`, the uGUI help in `ResponsiveLayout.ToggleHelp`, the uGUI
  bookmark toast, `ResponsiveLayout.HandleShortcuts` (skipped while the shell is the view host).
- Known gap (closed in M4.1): `SimpleCameraController` quit the app on Esc. It now quits only when no shell runs.

What a default of `ui=tk` changes for the 10 old browser checks (run without `?ui=tk`):

| Check | Effect | Replacement |
| --- | --- | --- |
| remote-check, pwa-check | none expected (no UI names; canvas size, banner, workers, offline) | — |
| link-check | links apply as before; the share click at (1690, 1050) is expected to land on the stage and still copy (not run with the switch on) | — |
| bookmarks-check | fails: uGUI names (`Panel Button`, `Dialog/Card/Confirm`, `Bookmark Row 0/Delete`, `Gallery Tab`, `Prompt Catcher`, `Place Row …`) | uitk-bookmarks-check |
| palettes-check | the editor parts fail (`Palette Card`, `Palette … Button / Slider`, `Panel Button`); the worker / C# pixel compare and the link part do not use the UI | uitk-palettes-check; port the compare and link parts |
| tile-export-check | fails: it clicks the uGUI export buttons found by `ReportLayout` (hidden under the shell) | uitk-tile-export-check |
| buddhabrot-check | the modes / pan / cancel parts use links and log lines; the export part clicks the uGUI export button (fails); the view rects and the "750x750" log lines may change with the cell layout | port the export part to the shell export |
| progressive-check | link and bench parts: logs only; gesture parts use a fixed view point (365, 472) and a fixed clip of the old layout; in the shell layout they can land on another part of the view or on a control; the touch part pans and pinches the main view (same gestures); a tap no longer picks c on touch | move the points to DescribeUi rects |
| ui-revamp-touch | pan and pinch pass; step 3 (`Focus Button`, `Show Controls Button` of the uGUI rail) fails: the shell uses a tap on the view | a tap toggles immersive (shell) |
| gpu-seed-check | desktop click picks c as before; the phone tap shows / hides the controls instead of picking c | uitk-gpu-seed-check (press and hold) |

Recommendation for G2: make the ui=tk checks the main set, port the UI-free parts of palettes-check and
buddhabrot-check and the gesture points of progressive-check, and keep the old checks with `?ui=ugui` until the uGUI
interface is removed.

Out of scope (next milestones): crop restore, the removal of the uGUI interface, haptics on the 3D orbit gestures and
the GPU wheel zoom (`CameraMovementController`), a user setting for haptics. (The haptics items are done in M4.1.)

## Milestone 4.1 (G2 preparation)

The default stays uGUI until gate G2 is decided. M4.1 makes the change one line.

- Export success: `ExportListener.Exported` (and `ReportExported`) tells a finished, saved export of a 2D page
  (Screen, tiled sizes, and `ExportPipeline.TestSink`). The shell plays Success from it, one per export (a second
  report within 0.5 s is the same export). The 3D export button (`ExportListener3DScene`, not in this worker's files)
  does not tell the event yet, so on the 3D page only the shell still reads its success line; the 3D tiled sizes
  come through `ExportPipeline.Last`. One line in `ExportListener3DScene` (`ExportListener.ReportExported(name)`)
  removes that last log-text signal.
- 3D camera (`SimpleCameraController`): the wheel over a shell control does not change the speed boost; Esc does not
  quit while a shell runs (`ShellPointer.ShellActive`); read-only `TargetPitch` and `TargetPosition`.
- Palette preview: `RememberSettings` never saves the preview colormap, so a reload during a preview starts with the
  colormap from before it.
- Haptics: `OrbitGestureInput.LimitReached` (a one-finger orbit or its glide against the pitch limit, a pinch
  against the nearest or farthest distance; once per reach, again only after the camera is 2 degrees or 5 % inside
  the limits) and the GPU wheel in `FractalGestureInput` (a wheel step that the zoom limit of a GPU view stops)
  play ImpactLight. `CameraMovementController` is not changed.
- Haptics setting: `ShellHaptics.Enabled` (PlayerPrefs `yafe.haptics`, default on). "Haptic feedback" in the more
  menu (compact screens, which have the more menu) and a switch at the end of the help on touch screens (regular
  touch screens have no more menu). Pointer screens do not show it. Off: calls play nothing and are counted as
  dropped. Remote commands: `menu more`, `haptics on|off`.
- Old checks: bookmarks, palettes, tile-export, buddhabrot, progressive, ui-revamp-touch and gpu-seed add
  `ui=ugui` to the query of every address they open (`ugui()` in each script), so they keep the uGUI interface after
  the default changes. remote, link and pwa stay as they are.
- New ui=tk checks: `uitk-buddhabrot-check` (modes, pan with the view rect from DescribeUi, cancel, and the export
  through the shell with the PNG sizes and one success haptic per export), `uitk-progressive-check` (link, and the
  gesture and touch parts with points and clips from the rect of the Mandelbrot view), and a `link` part in
  `uitk-palettes-check` (the shared palette link in a new profile, Web Workers = C# with the palette, the same view
  on the CPU and GPU page, the unknown-palette link).

To flip G2: set `ToolkitSwitch.DefaultOn = true`, update `DefaultSwitchIsStillOff` (EditMode) to expect true, and
run the ladder. `DefaultSwitchPicksTheInterface` (PlayMode) already covers both values.

## Milestone 4.2

The default stays uGUI (`ToolkitSwitch.DefaultOn = false`).

- 3D export event: `ExportListener3DScene` calls `ExportListener.ReportExported(name)` after a saved Screen export, in
  the `ExportPipeline.TestSink` path and when a tiled export succeeds. The shell no longer reads any log text for
  exports (`OnPageLog` / `OnConsoleLog` are gone); `ExportListener.Exported` is the only export signal, with
  `ExportPipeline.Last` as a second route for the tiled sizes. The 0.5 s gap keeps it at one success per export.
- Crop restore: `ResponsiveLayout.Host` lays the page out again when it changes. When the host goes away (the shell is
  removed at runtime), every 2D view gets its whole square back (`ViewCrop.Full`), the views, card headers, footers and
  status strips the hosted layout hid come back, and the uGUI layout places them as before.
- Export and crop: the Screen export is the whole square of the view with any crop (GPU: the render texture of the
  auxiliary camera; CPU: the sprite texture), and the export leaves the crop as it was. A PlayMode test compares the
  Screen export with the shell's crop and with the whole square on the GPU and the CPU page.

## Gate G2 (2026-12-14)

Adrià approved G2 with one change (task A). Two commits, merged and deployed one after the other.

Task A, the GPU 2D zoom-out (commit 1259d8d):

- The GPU page now zooms out until the whole Mandelbrot set (x -2..0.47, y +-1.12) is on screen. At the widest zoom
  the narrow side of the part on screen is 4 wide, the same as the CPU page (half size 2).
  `CameraMovementController.MaxZoomNow` is `MaxZoom` (4) over the narrow side of the view crop: 4 without a crop (uGUI,
  the square view), more in the shell, which shows a crop of the square (desktop 1280x800: 5.0; phone 390x844: 8.66).
  The GPU `ClampWindow` of `FractalGestureInput` uses the same limit, so the zoom-limit haptic fires there.
- The start view stays at width 2 (the scene asks for 10; `StartZoom` keeps the old start). The reset button also
  goes back to width 2.
- Links: `mz` / `jz` accept up to 16; each page limits the value again (the CPU page to half size 2).
- The gallery still opens the places wider than half size 1 (the whole Julia sets) on the CPU page.
- The GPU shaders have no zoom limit of their own: the browser check shows clean images at widths 4, 5 and 8.66.
- At width 4 the whole set fits for a view centre between x -1.53 and 0. The start centre is 0, the edge of that
  range: after a full zoom-out the thin tip at x -2 is at the left edge, and a pan or pinch to the right moves the
  tip off screen. A centred view (x -0.765) shows the whole set with a margin on all sides.
- Tests: `ToolkitShellG2PlayModeTests` (the limit with the crop on a phone in portrait, on desktop and in Both mode;
  without the shell; the start view); the browser check `uitk-gpu-zoomout-check` (ui=tk and ui=ugui, desktop and
  phone: the zoom stops at the limit with the wheel or pinches, and the set is on screen by geometry and by pixels).

Task B, the flip:

- `ToolkitSwitch.DefaultOn = true`. The browser without `ui` in the address and the apps without a saved key open the
  shell. `?ui=ugui` (or `ui=ugui` in the hash, or the saved key 0 in the apps) opens the uGUI interface. The uGUI views
  stay in the scene until their removal.
- `DefaultSwitchIsOnSinceG2` (EditMode) replaces `DefaultSwitchIsStillOff`.
- The PlayMode tests of the uGUI interface (every test outside `YAFE.Tests.UI.Toolkit`) keep uGUI: `OldTestsUseUgui`
  (a test-run callback in the shell PlayMode tests) sets `ToolkitSwitch.Override = false` before each of them and
  clears it after. It goes away with the uGUI interface.
- The ui=tk checks take `TK_NO_UI=1` to open the addresses without `ui=tk`: one run with it proves that the default
  is the shell.

Task C, a margin at the limit (open choice 1 of the G2 report):

- `CameraMovementController.MaxZoom = 4.5`. At the widest zoom the narrow side of the part on screen is 4.5 wide
  (without the shell: width 4.5; desktop 1280x800 in the shell: 5.63; phone 390x844: 9.74). After a full zoom-out
  from the start view (centre 0) the whole set, also the thin tip at x -2, has a margin of 0.25. The whole set fits
  for a view centre between x -1.78 and 0.25. The task A notes above give the limit as 4; it is now 4.5.
- The CPU page keeps half size 2 (open choice 2 of the G2 report stays open).

## Task D: the mouse and the trackpad on desktop (2026-12-14)

Adrià: pan and zoom with the mouse on desktop. Only in the shell; `?ui=ugui` keeps the old controls.

On both 2D pages (CPU and GPU), on the Mandelbrot and the Julia view, in every view mode
(`FractalGestureInput.HandleShellPointer`):

- Left drag pans 1:1 (the point under the pointer stays under it). A release while the pointer moves glides, as on
  touch (`ShellLayout.Inertia`: no glide after a rest of 80 ms).
- A click (the pointer moves at most 6 px at 96 dpi) on the Mandelbrot view picks the Julia constant under the
  pointer at once. Press and hold (`Hold.HoldSeconds`, 0.35 s, the same as touch), then drag: the constant follows
  the pointer.
- The wheel zooms around the pointer, x1.2 per notch of 120 px, the same on CPU and GPU (`PointerWheel`). Trackpad
  scroll zooms in proportion to the pixels. The trackpad pinch (the browser sends it as ctrl+wheel; ctrl+wheel with a
  mouse is the same) zooms smoothly: e^(-deltaY/100), at most 50 px per event.
- Middle drag still pans. The right button keeps its old meaning (CPU: zoom).
- Nothing starts on a press or a wheel over a control of the shell (`ShellPointer.IsOver`) or over another uGUI
  element.

The browser bridge: Unity's scroll delta has neither the pixels nor the ctrl key, so `YafeToolkit.jslib`
(`YAFE_TK_WheelTake`) listens for the wheel events on the canvas (capture, not passive; ctrl+wheel calls
`preventDefault`, so the page does not zoom) and gives the sums of the frame. `BrowserWheel` reads them once per
frame; in the editor and the apps it reads the Unity scroll delta (one notch per step).

With the shell on, the old mouse controls are off: the continuous left-button seed (`InterfaceController`,
`InterfaceControllerGPU`, also the left-button orbit on the CPU Julia view; the P key stays) and the GPU wheel of
`CameraMovementController` (it depends on the frame rate). The help (`HelpTopics`) has a "Mouse and trackpad"
section for the 2D pages of the shell.

Tests: `ToolkitMouseCoreTests` (EditMode: the wheel math), `MouseOnTheGpuPage` / `MouseOnTheCpuPage` (PlayMode: drag,
wheel, click, hold-then-drag, the Julia view, nothing over a control), `HelpListsTheMouseOfTheShell`; the browser
check `uitk-mouse-check` (Chromium and WebKit, desktop).

## Task E: the uGUI interface is removed (2026-12-14)

Adrià: "i like it, you can commit this new layout and ui". The UI Toolkit shell is the only interface, in the browser
and in the iOS app (the same scene).

Removed:

- Scene (`FractalsUIScene`): the main tab bar (`Tab Area`), the welcome page (`Page 0 - Welcome Page` with the About
  dialog), the tab bars of the 2D pages (Preferences / Export tabs) and the log panels (`Logs`, `LogsController`).
- Code: the options panel and dock (`OptionsPanel`, `ControlDock`, `ResponsiveLayoutChrome`), the help overlay
  (`HelpOverlay`), the view switch (`ViewSegmentedControl`, `ViewSwitch`), the uGUI kit (`UIControls`, `UIStyle`,
  `ColorMath`), the bookmark overlay and dialog (`BookmarkOverlay`, `BookmarkDialog`, `BookmarkIcons`), the palette
  editor (`PaletteEditor`), the tab scripts (`TabGroup*`, `TabButton*`), `WelcomePageController`, the uGUI screenshot
  tool and the one-time scene migration `ApplyResponsiveUI`.
- The switch (`ToolkitSwitch.DefaultOn`, `Override`, the saved key) and the old mouse controls that ran only without
  the shell (the continuous left-button seed, the GPU wheel of `CameraMovementController`). The P key still starts the
  CPU orbit.
- `ExportBridge.ReportLayout` (it reported the places of the uGUI export buttons).

New or changed:

- `PageSwitcher` (on `Canvas/Safe Area/Page Area`) shows a page (`YafePage`): it replaces the main tab bar. The shell,
  the shared links, the bookmarks and `RememberSettings` call `PageSwitcher.SelectPage`.
- `ResponsiveLayout` is the view host only: the safe area, `IsPageReady`, and the layout of the hosted views
  (`IViewHost`, the cover crop).
- `LogsController` is a static class: the newest status message (`LastMessage`, `Logged`); the shell shows it as a
  toast.
- `BookmarkController` draws only on the shell surface; `PaletteRuntime` opens only the shell editor; `HelpTopics` has
  only the shell texts.

The uGUI parameter controls of the pages stayed as hidden data holders. They are removed too: see
[Option rows on models](#option-rows-on-models).

Tests: the tests of the removed views are deleted; the tests of behaviour that stays (export, gestures, links,
bookmarks, palettes, GPU and compute) open the pages through `AppScene` (`YAFE.GPU.TestShared`: skip the welcome,
`PageSwitcher.SelectPage`) and read the shell option rows. `OldTestsUseUgui` is gone; `OldSwitchKeyIsIgnored` checks
that the saved key 0 opens the shell.

Browser checks: the checks pinned to `ui=ugui` are retired. The main set is the `uitk-*` checks without `ui=` in the
address (`TK_NO_UI=1`), with remote, link and pwa.

## Option rows on models

The hidden uGUI parameter controls are removed from the scene. Each page has an option model, plain C# without Unity
objects (`Assets/YAFE/UI/Core`: `Parameters`, `FractalOptions`), and the model is the only owner of the values.

- The page scripts (`FractalParametersListener`, `FractalParametersListenerGPU`, `Fractal3D`) make the model, fill its
  lists of names and apply each change to the fractals. Their references are serialized in the scene.
- Everything else gets the model from `PageOptions`: the option rows (`OptionsPanelBindings`), the shared links
  (`ViewLinkController`), the saved settings (`RememberSettings`) and the palettes (`PaletteRuntime`).
- `NumberParameter.Changed` comes for each step of a drag, `Released` at its end. The CPU page draws on the release only.
- The row ids keep the names of the old controls (`slider:Degree Slider`), because the hints, the sections and the
  browser checks use them. `OptionRowsPlayModeTests` fixes the rows of each page.
- `ExportListener` is on each 2D view and `ExportListener3DScene` on the 3D viewer. In the browser an export starts on
  the press, elsewhere on the click (`ExportListener.StartsOnPointerDown`).
- `CpuViewWindow.Round` keeps the 14 decimals that the old text fields gave to the window of a CPU view.
