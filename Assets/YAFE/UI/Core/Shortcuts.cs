using System;
using UnityEngine;

namespace YAFE.UI {

    public enum UiAction { TogglePanel, ToggleControls, CopyLink, Export, Bookmarks, ResetView, Help, Close, Colour }

    // Keyboard shortcuts of the app chrome. The help overlay and the tooltips show this table, so they always agree
    // with the keys ResponsiveLayout handles. Keys of the fractal views (camera, rendering options) are listed apart:
    // an app shortcut must never take one of them.
    public static class Shortcuts {

        public struct Entry {
            public UiAction action;
            public KeyCode key;
            public string label;          // as shown on screen
            public string description;
            public bool handledByViews;   // the key belongs to the fractal views; the app only documents it

            public Entry(UiAction action, KeyCode key, string label, string description, bool handledByViews = false) {
                this.action = action;
                this.key = key;
                this.label = label;
                this.description = description;
                this.handledByViews = handledByViews;
            }
        }

        public static readonly Entry[] Table = {
            new Entry(UiAction.TogglePanel, KeyCode.M, "M", "Show or hide the options panel"),
            new Entry(UiAction.Colour, KeyCode.K, "K", "Go to the colour options"),
            new Entry(UiAction.ToggleControls, KeyCode.U, "U", "Hide all controls (Esc or U shows them again)"),
            new Entry(UiAction.CopyLink, KeyCode.L, "L", "Copy a link to this view"),
            new Entry(UiAction.Export, KeyCode.X, "X", "Go to the export options"),
            new Entry(UiAction.Bookmarks, KeyCode.B, "B", "Open the bookmarks"),
            new Entry(UiAction.ResetView, KeyCode.R, "R", "Reset the view", true),
            new Entry(UiAction.Help, KeyCode.F1, "F1", "Show this help"),
            new Entry(UiAction.Close, KeyCode.Escape, "Esc", "Close the help or show the controls again"),
        };

        // Keys the fractal views read for themselves (camera movement, zoom, rendering options, text fields).
        public static readonly KeyCode[] ViewKeys = {
            KeyCode.W, KeyCode.A, KeyCode.S, KeyCode.D, KeyCode.Q, KeyCode.E, KeyCode.R, KeyCode.Z, KeyCode.C, KeyCode.I,
            KeyCode.T, KeyCode.O, KeyCode.P, KeyCode.H, KeyCode.F, KeyCode.V,
            KeyCode.UpArrow, KeyCode.DownArrow, KeyCode.LeftArrow, KeyCode.RightArrow,
            KeyCode.Plus, KeyCode.Minus, KeyCode.Equals, KeyCode.KeypadPlus, KeyCode.KeypadMinus,
            KeyCode.LeftBracket, KeyCode.RightBracket, KeyCode.Comma, KeyCode.Period,
            KeyCode.LeftShift, KeyCode.Tab, KeyCode.Return, KeyCode.KeypadEnter,
        };

        public static bool TryGet(UiAction action, out Entry entry) {
            foreach (var e in Table) {
                if (e.action == action) { entry = e; return true; }
            }
            entry = default(Entry);
            return false;
        }

        // The key label of an action ("M"), or "" when it has no key.
        public static string LabelFor(UiAction action) {
            return TryGet(action, out var e) ? e.label : "";
        }

        public static bool IsViewKey(KeyCode key) {
            return Array.IndexOf(ViewKeys, key) >= 0;
        }
    }
}
