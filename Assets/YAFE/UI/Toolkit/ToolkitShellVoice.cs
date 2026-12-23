using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.Accessibility;
using UnityEngine.UIElements;
using YAFE.Localization;

namespace YAFE.UI.Toolkit {

    // The shell for a screen reader (issue 25; docs/design/ACCESSIBILITY.md). Unity shows a screen
    // reader only the nodes of AssistiveSupport.activeHierarchy. This file makes these nodes
    // from the controls and the texts on the screen, only while a screen reader is on.
    //  - One node per control (the stops of the keyboard, each segment on its own) and per text that is not a part of a
    //    control. The order is the order of the tree.
    //  - A slider and a fractal view take the "increment" and "decrement" actions: 10 % of the track; zoom in and out.
    //  - An open menu or dialog is alone in the hierarchy.
    // The set is compared four times per second. The same controls: only their texts, states and frames are written again.
    public partial class ToolkitShell {

        struct VoiceItem {
            public VisualElement e;      // null: a view
            public FocusView view;
            public string key, label, value, hint;
            public AccessibilityRole role;
            public AccessibilityState state;
            public bool press, adjust;
        }

        AccessibilityHierarchy voice;
        readonly List<AccessibilityNode> voiceNodes = new List<AccessibilityNode>();
        List<VoiceItem> voiceItems = new List<VoiceItem>();
        string voiceScope = "", voiceToast = "";
        readonly string[] voiceOpeners = new string[3];   // as openers, for the screen reader
        int voiceLevel;
        string voicePanelUnder = "";   // as panelUnder
        string voiceFocus;   // the key of the item with the focus of the screen reader
        float nextVoice;

        // How the bridge is used: the checks read it in "voicedump".
        public int VoiceNodeCount { get { return voice != null ? voiceNodes.Count : 0; } }

        public static bool VoiceOn { get { return Instance != null && Instance.voice != null; } }

        void SimulateVoice(bool on) {
            AssistiveSupport.screenReaderStatusOverride = on ? AssistiveSupport.ScreenReaderStatusOverride.ForceEnabled : AssistiveSupport.ScreenReaderStatusOverride.OSDriven;
            nextVoice = 0f;
        }

        void UpdateVoice() {
            if (Time.unscaledTime < nextVoice) return;
            nextVoice = Time.unscaledTime + 0.25f;
            if (!AssistiveSupport.isScreenReaderEnabled) {
                if (voice != null) StopVoice();
                return;
            }
            if (voice == null) SetImmersive(false);   // hidden controls have no nodes, and a tap does not show them
            var items = VoiceItems();
            bool same = voice != null && items.Count == voiceItems.Count;
            for (int i = 0; same && i < items.Count; i++) same = items[i].key == voiceItems[i].key && items[i].e == voiceItems[i].e;
            string scope = Scope() + "|" + Page;
            bool newScreen = scope != voiceScope;
            voiceScope = scope;
            voiceItems = items;
            if (!same) BuildVoice();
            for (int i = 0; i < items.Count; i++) WriteNode(voiceNodes[i], items[i]);
            if (!same) {
                if (newScreen) {
                    // A closed menu gives the focus back to the control that opened it.
                    int level = Level();
                    if (level > voiceLevel) for (int i = voiceLevel; i < level; i++) voiceOpeners[i] = voiceFocus;
                    if (level == 2 && voiceLevel < 2) voicePanelUnder = Panel.ToString();
                    // A panel that a row of the menu opened takes the focus.
                    bool back = level < voiceLevel && !(level == 1 && Panel.ToString() != voicePanelUnder);
                    if (back) voiceFocus = voiceOpeners[level];
                    AccessibilityNode first = back ? SameVoiceNode() : null;
                    voiceLevel = level;
                    // A panel that has just opened can have no layout yet: then the next round looks again.
                    if (first == null) first = FirstVoiceNode();
                    if (first == null && Level() > 0) voiceScope = "";
                    else {
                        if (first != null) voiceFocus = voiceItems[voiceNodes.IndexOf(first)].key;
                        AssistiveSupport.notificationDispatcher.SendScreenChanged(first);
                    }
                }
                else AssistiveSupport.notificationDispatcher.SendLayoutChanged(SameVoiceNode());
            }
            // A message at the top of the screen (saved, copied, an error) is read out.
            string message = Time.unscaledTime < toastUntil && toastLabel != null ? Plain(toastLabel.text) : "";
            if (message.Length > 0 && message != voiceToast) AssistiveSupport.notificationDispatcher.SendAnnouncement(message);
            voiceToast = message;
        }

        void StopVoice() {
            if (ReferenceEquals(AssistiveSupport.activeHierarchy, voice)) AssistiveSupport.activeHierarchy = null;
            voice = null;
            voiceNodes.Clear();
            voiceItems.Clear();
            voiceScope = voiceToast = "";
            voiceFocus = null;
            voiceLevel = 0;
        }

        void BuildVoice() {
            voice = new AccessibilityHierarchy();
            voiceNodes.Clear();
            for (int i = 0; i < voiceItems.Count; i++) {
                var item = voiceItems[i];
                var node = voice.AddNode(item.label, null);
                int index = i;
                // On a phone the system also sends a tap to the middle of the control (Unity's manual, AccessibilityNode
                // .invoked): that tap is the press, and a second one would switch a switch back.
                if (item.press && !Application.isMobilePlatform) node.invoked += () => VoicePress(index);
                if (item.adjust) {
                    node.incremented += () => VoiceAdjust(index, 1);
                    node.decremented += () => VoiceAdjust(index, -1);
                }
                node.dismissed += VoiceDismiss;
                node.focusChanged += (n, on) => { if (on && voiceNodes.Contains(n)) { voiceFocus = item.key; VoiceShow(index); } };
                voiceNodes.Add(node);
            }
            AssistiveSupport.activeHierarchy = voice;
        }

        void WriteNode(AccessibilityNode node, VoiceItem item) {
            if (node.label != item.label) node.label = item.label;
            if (node.value != item.value) node.value = item.value;
            if (node.hint != item.hint) node.hint = item.hint;
            if (node.role != item.role) node.role = item.role;
            if (node.state != item.state) node.state = item.state;
            Rect frame = VoiceFrame(item);
            if (node.frame != frame) node.frame = frame;
        }

        // Pixels of the screen, origin at the top left.
        Rect VoiceFrame(VoiceItem item) {
            Rect r = item.e != null ? item.e.worldBound : FreeCell(item.view);
            if (item.e != null && item.e == scrim) {
                // The larger free part above or below the menu.
                Rect m = menu.worldBound;
                r = m.yMin - r.yMin > r.yMax - m.yMax ? Rect.MinMaxRect(r.xMin, r.yMin, r.xMax, m.yMin) : Rect.MinMaxRect(r.xMin, m.yMax, r.xMax, r.yMax);
            }
            return new Rect(r.x * Scale, r.y * Scale, r.width * Scale, r.height * Scale);
        }

        // The cell of a view without the panel that covers its middle: a tap there must not reach the panel.
        Rect FreeCell(FocusView v) {
            Rect r = ViewCell(v);
            var p = PanelRoot();
            if (p == null || !IsShown(p) || !p.worldBound.Contains(r.center)) return r;
            Rect m = p.worldBound, best = Rect.zero;
            foreach (var part in new[] { Rect.MinMaxRect(r.xMin, r.yMin, r.xMax, m.yMin), Rect.MinMaxRect(r.xMin, m.yMax, r.xMax, r.yMax),
                                         Rect.MinMaxRect(r.xMin, r.yMin, m.xMin, r.yMax), Rect.MinMaxRect(m.xMax, r.yMin, r.xMax, r.yMax) })
                if (part.width > 0f && part.height > 0f && part.width * part.height > best.width * best.height) best = part;
            return best;
        }

        // Room for a finger, and no control in the middle.
        bool ViewIsFree(FocusView v) {
            Rect r = FreeCell(v);
            return r.width >= 44f && r.height >= 44f && !ControlAt(r.center);
        }

        Rect ViewCell(FocusView v) { return v == FocusView.Mandelbrot ? cellM : v == FocusView.Julia ? cellJ : cellStage; }

        // The control that had the focus of the screen reader, in the new hierarchy: a new tab does not move the focus away.
        AccessibilityNode SameVoiceNode() {
            if (voiceFocus == null) return null;
            for (int i = 0; i < voiceItems.Count; i++) if (voiceItems[i].key == voiceFocus && voiceItems[i].key != "text") return voiceNodes[i];
            return null;
        }

        AccessibilityNode FirstVoiceNode() {
            var into = menuOpen || DialogOpen ? ScopeRoot() : PanelRoot();
            if (into == null) return null;
            for (int i = 0; i < voiceItems.Count; i++) if (voiceItems[i].e != null && voiceItems[i].e != grabHit && into.Contains(voiceItems[i].e)) return voiceNodes[i];
            return null;
        }

        // ---- actions ----

        // On a phone: the tap that the system sends when a view is activated. It never hides the controls.
        void VoiceTapped() {
            if (menuOpen) { CloseMenu(); return; }
            if (Time.unscaledTime - menuClosedAt < 0.8f) return;   // the end of the tap that closed the menu
            int i = voiceItems.FindIndex(x => x.key == voiceFocus);
            if (i >= 0 && voiceItems[i].e == null && voiceItems[i].press) VoicePress(i);
        }

        // The gesture "back" of VoiceOver (a Z with two fingers): the way of Esc.
        bool VoiceDismiss() {
            nextVoice = Time.unscaledTime + 0.05f;
            if (menuOpen) { CloseMenu(); return true; }
            if (DialogOpen) { dialog.Cancel(); return true; }
            if (Panel != ShellPanel.None) { ClosePanel(); return true; }
            return false;
        }

        bool VoicePress(int i) {
            if (i >= voiceItems.Count) return false;
            var item = voiceItems[i];
            Debug.Log("[Toolkit] voice press " + item.key);
            nextVoice = Time.unscaledTime + 0.05f;
            if (item.e is TextField f) { f.Focus(); return true; }
            if (item.e != null && item.e == scrim) { CloseMenu(); return true; }
            if (item.e != null) return Tk.Press(item.e);
            focusedView = item.view;
            focused = null;
            bool done = FocusPress();
            ClearFocus();
            return done;
        }

        void VoiceAdjust(int i, int dir) {
            if (i >= voiceItems.Count) return;
            var item = voiceItems[i];
            nextVoice = Time.unscaledTime + 0.05f;
            if (item.e == null) {
                focusedView = item.view;
                focused = null;
                MoveView(0f, 0f, dir > 0 ? 0.6f : 1f / 0.6f);
                ClearFocus();
                return;
            }
            var slider = item.e.GetFirstAncestorOfType<TkSlider>();
            if (slider == null) return;
            slider.Nudge(dir, true);
            slider.CommitNudge();
        }

        // The control that the screen reader goes to is scrolled into view.
        void VoiceShow(int i) {
            if (i >= voiceItems.Count || voiceItems[i].e == null) return;
            var e = voiceItems[i].e;
            for (var x = e.hierarchy.parent; x != null; x = x.hierarchy.parent) if (x is ScrollView sv) sv.ScrollTo(e);
            nextVoice = Time.unscaledTime + 0.05f;
        }

        // ---- what the nodes say ----

        List<VoiceItem> VoiceItems() {
            var list = new List<VoiceItem>();
            var scope = ScopeRoot();
            if (scope == null) return list;
            if (scope == root && Page != YafePage.Welcome) foreach (var s in Stops(root)) if (s.e == null && ViewIsFree(s.view)) list.Add(ViewItem(s.view));
            VoiceWalk(scope, list);
            // A press outside a menu closes it: that place has a node too.
            if (menuOpen) list.Add(new VoiceItem { e = scrim, key = "close menu", role = AccessibilityRole.Button, press = true, label = Loc.T("Close") });
            return list;
        }

        // One view on the screen: the read-out is its value. Two views: the read-out has a node of its own.
        bool ReadoutOfView { get { return Page == YafePage.Gpu3D || ShellLayout.ForClass(Mode, Class) != ViewMode.Both; } }

        bool IsReadout(Label l) { return l == readoutLabel || l == statusLabel; }

        VoiceItem ViewItem(FocusView v) {
            bool three = v == FocusView.Three;
            return new VoiceItem {
                // VoiceOver adjusts only a slider: on an image it does not take the swipes up and down.
                view = v, key = "view " + v, role = AccessibilityRole.Slider, adjust = true, press = !three,
                label = three ? Loc.T("3D fractal") : v.ToString(),
                value = ReadoutOfView ? readoutVoice : "",
                hint = Loc.T(v == FocusView.Mandelbrot ? "Swipe up or down to zoom. Double tap: Julia constant at the centre." : "Swipe up or down to zoom.")
            };
        }

        void VoiceWalk(VisualElement e, List<VoiceItem> into) {
            // The message at the top is read out when it comes (UpdateVoice).
            if (e == focusRing || e == focusTip || e == toast || e.resolvedStyle.display == DisplayStyle.None) return;
            if (IsVoiceControl(e)) {
                into.Add(ControlItem(e));
                // The parts of a button are its label. The switch row and the like are leaves too.
                if (e.childCount == 0 || e is TextField || !HasControl(e)) return;
            } else if (e is Label l) {
                if (IsReadout(l) && ReadoutOfView) return;
                if (!string.IsNullOrEmpty(l.text) && IsShown(l) && !NamesControl(l) && (InScroll(l) ? Reachable(l) : TextUncovered(l))) into.Add(TextItem(l));
                return;
            }
            foreach (var c in e.hierarchy.Children()) VoiceWalk(c, into);
        }

        // The pointer goes through a text to the panel or the chip that holds it.
        bool TextUncovered(Label l) {
            var p = root.panel.Pick(l.worldBound.center);
            return p == null || p == l || p.Contains(l) || p == grabHit;
        }

        // A disabled control has a node with the state "disabled": the keyboard skips it, a screen reader says it.
        bool IsVoiceControl(VisualElement e) {
            if (IsStop(e)) return true;
            return e.ClassListContains(Tk.Hit) && e != paletteBar && e.pickingMode != PickingMode.Ignore && Disabled(e) && IsShown(e) && Reachable(e);
        }

        static bool Disabled(VisualElement e) {
            for (var x = e; x != null; x = x.hierarchy.parent) if (x.ClassListContains("tk-disabled")) return true;
            return false;
        }

        bool HasControl(VisualElement e) {
            foreach (var c in e.hierarchy.Children()) if (IsVoiceControl(c) || HasControl(c)) return true;
            return false;
        }

        // The label of a row with a control is the name of that control: it has no node of its own.
        static bool NamesControl(Label l) {
            if (l.ClassListContains("tk-step-val")) return true;
            if (!l.ClassListContains("tk-lab")) return false;
            for (var x = l.hierarchy.parent; x != null; x = x.hierarchy.parent) if (x is TkSlider || x is TkStepper) return true;
            return false;
        }

        VoiceItem TextItem(Label l) {
            bool head = l.ClassListContains("tk-ttl") || l.ClassListContains("tk-cap") || l.ClassListContains("tk-help-sec");
            return new VoiceItem { e = l, key = "text", label = IsReadout(l) ? readoutVoice : Plain(l.text), role = head ? AccessibilityRole.Header : AccessibilityRole.StaticText };
        }

        VoiceItem ControlItem(VisualElement e) {
            var item = new VoiceItem { e = e, key = e.name, role = AccessibilityRole.Button, press = true };
            if (Disabled(e)) { item.state = AccessibilityState.Disabled; item.press = false; }
            else if (e.ClassListContains("tk-sel") || e.ClassListContains("tk-on")) item.state = AccessibilityState.Selected;
            var slider = e.GetFirstAncestorOfType<TkSlider>();
            var stepper = e.GetFirstAncestorOfType<TkStepper>();
            if (e is TextField f) {
                item.role = AccessibilityRole.TextField;
                item.hint = Loc.T("Double tap to write.");
                item.value = f.value;
                item.label = slider != null ? RowLabel(slider) : !string.IsNullOrEmpty(f.tooltip) ? f.tooltip : RowLabel(f.hierarchy.parent);
            } else if (e.ClassListContains("tk-track") && slider != null) {
                item.role = AccessibilityRole.Slider;
                item.label = RowLabel(slider);
                item.value = slider.Shown;
                item.adjust = item.state != AccessibilityState.Disabled;
                item.press = false;
            } else if (e is TkSwitchRow sw) {
                item.role = AccessibilityRole.Toggle;
                item.label = RowLabel(e);
                item.value = Loc.T(sw.Value ? "On" : "Off");
                if (item.state != AccessibilityState.Disabled) item.state = AccessibilityState.None;   // the value says it
            } else if (e is TkMenuRow row) {
                item.role = AccessibilityRole.Button;   // VoiceOver says no type for the role Dropdown
                item.label = RowLabel(e);
                item.value = row.Shown;
            } else if (stepper != null) {
                item.label = e.tooltip;
                item.value = stepper.Shown;
            } else {
                string own = TextsOf(e);
                item.label = own.Length > 0 && !e.ClassListContains("tk-ib") ? own : !string.IsNullOrEmpty(e.tooltip) ? e.tooltip : own;
                if (e.ClassListContains("tk-tab")) item.role = AccessibilityRole.TabButton;
            }
            if (string.IsNullOrEmpty(item.label)) item.label = e.name.StartsWith("Tk ", StringComparison.Ordinal) ? e.name.Substring(3) : e.name;
            return item;
        }

        static string RowLabel(VisualElement row) {
            for (var x = row; x != null; x = x.hierarchy.parent) {
                var l = x.Q<Label>(className: "tk-lab");
                if (l != null) return Plain(l.text);
                if (x is ScrollView) break;
            }
            return "";
        }

        static string TextsOf(VisualElement e) {
            var sb = new StringBuilder();
            e.Query<Label>().ForEach(l => {
                if (string.IsNullOrEmpty(l.text) || !IsShown(l)) return;
                if (sb.Length > 0) sb.Append(", ");
                sb.Append(Plain(l.text));
            });
            return sb.ToString();
        }

        static readonly Regex RichTag = new Regex("<[^<>]+>");
        static string Plain(string text) { return RichTag.Replace(text ?? "", "").Trim(); }

        // ---- the checks ----

        [Serializable] class VoiceLine { public string role, label, value, state, hint; public float x, y, w, h; }
        [Serializable] class VoiceList { public bool on, active; public int count; public VoiceLine[] nodes; }

        // "[Toolkit] voice {...}": the nodes as Unity has them, frames in points of the device.
        public void DumpVoice() {
            nextVoice = 0f;
            UpdateVoice();
            var lines = new List<VoiceLine>();
            float s = Mathf.Max(0.01f, Scale * ScreenPt.x / Mathf.Max(1f, FullPt.x));
            foreach (var n in voiceNodes)
                lines.Add(new VoiceLine { role = n.role.ToString(), label = n.label, value = n.value, state = n.state.ToString(), hint = n.hint,
                    x = Mathf.Round(n.frame.x / s), y = Mathf.Round(n.frame.y / s), w = Mathf.Round(n.frame.width / s), h = Mathf.Round(n.frame.height / s) });
            Debug.Log("[Toolkit] voice " + JsonUtility.ToJson(new VoiceList {
                on = AssistiveSupport.isScreenReaderEnabled, active = voice != null && ReferenceEquals(AssistiveSupport.activeHierarchy, voice), count = lines.Count, nodes = lines.ToArray() }));
        }
    }
}
