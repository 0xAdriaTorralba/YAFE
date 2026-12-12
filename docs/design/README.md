# UI design ([43])

The approved direction of the new interface (gate G1, issue 44) and the notes of the UI Toolkit shell that builds it.

- [DIRECTION.md](DIRECTION.md): the direction: tokens, type, layout per size class, controls, motion.
- [CHECKLIST.md](CHECKLIST.md): the automatic checks of the mockups (touch targets, clipped text, safe areas).
- [CONTRAST.md](CONTRAST.md): WCAG contrast of the token pairs.
- [FEASIBILITY.md](FEASIBILITY.md): what UI Toolkit can do, and how the fractal views stay under the panel.
- [sheets/](sheets/): contact sheets of the mockups (phone, iPad, desktop) and two side-by-side comparisons.

## Decisions of G1 (issue 44)

1. Julia seed on touch: press and hold on the Mandelbrot view, then drag. A tap shows or hides the controls.
2. iPhone: native bars. A nav bar (page menu, help, more) and a toolbar with 5 labelled tabs.
3. Desktop: the inspector is closed at start.
4. First open: the 2D GPU page (Seahorse) with a welcome sheet.
5. Export on iPad and desktop: a click exports with the last settings; hold or right-click opens the options.

## The switch (phase 2b)

The new shell is off by default. The old uGUI interface does not change when the switch is off.

- Browser: add `?ui=tk` (or `ui=tk` in the hash) to the address. `ui=ugui` turns it off. The browser ignores the
  saved key.
- Editor, desktop and phone app: the PlayerPrefs key `yafe.ui.toolkit` = 1.
- Browser checks only: `tkinsets=top,bottom,left,right` simulates the safe-area insets in points.

Code: `Assets/YAFE/UI/Toolkit/` (`Core/` holds the switch and the layout math, with EditMode tests).

## Milestone 1

The shell per size class, the inspector from the option descriptors, immersive mode, gestures and test hooks.

- Compact (iPhone portrait, Split View, under 600 pt): nav bar, toolbar (Options, Colour, Saved, Share, Export),
  read-out chip with Reset, PiP of the other set (a tap swaps), bottom sheet with medium (52 %, 45 % on tall
  screens) and large detents.
- Compact height (iPhone landscape): the same bars; the sheet is a 380 pt side panel.
- Regular (iPad, desktop, web): floating islands, sidebar (library), inspector (options; push at 1100 pt and up,
  overlay below). The inspector starts closed.
- The fractal views are the existing uGUI views. The shell tells `ResponsiveLayout` where to place them
  (`ResponsiveLayout.IViewHost`); the renderers do not change.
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
  colour cycling with play / pause, and an Edit palettes row.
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
  read-outs read the FPS and progress TMP labels. Moving these to models is clean-up after G2, not a blocker.
- Fallback code that runs only without the shell: `PaletteEditor.Open` in the "Edit palettes" row,
  `BookmarkOverlay` in `BookmarkController.EnsureOverlay`, the uGUI help in `ResponsiveLayout.ToggleHelp`, the uGUI
  bookmark toast, `ResponsiveLayout.HandleShortcuts` (skipped while the shell is the view host).
- Known gap: `SimpleCameraController` quits the app on Esc (no effect in the browser; in a desktop build Esc on the
  3D page quits instead of closing a shell panel). It is outside this milestone (only the right-press change was
  allowed in that file).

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
the GPU wheel zoom (`CameraMovementController`), a user setting for haptics.
