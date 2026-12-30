# Accessibility

Local issue 25. What the app does, how it is checked, and what is not covered.

## Keyboard

Every action has a way without the mouse.

- **Tab** and **Shift + Tab** go through the views and the controls, in the order of the screen. The first Tab goes to the
  open panel, or to the fractal. An open menu or dialog keeps the focus inside.
- A group (pages, tabs, segments, colour modes, a menu) is one stop. The **arrows** move inside it.
- **Enter** or **Space** presses the control.
- On a slider the arrows change the value by 1 % of the track; with Shift, or with Page Up and Page Down, by 10 %. Home and
  End go to the ends.
- On a 2D view the arrows move it, + and - zoom, R resets it. Enter on the Mandelbrot view picks the Julia constant at the
  centre (a cross marks it). Enter on the Julia view shows the orbit of the centre, when "Show orbit" is on.
- On the 3D view the arrows turn around the fractal, + and - go closer or further away, Shift and the arrows look around.
- On the colour stops of a palette: left and right move the stop, up and down select another one, Delete removes it.
- **Esc** closes the menu, then the panel, then the ring. The focus goes back to the control that opened the panel.
- The shortcuts (M, K, X, B, L, F, F1) work as before. R resets the view with the focus; with the focus on a control it
  resets all views of the page. The help has a section "Without the mouse".

The focus belongs to the shell (`ToolkitShellKeyboard.cs`), not to UI Toolkit. UI Toolkit gives the focus only to text
fields here. A press with the pointer removes the ring.

One control is out of the order: the gradient bar of the palette editor. A click on it adds a stop at that place; "Add stop"
and the position field do the same.

In the browser the app takes the Tab key while it has the keyboard, as the whole page is the app. The keys of the browser
for its own bars still work (Cmd or Ctrl + L).

On iOS the same keys work with a hardware keyboard (iPhone 17 simulator: Tab, Enter, Esc, M).

## Visible focus

A ring of 3 points in the accent colour, with a dark line on both sides. The accent on the dark line has 10:1. On every
grey from black to white, one of the two has 3:1 or more (a test calculates it).

A button with an icon only also shows its name next to the ring, and under a pointer that rests on it.

## Contrast

`EveryTextHasContrast` measures the controls as they are drawn: 13 panels, 3 pages, a phone and a desktop. It takes the
colour of each text and each background behind it, over a white and over a black fractal, and keeps the worse one.

| | Limit (WCAG 2.2 AA) | Lowest value | Where |
|---|---|---|---|
| Texts | 4.5 : 1 | 4.91 : 1 | the separator dot of the status chip, over white |
| Icons | 3 : 1 | 5.01 : 1 | "Save this view" |
| Focus ring | 3 : 1 | 3 : 1 or more | on every grey |

Controls that are not active are exempt in WCAG and are not measured. The colours of a fractal are not measured either: they
are the content. The pairs of the design are in [CONTRAST.md](CONTRAST.md).

## Text size

Settings, Accessibility, "Text size": 100, 110, 120, 135, 150, 175 and 200 %. The whole interface grows, so the targets grow
too. Without a choice the app follows the text size of the device (Dynamic Type on iOS, through Unity's
`AccessibilitySettings.fontScale`).

The limit is the size that leaves 320 points on the short side, the smallest screen of the layout:

| Screen | Largest size |
|---|---|
| Phone of 393 x 852 points | 120 % |
| Phone of 320 points | 100 % |
| iPad, desktop of 1280 x 800 | 200 % |

So a phone does not reach the 200 % of WCAG 1.4.4. That needs a layout for less than 320 points. In a browser the zoom of
the browser works too.

`EveryTextFits` measures the texts at 100 %, 150 % and 200 % in the three languages. `EveryTextFitsAtEachDensity` does the
same for the page Gpu2D at nine display densities.

## Screen reader (VoiceOver on iOS)

The shell had no nodes for VoiceOver before this work. Unity 6 has a way in code: `AccessibilityHierarchy`, a list of nodes with a
frame, a name, a value, a role and actions. `ToolkitShellVoice.cs` makes these nodes from what is on the screen, four times
per second, only while a screen reader is on.

Checked with the real VoiceOver of the iPhone 17 simulator (iOS 27.3), with its gestures and its caption panel:

| What | Result |
|---|---|
| Swipe right: next element | goes through the views, buttons, texts and fields in the order of the screen; each has a name |
| Double tap on a button, a tab, a menu item | presses it; after a change of tab the focus stays on the tab |
| Double tap on the Mandelbrot view | picks the Julia constant at the centre; the controls stay |
| Swipe up or down on a view | zooms in or out; VoiceOver says the new value |
| Swipe up or down on a slider | changes it by 10 % of the track; VoiceOver says the new value. A double tap does nothing |
| Headings and switches | "Heading"; "Switch button, On" |
| A menu | the focus goes in; the last element, "Close", closes it |
| An option below the edge of a panel | the panel scrolls to it |

Not covered, or not checked:

- A real iPhone or iPad.
- The content of a fractal: VoiceOver says the centre, the zoom and the iterations, not what the image shows.
- Free movement of a 2D view, and turning the 3D view: there is only zoom with VoiceOver. "Saved views" and "Gallery" go to a
  place.
- Unity gives VoiceOver no type for the roles "text field" and "dropdown". A field says how to write; a list is a button.
- The gesture "back" (a Z with two fingers) closes a menu, a dialog or a panel in the code; the simulator run did not make it.
- After a menu closes, the focus goes back to the control that opened it; a panel that a menu opened takes the focus. The tests
  check it with the forced status; the last simulator run with VoiceOver did not get that far.
- Android, macOS and Windows: not checked. A browser: Unity's manual does not list the web among the platforms of this module;
  not checked.
- Rotor actions, headings by level and Braille: nothing was made for them.

On a phone, the system sends a tap to the middle of an element that is activated (Unity's manual, `AccessibilityNode.invoked`).
So a tap on a view means something else while a screen reader is on, and a tap on a slider does nothing.
The frame of a view leaves out the panel that covers its middle, so that tap does not press a control of the panel.

The tests (`TheScreenReader...`) use a forced status (`AssistiveSupport.screenReaderStatusOverride`), not VoiceOver.
`Command("voice 1")` and `Command("voicedump")` do the same in a build.
