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
