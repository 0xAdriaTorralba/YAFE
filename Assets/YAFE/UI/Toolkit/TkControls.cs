using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.UIElements;

namespace YAFE.UI.Toolkit {

    // Small controls of the shell, built from plain VisualElements and the shell USS (no default theme look).
    // Every control a finger or a pointer can use has the class "tk-hit": the checks measure those (>= 44 pt on touch).
    public static class Tk {

        public const string Hit = "tk-hit";

        public static VisualElement El(string name, params string[] classes) {
            var e = new VisualElement { name = name };
            foreach (var c in classes) e.AddToClassList(c);
            return e;
        }

        // A container that lets the pointer through to what is under it (the fractal views).
        public static VisualElement Pass(string name, params string[] classes) {
            var e = El(name, classes);
            e.pickingMode = PickingMode.Ignore;
            return e;
        }

        public static Label Text(string text, params string[] classes) {
            var l = new Label(text) { pickingMode = PickingMode.Ignore };
            foreach (var c in classes) l.AddToClassList(c);
            return l;
        }

        // Click on release inside, as a button does. 'down' runs on the pointer press (browser actions that need a
        // user gesture are armed there: share, downloads).
        public static void OnClick(VisualElement e, Action click, Action down = null) {
            e.AddToClassList(Hit);
            e.pickingMode = PickingMode.Position;
            e.AddManipulator(new Clickable(() => click?.Invoke()));
            if (down != null) e.RegisterCallback<PointerDownEvent>(_ => down(), TrickleDown.TrickleDown);
        }

        public static VisualElement IconButton(string name, string icon, Action click, string iconSize = "tk-s20", Action down = null) {
            var b = El(name, "tk-ib");
            b.Add(ToolkitIcons.Icon(icon, iconSize));
            OnClick(b, click, down);
            b.tooltip = name.StartsWith("Tk ", StringComparison.Ordinal) ? name.Substring(3) : name;
            return b;
        }

        public static VisualElement Button(string name, string label, Action click, bool primary = false, Action down = null) {
            var b = El(name, "tk-btn");
            if (primary) b.AddToClassList("tk-primary");
            b.Add(Text(label));
            OnClick(b, click, down);
            return b;
        }

        public static void SetOn(VisualElement e, bool on) { e.EnableInClassList("tk-on", on); }

        public static void SetShown(VisualElement e, bool shown) {
            var d = shown ? DisplayStyle.Flex : DisplayStyle.None;
            if (e.style.display != d) e.style.display = d;
        }

        public static void Place(VisualElement e, float? left, float? top, float? right, float? bottom, float? width = null, float? height = null) {
            e.style.position = Position.Absolute;
            e.style.left = left.HasValue ? new StyleLength(left.Value) : new StyleLength(StyleKeyword.Auto);
            e.style.top = top.HasValue ? new StyleLength(top.Value) : new StyleLength(StyleKeyword.Auto);
            e.style.right = right.HasValue ? new StyleLength(right.Value) : new StyleLength(StyleKeyword.Auto);
            e.style.bottom = bottom.HasValue ? new StyleLength(bottom.Value) : new StyleLength(StyleKeyword.Auto);
            e.style.width = width.HasValue ? new StyleLength(width.Value) : new StyleLength(StyleKeyword.Auto);
            e.style.height = height.HasValue ? new StyleLength(height.Value) : new StyleLength(StyleKeyword.Auto);
        }

        public static string Num(float v, string format) {
            return v.ToString(format, CultureInfo.InvariantCulture);
        }
    }

    // Segmented control: one selected segment. Segments are 44 pt high on touch (the selected look is inset).
    public class TkSegmented : VisualElement {
        readonly List<VisualElement> segments = new List<VisualElement>();
        public int Selected { get; private set; } = -1;
        public event Action<int> Changed;

        public TkSegmented(string name, IList<string> labels, string[] icons = null, string segmentPrefix = null) {
            this.name = name;
            AddToClassList("tk-seg");
            for (int i = 0; i < labels.Count; i++) {
                int index = i;
                var s = Tk.El((segmentPrefix ?? name) + " " + labels[i], "tk-segment");
                if (icons != null && i < icons.Length && icons[i] != null) s.Add(ToolkitIcons.Icon(icons[i], "tk-s18"));
                s.Add(Tk.Text(labels[i]));
                Tk.OnClick(s, () => Select(index, true));
                Add(s);
                segments.Add(s);
            }
        }

        public void SetLabel(int i, string text) {
            if (i < 0 || i >= segments.Count) return;
            var l = segments[i].Q<Label>();
            if (l != null && l.text != text) l.text = text;
        }

        public void Select(int index, bool notify) {
            if (index == Selected) return;
            Selected = index;
            for (int i = 0; i < segments.Count; i++) segments[i].EnableInClassList("tk-sel", i == index);
            if (notify) Changed?.Invoke(index);
        }
    }

    // Slider: the track takes the full row width and 44 pt height (touch), so the whole row is the target.
    public class TkSlider : VisualElement {
        readonly VisualElement track, fill, knob;
        readonly Label field, pfield;
        float min, max, value;
        bool whole;
        string format;
        public bool Dragging { get; private set; }
        public Action<float> OnChange;
        public Action OnCommit;

        public TkSlider(string name, string label) {
            this.name = name;
            AddToClassList("tk-row");
            AddToClassList("tk-slider");
            var top = Tk.Pass("Top", "tk-top");
            top.Add(Tk.Text(label, "tk-lab"));
            var f = Tk.Pass("Field", "tk-field");
            field = Tk.Text("", "tk-val-text");
            f.Add(field);
            top.Add(f);
            Add(top);
            track = Tk.El(name + " Track", "tk-track", Tk.Hit);
            track.Add(Tk.Pass("Rail", "tk-rail"));
            fill = Tk.Pass("Fill", "tk-fill");
            track.Add(fill);
            knob = Tk.Pass("Knob", "tk-knob");
            track.Add(knob);
            Add(track);
            var pf = Tk.Pass("PField", "tk-field", "tk-pfield");
            pfield = Tk.Text("");
            pf.Add(pfield);
            Add(pf);
            track.RegisterCallback<PointerDownEvent>(Down);
            track.RegisterCallback<PointerMoveEvent>(Move);
            track.RegisterCallback<PointerUpEvent>(Up);
            track.RegisterCallback<PointerCaptureOutEvent>(_ => End());
            track.RegisterCallback<GeometryChangedEvent>(_ => Draw());
        }

        public void SetRange(float min, float max, bool whole, string format) {
            this.min = min; this.max = max; this.whole = whole; this.format = format ?? "0";
        }

        public void SetValue(float v) {
            if (Dragging) return;
            value = v;
            Draw();
        }

        void Draw() {
            float t = max > min ? Mathf.Clamp01((value - min) / (max - min)) : 0f;
            // The knob stays inside the rail: its left edge moves from 0 to (track - knob).
            fill.style.width = Length.Percent(t * 100f);
            knob.style.left = Length.Percent(t * 100f);
            knob.style.translate = new Translate(Length.Percent(-t * 100f), 0f);
            string text = Tk.Num(value, format);
            if (field.text != text) field.text = text;
            if (pfield.text != text) pfield.text = text;
        }

        void SetFromX(float localX) {
            float w = track.resolvedStyle.width, k = knob.resolvedStyle.width;
            if (float.IsNaN(k)) k = 0f;
            if (w - k <= 0f) return;
            float v = Mathf.Lerp(min, max, Mathf.Clamp01((localX - k * 0.5f) / (w - k)));
            if (whole) v = Mathf.Round(v);
            if (Mathf.Approximately(v, value)) return;
            value = v;
            Draw();
            OnChange?.Invoke(v);
        }

        void Down(PointerDownEvent e) {
            if (e.button != 0) return;
            Dragging = true;
            track.CapturePointer(e.pointerId);
            SetFromX(e.localPosition.x);
            e.StopPropagation();
        }

        void Move(PointerMoveEvent e) {
            if (!Dragging || !track.HasPointerCapture(e.pointerId)) return;
            SetFromX(e.localPosition.x);
            e.StopPropagation();
        }

        void Up(PointerUpEvent e) {
            if (!Dragging) return;
            track.ReleasePointer(e.pointerId);
            e.StopPropagation();
            End();
        }

        void End() {
            if (!Dragging) return;
            Dragging = false;
            OnCommit?.Invoke();
        }
    }

    // Switch row: the whole row toggles.
    public class TkSwitchRow : VisualElement {
        readonly VisualElement sw;
        public bool Value { get; private set; }
        public Action<bool> OnChange;

        public TkSwitchRow(string name, string label) {
            this.name = name;
            AddToClassList("tk-row");
            Add(Tk.Text(label, "tk-lab"));
            sw = Tk.Pass("Switch", "tk-switch");
            sw.Add(Tk.Pass("Knob", "tk-knob"));
            Add(sw);
            Tk.OnClick(this, () => {
                if (ClassListContains("tk-disabled")) return;
                Set(!Value);
                OnChange?.Invoke(Value);
            });
        }

        public void Set(bool v) {
            Value = v;
            Tk.SetOn(sw, v);
        }
    }

    // Menu row: label, the current value and an up-down mark. A press opens the shell menu with the choices.
    public class TkMenuRow : VisualElement {
        readonly Label value;
        public TkMenuRow(string name, string label, Action open) {
            this.name = name;
            AddToClassList("tk-row");
            Add(Tk.Text(label, "tk-lab"));
            var v = Tk.Pass("Value", "tk-val");
            value = Tk.Text("");
            v.Add(value);
            v.Add(ToolkitIcons.Icon("updown", "tk-s16"));
            Add(v);
            Tk.OnClick(this, open);
        }

        public void SetValue(string text) {
            if (value.text != text) value.text = text;
        }
    }
}
