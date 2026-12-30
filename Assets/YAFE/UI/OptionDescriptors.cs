using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using YAFE.Localization;

namespace YAFE.UI {

    // ---- Descriptors -------------------------------------------------------------------------------------------
    // A descriptor says what a row shows and how it reads and writes its value. The options of the UI Toolkit shell
    // (YAFE.UI.Toolkit.OptionsView) build the controls, keep them in sync with the getters and hide rows whose
    // 'visible' returns false.

    public abstract class OptionDescriptor {
        public string id;
        public string label;               // in English, a key of LocTable
        public Func<bool> visible;
        // Presentation hints for the UI Toolkit shell ([43] phase 2b). ShellHints sets
        // them for the built-in rows; a registered extra can set its own.
        public OptionHints hints;
    }

    // How the UI Toolkit shell draws a row. Default: slider, switch, menu row or button by descriptor type.
    public enum OptionStyle {
        Default,
        Swatches,   // DropdownOption: a horizontal strip of colour swatches (thumbnail per choice)
        Grid,       // DropdownOption: a grid of pictures, three per line (thumbnail per choice)
        Stepper,    // SliderOption: the value and minus / plus buttons
        Segmented,  // DropdownOption: a segmented control under the label
        PlayPause,  // SliderOption: a slider with a play / pause button (0 = paused; play restores the last value)
        Nav,        // ButtonOption: a plain row with a chevron (opens another screen)
    }

    public sealed class OptionHints {
        public OptionStyle style;
        // Subhead over the first row of a run of rows with the same group ("Fractal", "Orbit image").
        public string group;
        // The group is a sub-block: indented, with an accent line on the left.
        public bool inset;
        // The tab of the shell, when it is not the OptionSections group of the row.
        public OptionSection? tab;
        // Order in the tab (lower first); rows without an order keep theirs after the ordered rows.
        public int order;
        // A shorter label for the shell; null keeps the label.
        public string label;
        // Hide the label (a swatch strip under its subhead).
        public bool noLabel;
        // Swatches and Grid: the picture and the short name of choice i (null: the choice text).
        public Func<int, string, Texture> thumbnail;
        public Func<string, string> shortName;
        // Stepper: the step.
        public float step = 1f;
        // Number format of the shown value (null keeps the descriptor's format): "0.0" shows 2 as "2.0".
        public string format;
        // Swatches and Grid: the display rank of a choice (lower first; equal ranks keep the list order). Null keeps
        // the list order. The choice indices stay those of the descriptor.
        public Func<string, int> rank;
        // A short note under the row (the swipe hint of the colour-mode strip); with noteTouchOnly only on touch screens.
        public string note;
        public bool noteTouchOnly;
    }

    public sealed class SliderOption : OptionDescriptor {
        public float min, max;
        // Optional live range (a family change can change the degree range); null keeps min/max.
        public Func<float> getMin, getMax;
        public bool wholeNumbers = true;
        // The track has a logarithmic scale: each factor of 10 of the value has the same length (10 to 10000 iterations).
        // The shown value and the typed value do not change. Only for a range above zero.
        public bool logarithmic;
        public Func<float> get;
        public Action<float> set;
        public Action commit;      // called when the user releases the slider or submits the value field
        public string format = "0";
    }

    public sealed class ToggleOption : OptionDescriptor {
        public Func<bool> get;
        public Action<bool> set;
        // Optional: false greys the row out and ignores input (multi-thread without Web Workers).
        public Func<bool> interactable;
    }

    public sealed class DropdownOption : OptionDescriptor {
        public Func<IList<string>> options;
        public Func<int> get;
        public Action<int> set;
        // The shown text of a choice. The choices themselves are in English: links and saved settings use them. Null: the
        // choice is the key (LocTable).
        public Func<string, string> display;
        public string Display(string choice) { return display != null ? display(choice) : Loc.T(choice); }
    }

    public sealed class ButtonOption : OptionDescriptor {
        public Action click;
        public Action pointerDown; // browsers only allow downloads from a pointer-down handler (WebGL export)
        // Optional: false while the action cannot run (an export while the view is drawn). The row still looks the same.
        public Func<bool> interactable;
    }

    public sealed class HeaderOption : OptionDescriptor { }

    // Starts a task group of the panel (OptionSections); the rows after it, up to the next group, belong to it.
    public sealed class SectionOption : OptionDescriptor {
        public OptionSection section;
    }

    // Short factory methods for descriptor lists.
    public static class Options {
        public static HeaderOption Header(string text) {
            return new HeaderOption { id = "header:" + text, label = text };
        }

        public static SectionOption Section(OptionSection section) {
            return new SectionOption { id = "section:" + section, label = OptionSections.Title(section), section = section };
        }

        public static SliderOption Slider(string id, string label, float min, float max, bool whole,
                                          Func<float> get, Action<float> set, Action commit = null, Func<bool> visible = null) {
            return new SliderOption { id = id, label = label, min = min, max = max, wholeNumbers = whole,
                                      get = get, set = set, commit = commit, visible = visible, format = whole ? "0" : "0.00" };
        }

        public static ToggleOption Toggle(string id, string label, Func<bool> get, Action<bool> set, Func<bool> visible = null) {
            return new ToggleOption { id = id, label = label, get = get, set = set, visible = visible };
        }

        public static DropdownOption Dropdown(string id, string label, Func<IList<string>> options, Func<int> get,
                                              Action<int> set, Func<bool> visible = null) {
            return new DropdownOption { id = id, label = label, options = options, get = get, set = set, visible = visible };
        }

        public static ButtonOption Button(string id, string label, Action click, Action pointerDown = null, Func<bool> visible = null) {
            return new ButtonOption { id = id, label = label, click = click, pointerDown = pointerDown, visible = visible };
        }
    }
}
