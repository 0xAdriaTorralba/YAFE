using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace YAFE.UI.Toolkit {

    // The help of the shell ([43] phase 2b M4): the touch gestures, the mouse and the keys of the page (HelpTopics, the
    // shell texts). Phones: the large bottom sheet (side panel in landscape) with the title "Help". iPad and desktop: a
    // card in the middle of the screen. The help button (nav bar, left island), F1 and H (not on the 3D page, where H
    // is the shadows key) open and close it; Esc and the close button close it. The uGUI help overlay never opens while
    // the shell is on (ResponsiveLayout.ToggleHelp comes here).
    public partial class ToolkitShell {

        VisualElement helpCard, helpHead, helpButtonRegular;
        ScrollView helpScroll;
        string helpKey = "";

        public bool HelpShown { get { return Panel == ShellPanel.Help; } }

        void BuildHelp() {
            helpScroll = new ScrollView(ScrollViewMode.Vertical) { name = "Tk Help Scroll" };
            helpScroll.AddToClassList("tk-scroll");
            helpScroll.AddToClassList("tk-help-scroll");
            helpScroll.verticalScrollerVisibility = ScrollerVisibility.Hidden;
            helpScroll.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            helpScroll.touchScrollBehavior = ScrollView.TouchScrollBehavior.Clamped;
            helpCard = Tk.El("Tk Help Card", "tk-helpcard");
            helpHead = Tk.Pass("Head", "tk-helphead");
            helpHead.Add(Tk.Text("Help", "tk-ttl"));
            var close = Tk.IconButton("Tk Help Close", "close", ClosePanel);
            close.tooltip = "Close (Esc)";
            helpHead.Add(close);
            helpCard.Add(helpHead);
            panelLayer.Add(helpCard);
            Tk.SetShown(helpCard, false);
        }

        public void ToggleHelp() {
            if (Panel == ShellPanel.Help) ClosePanel();
            else OpenHelp();
        }

        public void OpenHelp() {
            if (Panel == ShellPanel.Palette && !ClosePaletteEditor(false)) return;   // unsaved changes: the editor warns first
            if (Panel == ShellPanel.Welcome) MarkWelcomeSeen();
            Panel = ShellPanel.Help;   // the large sheet (SheetHeightFor); the detent of the other panels stays
            Immersive = false;
            CloseMenu();
            helpKey = "";
            helpScroll.scrollOffset = Vector2.zero;
            Debug.Log("[Toolkit] help open");
        }

        // The sections of the page; built again when the page or the input kind changes.
        // Touch screens: the haptics setting at the end of the help (regular screens have no more menu, [43] M4.1).
        TkSwitchRow helpHaptics;

        void FillHelp() {
            string key = Page + "|" + Touch + "|" + HapticsInMenu;
            if (key == helpKey) { if (helpHaptics != null) helpHaptics.Set(ShellHaptics.Enabled); return; }
            helpKey = key;
            helpScroll.Clear();
            helpHaptics = null;
            int n = 0;
            foreach (var s in HelpTopics.Sections(Page, Touch, true)) {
                var cap = Tk.Text(s.title.ToUpperInvariant(), "tk-help-sec");
                cap.name = "Tk Help Section " + s.title;
                if (n++ == 0) cap.style.marginTop = 4f;
                helpScroll.Add(cap);
                foreach (var r in s.rows) {
                    var row = Tk.Pass("Tk Help Row " + r.keys, "tk-help-row");
                    row.Add(Tk.Text(r.keys, "tk-help-key"));
                    row.Add(Tk.Text(r.text, "tk-help-text"));
                    helpScroll.Add(row);
                }
                foreach (var l in s.lines) helpScroll.Add(Tk.Text(l, "tk-help-text"));
                foreach (var note in s.notes) {
                    var t = Tk.Text(note, "tk-help-text", "tk-dim");
                    t.style.marginTop = 6f;
                    helpScroll.Add(t);
                }
            }
            if (HapticsInMenu) {
                var cap = Tk.Text("SETTINGS", "tk-help-sec");
                cap.name = "Tk Help Section Settings";
                helpScroll.Add(cap);
                helpHaptics = new TkSwitchRow("Tk Help Haptics", HapticsItem);
                helpHaptics.AddToClassList("tk-help-switch");
                helpHaptics.Set(ShellHaptics.Enabled);
                helpHaptics.OnChange = SetHaptics;
                helpScroll.Add(helpHaptics);
            }
        }

        // compact: in the sheet body (the sheet head has the title and the close button). Regular: the card.
        void LayoutHelp(bool compact, bool on, float W, float H, float sat, float sab, float sal, float sar) {
            Tk.SetShown(helpCard, on && !compact);
            if (!on) {
                if (helpScroll.parent != null) helpScroll.RemoveFromHierarchy();
                return;
            }
            FillHelp();
            if (compact) {
                if (helpScroll.parent != sheetBody) sheetBody.Add(helpScroll);
                helpScroll.contentContainer.style.paddingLeft = 16f;
                helpScroll.contentContainer.style.paddingBottom = sab + 12f;
                return;
            }
            if (helpScroll.parent != helpCard) helpCard.Add(helpScroll);
            float w = Mathf.Min(600f, W - sal - sar - 48f);
            float top = sat + 72f, bottom = sab + 72f;
            float h = Mathf.Max(200f, H - top - bottom);
            Tk.Place(helpCard, sal + (W - sal - sar - w) * 0.5f, top, null, null, w, h);
            helpScroll.contentContainer.style.paddingLeft = 20f;
            helpScroll.contentContainer.style.paddingRight = 20f;
            helpScroll.contentContainer.style.paddingBottom = 16f;
        }
    }
}
