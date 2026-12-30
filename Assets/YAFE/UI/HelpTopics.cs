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

    // The help of a page as data ([43] phase 2b M4). The UI Toolkit shell shows it in its help sheet (phones) or help
    // card (iPad, desktop): F hides the controls (U too), a tap shows or hides them, a press and hold picks the Julia
    // constant.
    // The texts are keys of LocTable; the shell shows them in the language in use.
    // Touch screens get the touch gestures first; keyboard and mouse follow (a touch laptop has both).
    public static class HelpTopics {

        public static List<HelpSection> Sections(YafePage page, bool touch) {
            var list = new List<HelpSection>();
            if (touch) list.Add(Touch(page, true));
            if (page != YafePage.Welcome) { list.Add(Keys(page)); list.Add(Focus(page)); }
            switch (page) {
                case YafePage.Cpu2D:
                case YafePage.Gpu2D:
                    list.Add(ShellMouse(page));
                    list.Add(page == YafePage.Cpu2D
                        ? new HelpSection("Keyboard")
                            .Row("P", "On the Julia set: show the orbit of the point under the pointer while held")
                            .Row("R", "Reset the view under the pointer")
                        : GpuKeys());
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
                        .Line("Pick a page in the page menu: 2D CPU, 2D GPU or 3D."));
                    break;
            }
            if (!touch) list.Add(Touch(page, false));
            return list;
        }

        // The mouse and trackpad on the 2D pages ([43] task D).
        static HelpSection ShellMouse(YafePage page) {
            var s = new HelpSection("Mouse and trackpad")
                .Row("Drag", "Pan")
                .Row("Wheel", "Zoom around the pointer")
                .Row("Pinch", "Zoom around the pointer (trackpad; two-finger scroll zooms too)")
                .Row("Click", "On the Mandelbrot set: pick the Julia constant c")
                .Row("Hold and drag", "On the Mandelbrot set: hold still, then drag to move the Julia constant c")
                .Row("Point", "On the Julia set, with Show orbit on and Show: Always (View options): the orbit of the point under the pointer. With Show: Touching, press the button: the orbit shows from that point until you release it. 0 is the start; the numbers 1, 2, 3… and the colours, yellow to blue, give the order of the images")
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
        static HelpSection Keys(YafePage page) {
            var s = new HelpSection("Shortcuts");
            foreach (var e in Shortcuts.Table) {
                if (e.action == UiAction.ResetView && page == YafePage.Gpu3D) { s.Row("R", "Reset the camera"); continue; }
                string keys = e.action == UiAction.Help && page != YafePage.Gpu3D ? "F1 or H" : e.label;
                string text = e.description;
                if (e.action == UiAction.ToggleControls) { keys = "F"; text = "Hide all controls (Esc or F shows them again; U also works)"; }
                else if (e.action == UiAction.Bookmarks) text = "Open the saved views";
                else if (e.action == UiAction.Close) text = "Close the open panel or this help, or show the controls again";
                s.Row(keys, text);
            }
            s.Note("The buttons on the screen do the same. Point at a button to see its name.");
            return s;
        }

        // Every action without the mouse (issue 25; ToolkitShellKeyboard.cs).
        static HelpSection Focus(YafePage page) {
            bool three = page == YafePage.Gpu3D;
            return new HelpSection("Without the mouse")
                .Row("Tab", "Next control or view, with a ring around it (Left Shift + Tab: previous)")
                .Row("Enter", three ? "Press the control" : "Press the control. On the Mandelbrot set: the Julia constant c at the centre")
                .Row("Arrows", three ? "On the view: turn around the fractal. On a slider: change it. In a group: the next choice" : "On a view: move it. On a slider: change it. In a group: the next choice")
                .Row("+  −", three ? "On the view: closer or further away" : "On a view: zoom");
        }

        static HelpSection Touch(YafePage page, bool touch) {
            var s = new HelpSection(touch ? "Touch" : "Touch (touch screens)");
            if (page == YafePage.Gpu3D) {
                s.Row("Drag", "Orbit the camera around the fractal")
                 .Row("Pinch", "Move closer or further away")
                 .Row("Twist", "Turn around the fractal (two fingers)")
                 .Row("2-finger drag", "Move the camera")
                 .Row("Double tap", "Reset the camera")
                 .Row("Tap", "Show or hide the controls");
                return s;
            }
            s.Row("Drag", "Pan")
             .Row("Pinch", "Zoom around the point between your fingers")
             .Row("Double tap", "Zoom in at that point")
             .Row("Hold", "On the Mandelbrot set: pick the Julia constant c; keep the finger down and drag to move it")
             .Row("Hold on Julia", "With Show orbit on (View options): drag to move the start of the orbit")
             .Row("Touch Julia", "With Show: Touching (View options): the orbit shows from your finger until you lift it")
             .Row("Tap", "Show or hide the controls")
             .Note("On a phone one view fills the screen; the small view in the corner shows the other set. Tap it to swap the views.");
            return s;
        }
    }
}
