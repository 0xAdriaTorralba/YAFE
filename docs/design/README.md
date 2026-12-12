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

## Milestone 1 (this branch)

The shell per size class, the inspector from the option descriptors, immersive mode, gestures and test hooks.

- Compact (iPhone portrait, Split View, under 600 pt): nav bar, toolbar (Options, Colour, Saved, Share, Export),
  read-out chip with Reset, PiP of the other set (a tap swaps), bottom sheet with medium (52 %, 45 % on tall
  screens) and large detents.
- Compact height (iPhone landscape): the same bars; the sheet is a 380 pt side panel.
- Regular (iPad, desktop, web): floating islands, sidebar (library), inspector (options; push at 1100 pt and up,
  overlay below). The inspector starts closed.
- The fractal views are the existing uGUI views. The shell tells `ResponsiveLayout` where to place them
  (`ResponsiveLayout.IViewHost`); the renderers do not change.
- Immersive: a tap on the fractal (touch), F on the 2D pages or U on every page (pointer). Esc exits.
- Test hooks: `DescribeUi` answers for shell elements ("Tk ..." names), `DumpState` adds `ui`,
  `YAFE Toolkit Shell` takes `Command`, `DumpState` and `DescribeTargets` through `SendMessage`.

Out of scope (next milestones): the bookmarks gallery, the palette editor, the export flow, onboarding (the
welcome sheet), help, and the removal of the uGUI interface.
