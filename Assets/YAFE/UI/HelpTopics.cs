using System.Collections.Generic;

namespace YAFE.UI {

    public sealed class HelpRow {
        public string keys, text;
        public HelpRow(string keys, string text) { this.keys = keys; this.text = text; }
    }

    // One section of the help: a title, rows (keys and what they do), plain lines, then notes.
    public sealed class HelpSection {
        public string title;
        public readonly List<HelpRow> rows = new List<HelpRow>();
        public readonly List<string> lines = new List<string>();
        public readonly List<string> notes = new List<string>();
        public HelpSection(string title) { this.title = title; }
        public HelpSection Row(string keys, string text) { rows.Add(new HelpRow(keys, text)); return this; }
        public HelpSection Line(string text) { lines.Add(text); return this; }
        public HelpSection Note(string text) { notes.Add(text); return this; }
    }

    // The help of a page as data ([43] phase 2b M4). The uGUI overlay (HelpOverlay) writes it as rich text; the UI
    // Toolkit shell shows it in its help sheet (phones) or help card (iPad, desktop). shell = the texts of the shell:
    // F hides the controls (U too), a tap shows or hides them, a press and hold picks the Julia constant.
    // Touch screens get the touch gestures first; keyboard and mouse follow (a touch laptop has both).
    public static class HelpTopics {

        public const string CloseNote = "Tap or click anywhere to close.";

        public static List<HelpSection> Sections(YafePage page, bool touch, bool shell) {
            var list = new List<HelpSection>();
            if (touch) list.Add(Touch(page, true, shell));
            if (page != YafePage.Welcome) list.Add(Keys(page, shell));
            switch (page) {
                case YafePage.Cpu2D when shell:
                case YafePage.Gpu2D when shell:
                    list.Add(ShellMouse(page));
                    list.Add(page == YafePage.Cpu2D
                        ? new HelpSection("Keyboard")
                            .Row("P", "On the Julia set: draw orbits")
                            .Row("R", "Reset the view under the pointer")
                            .Row("Tab", "Next input field (Left Shift + Tab: previous); Enter applies")
                        : GpuKeys());
                    break;
                case YafePage.Cpu2D:
                    list.Add(new HelpSection("Mouse")
                        .Row("Left click", "On the Mandelbrot set: pick the Julia constant c")
                        .Row("Wheel", "Zoom around the pointer (trackpad scroll too)")
                        .Row("Right click", "Zoom in; with Left Shift, zoom out")
                        .Row("Middle drag", "Pan")
                        .Row("Hold left", "On the Julia set (or P): draw orbits"));
                    list.Add(new HelpSection("Keyboard")
                        .Row("R", "Reset the view under the pointer")
                        .Row("Tab", "Next input field (Left Shift + Tab: previous); Enter applies"));
                    break;
                case YafePage.Gpu2D:
                    list.Add(new HelpSection("Mouse")
                        .Row("Hold left", "On the Mandelbrot set: move the Julia constant c")
                        .Row("Wheel", "Zoom")
                        .Row("Middle drag", "Pan"));
                    list.Add(GpuKeys());
                    break;
                case YafePage.Gpu3D:
                    list.Add(new HelpSection("Mouse")
                        .Row("Right drag", "Look around")
                        .Row("Wheel", "Movement speed"));
                    list.Add(new HelpSection("Keyboard")
                        .Row("W A S D", "Move")
                        .Row("Q  E", "Move down, up")
                        .Row("Left Shift", "Move faster")
                        .Row("H", "Shadows")
                        .Row("O", "Ambient occlusion")
                        .Row("G", "Fog")
                        .Row("C", "Colouring")
                        .Row("V", "Adaptive quality")
                        .Row("[  ]", "Surface precision (epsilon)")
                        .Row(",  .", "Fractal parameter")
                        .Note("The rendering keys work when the fractal has these options. F1 shows this help."));
                    break;
                default:
                    list.Add(new HelpSection("Welcome")
                        .Line(shell ? "Pick a page in the page menu: 2D CPU, 2D GPU or 3D."
                                    : "Pick a tab at the top: 2D Fractals CPU, 2D Fractals GPU or 3D Fractals GPU."));
                    break;
            }
            if (!touch) list.Add(Touch(page, false, shell));
            return list;
        }

        // The mouse and trackpad on the 2D pages of the shell ([43] task D).
        static HelpSection ShellMouse(YafePage page) {
            var s = new HelpSection("Mouse and trackpad")
                .Row("Drag", "Pan")
                .Row("Wheel", "Zoom around the pointer")
                .Row("Pinch", "Zoom around the pointer (trackpad; two-finger scroll zooms too)")
                .Row("Click", "On the Mandelbrot set: pick the Julia constant c")
                .Row("Hold and drag", "On the Mandelbrot set: hold still, then drag to move the Julia constant c")
                .Row("Middle drag", "Pan");
            if (page == YafePage.Cpu2D) s.Row("Right click", "Zoom in; with Left Shift, zoom out");
            return s;
        }

        static HelpSection GpuKeys() {
            return new HelpSection("Keyboard (pointer over a view)")
                        .Row("W A S D", "Pan (the arrow keys too)")
                        .Row("+  −", "Zoom")
                        .Row("R", "Reset the view")
                        .Row("Z", "Deep zoom mode")
                        .Row("[  ]", "Palette offset")
                        .Row(",  .", "Palette density")
                        .Row("C", "Colour cycling")
                        .Row("I", "Inside colouring")
                        .Row("T", "Orbit trap angle")
                        .Row("O  P", "Phoenix parameter p")
                        .Note("The rendering keys work when the fractal has these options.");
        }

        // The app keys (Shortcuts.Table). The shell hides its controls with F (U works too) and closes its panels
        // with Esc.
        static HelpSection Keys(YafePage page, bool shell) {
            var s = new HelpSection("Shortcuts");
            foreach (var e in Shortcuts.Table) {
                if (e.action == UiAction.ResetView && page == YafePage.Gpu3D) { s.Row("R", "Reset the camera"); continue; }
                string keys = e.action == UiAction.Help && page != YafePage.Gpu3D ? e.label + " or H" : e.label;
                string text = e.description;
                if (shell) {
                    if (e.action == UiAction.ToggleControls) { keys = "F"; text = "Hide all controls (Esc or F shows them again; U also works)"; }
                    else if (e.action == UiAction.Bookmarks) text = "Open the saved views";
                    else if (e.action == UiAction.Close) text = "Close the open panel or this help, or show the controls again";
                }
                s.Row(keys, text);
            }
            s.Note(shell ? "The buttons on the screen do the same. Point at a button to see its name."
                         : "The buttons at the edge of the screen do the same. Point at a button to see its name and key.");
            return s;
        }

        static HelpSection Touch(YafePage page, bool touch, bool shell) {
            var s = new HelpSection(touch ? "Touch" : "Touch (touch screens)");
            if (page == YafePage.Gpu3D) {
                s.Row("Drag", "Orbit the camera around the fractal")
                 .Row("Pinch", "Move closer or further away")
                 .Row("Twist", "Turn around the fractal (two fingers)")
                 .Row("2-finger drag", "Move the camera")
                 .Row("Double tap", "Reset the camera");
                if (shell) s.Row("Tap", "Show or hide the controls");
            } else if (shell) {
                s.Row("Drag", "Pan")
                 .Row("Pinch", "Zoom around the point between your fingers")
                 .Row("Double tap", "Zoom in at that point")
                 .Row("Hold", "On the Mandelbrot set: pick the Julia constant c; keep the finger down and drag to move it")
                 .Row("Tap", "Show or hide the controls")
                 .Note("On a phone one view fills the screen; the small view in the corner shows the other set. Tap it to swap the views.");
                return s;
            } else {
                s.Row("Drag", "Pan")
                 .Row("Pinch", "Zoom around the point between your fingers")
                 .Row("Double tap", "Zoom in at that point")
                 .Row("Tap", "On the Mandelbrot set: pick the Julia constant c")
                 .Note("In portrait the Mandelbrot | Julia switch shows one view at a time; the Julia button flashes when c changes.");
            }
            if (!shell) s.Note("Long-press a button to see its name.");
            return s;
        }
    }
}
