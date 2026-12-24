using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;
using UnityEngine.UIElements;
using YAFE.Localization;

namespace YAFE.UI.Toolkit {

    // Small controls of the shell, built from plain VisualElements and the shell USS (no default theme look).
    // The labels that a control takes are English keys (LocTable): the control shows their text in the language in use.
    // Tk.Text, SetLabel and SetValue take the final text.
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
            l.RegisterCallback<GeometryChangedEvent>(_ => KeepEveryLine(l));
            l.RegisterCallback<ChangeEvent<string>>(_ => KeepEveryLine(l));
            return l;
        }

        // The layout finds the height of a text that wraps, and then puts the edges of the label on whole pixels. The
        // label can lose a part of a pixel of its width there, and a line that filled it breaks: the text has one line
        // more than the label, and that line is lost. Such a label gets the height that its lines need.
        static void KeepEveryLine(Label l) {
            if (l.panel == null || !(l.contentRect.width >= 1f) || l.resolvedStyle.whiteSpace != WhiteSpace.Normal) return;
            float need = LinesHeight(l), extra = l.layout.height - l.contentRect.height;
            if (need > l.contentRect.height + 1f) l.style.minHeight = need + extra;
            else if (HasKeptHeight(l) && l.style.minHeight.value.value > need + extra + 1f) l.style.minHeight = StyleKeyword.Null;
        }

        static bool HasKeptHeight(Label l) {
            return l.style.minHeight.keyword == StyleKeyword.Undefined && l.style.minHeight.value.value > 0f;
        }

        // A kept height can be the only thing that holds a label at its size, and then a smaller font does not change the
        // label and KeepEveryLine does not run. For a change of the font sizes or of the scale: the labels get their own
        // height again, and KeepEveryLine runs where that is not enough.
        public static void ForgetKeptHeights(VisualElement root) {
            root.Query<Label>().ForEach(l => { if (HasKeptHeight(l)) l.style.minHeight = StyleKeyword.Null; });
        }

        // The height of all the lines of a text that wraps, at the width of its label. The measure takes whole pixels and
        // drops the rest: the 0.02 pixels are there so that a rounding error in the width does not lose a pixel.
        public static float LinesHeight(Label l) {
            float width = l.contentRect.width + 0.02f / Mathf.Max(l.scaledPixelsPerPoint, 0.01f);
            return l.MeasureTextSize(l.text, width, VisualElement.MeasureMode.Exactly, 0f, VisualElement.MeasureMode.Undefined).y;
        }

        // Click on release inside, as a button does. 'down' runs on the pointer press (browser actions that need a
        // user gesture are armed there: share, downloads).
        public static void OnClick(VisualElement e, Action click, Action down = null) {
            e.AddToClassList(Hit);
            e.pickingMode = PickingMode.Position;
            e.AddManipulator(new Clickable(() => click?.Invoke()));
            SetPress(e, () => { down?.Invoke(); click?.Invoke(); });
            if (down != null) e.RegisterCallback<PointerDownEvent>(_ => down(), TrickleDown.TrickleDown);
        }

        // What Enter does on a control with the keyboard focus (the press and the click in one step). OnClick sets it; a
        // control with its own pointer code sets it itself.
        static readonly ConditionalWeakTable<VisualElement, Action> presses = new ConditionalWeakTable<VisualElement, Action>();

        public static void SetPress(VisualElement e, Action press) {
            presses.Remove(e);
            presses.Add(e, press);
        }

        public static bool Press(VisualElement e) {
            if (e == null || !presses.TryGetValue(e, out Action a)) return false;
            a();
            return true;
        }

        // label: what the button does, in English (a key of LocTable). It is the name of the button (tooltip).
        public static VisualElement IconButton(string name, string icon, string label, Action click, string iconSize = "tk-s20", Action down = null) {
            var b = El(name, "tk-ib");
            b.Add(ToolkitIcons.Icon(icon, iconSize));
            OnClick(b, click, down);
            b.tooltip = Loc.T(label);
            return b;
        }

        public static VisualElement Button(string name, string label, Action click, bool primary = false, Action down = null) {
            var b = El(name, "tk-btn");
            if (primary) b.AddToClassList("tk-primary");
            b.Add(Text(Loc.T(label)));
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

        // A typed number: invariant culture, a comma taken as the decimal point, a leading + allowed.
        public static bool TryParse(string text, out float v) {
            v = 0f;
            if (string.IsNullOrWhiteSpace(text)) return false;
            // Units of the shown value ("196°", "35 %") may stay in the text.
            string t = text.Trim().TrimEnd('%', '\u00B0', ' ').Replace(',', '.').Replace('\u2212', '-');
            return float.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out v) && !float.IsNaN(v) && !float.IsInfinity(v);
        }

        // Upper case for subheads (UI Toolkit has no text-transform).
        public static Label Cap(string name, string text) {
            var l = Text(Loc.T(text).ToUpperInvariant(), "tk-cap");
            l.name = name;
            return l;
        }
    }

    // Segmented control: one selected segment. Segments are 44 pt high on touch (the selected look is inset).
    public class TkSegmented : VisualElement {
        readonly List<VisualElement> segments = new List<VisualElement>();
        public int Selected { get; private set; } = -1;
        public event Action<int> Changed;

        // display(i): the shown text of segment i; null uses its label as the key.
        public TkSegmented(string name, IList<string> labels, string[] icons = null, string segmentPrefix = null, Func<int, string> display = null) {
            this.name = name;
            AddToClassList("tk-seg");
            for (int i = 0; i < labels.Count; i++) {
                int index = i;
                var s = Tk.El((segmentPrefix ?? name) + " " + labels[i], "tk-segment");
                if (icons != null && i < icons.Length && icons[i] != null) s.Add(ToolkitIcons.Icon(icons[i], "tk-s18"));
                s.Add(Tk.Text(display != null ? display(i) : Loc.T(labels[i])));
                Tk.OnClick(s, () => Pick(index));
                Add(s);
                segments.Add(s);
            }
        }

        public void SetLabel(int i, string text) {
            if (i < 0 || i >= segments.Count) return;
            var l = segments[i].Q<Label>();
            if (l != null && l.text != text) l.text = text;
        }

        // A pick by the user (a click or a tap): the selection feedback, then Changed.
        public void Pick(int index) {
            if (index != Selected) ShellHaptics.Selection();
            Select(index, true);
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
        readonly TkValueField field, pfield;
        float min, max, value;
        bool whole, logarithmic;
        string format;
        public bool Dragging { get; private set; }
        public Action<float> OnChange;
        public Action OnCommit;

        // leading: an optional control before the track (the play / pause button of colour cycling).
        public TkSlider(string name, string label, VisualElement leading = null) {
            this.name = name;
            AddToClassList("tk-row");
            AddToClassList("tk-slider");
            var top = Tk.Pass("Top", "tk-top");
            top.Add(Tk.Text(Loc.T(label), "tk-lab"));
            var f = Tk.Pass("Field", "tk-field");
            field = new TkValueField(name + " Field");
            field.Submit = Submit;
            f.Add(field);
            top.Add(f);
            Add(top);
            var line = Tk.Pass("Line", "tk-line");
            if (leading != null) line.Add(leading);
            track = Tk.El(name + " Track", "tk-track", Tk.Hit);
            track.Add(Tk.Pass("Rail", "tk-rail"));
            fill = Tk.Pass("Fill", "tk-fill");
            track.Add(fill);
            knob = Tk.Pass("Knob", "tk-knob");
            track.Add(knob);
            line.Add(track);
            Add(line);
            var pf = Tk.Pass("PField", "tk-field", "tk-pfield");
            pfield = new TkValueField(name + " PField");
            pfield.Submit = Submit;
            pf.Add(pfield);
            Add(pf);
            track.RegisterCallback<PointerDownEvent>(Down);
            track.RegisterCallback<PointerMoveEvent>(Move);
            track.RegisterCallback<PointerUpEvent>(Up);
            track.RegisterCallback<PointerCaptureOutEvent>(_ => End());
            track.RegisterCallback<GeometryChangedEvent>(_ => Draw());
        }

        // logarithmic: the scale of the track (SliderScale); the value, the field and the limits do not change.
        public void SetRange(float min, float max, bool whole, string format, bool logarithmic = false) {
            this.min = min; this.max = max; this.whole = whole; this.format = format ?? "0";
            this.logarithmic = logarithmic;
        }

        public float Value { get { return value; } }
        public float Max { get { return max; } }
        public string Shown { get { return Tk.Num(value, format); } }
        public bool Editing { get { return field.Editing || pfield.Editing; } }

        public void SetValue(float v) {
            if (Dragging || Editing || nudged) return;
            value = v;
            Draw();
        }

        // A value typed in a field (Enter or focus out): clamped to the range, rounded for whole numbers.
        void Submit(string text) {
            if (!Tk.TryParse(text, out float v)) { Draw(); return; }
            v = Mathf.Clamp(v, Mathf.Min(min, max), Mathf.Max(min, max));
            if (whole) v = Mathf.Round(v);
            value = v;
            Draw();
            OnChange?.Invoke(v);
            OnCommit?.Invoke();
        }

        // Sets the value as the user would (the play / pause button).
        public void Set(float v) {
            value = Mathf.Clamp(v, Mathf.Min(min, max), Mathf.Max(min, max));
            Draw();
            OnChange?.Invoke(value);
            OnCommit?.Invoke();
        }

        // The arrow keys: 1 % of the track, or 10 % (big); at least 1 for whole numbers and one digit of the shown value.
        // The value changes at once; CommitNudge ends the change as the end of a drag does.
        public void Nudge(int dir, bool big) {
            float t = SliderScale.Position(value, min, max, logarithmic) + dir * (big ? 0.1f : 0.01f);
            float v = SliderScale.Value(t, min, max, logarithmic);
            if (whole) {
                v = Mathf.Round(v);
                if (Mathf.Approximately(v, value)) v = value + dir;
            }
            NudgeTo(v);
        }

        public void NudgeToEnd(int dir) { NudgeTo(dir > 0 ? max : min); }

        void NudgeTo(float v) {
            v = Mathf.Clamp(v, Mathf.Min(min, max), Mathf.Max(min, max));
            if (Mathf.Approximately(v, value)) return;
            value = v;
            Draw();
            nudged = true;
            OnChange?.Invoke(v);
        }

        bool nudged;

        public void CommitNudge() {
            if (!nudged) return;
            nudged = false;
            OnCommit?.Invoke();
        }

        void Draw() {
            float t = SliderScale.Position(value, min, max, logarithmic);
            // The knob stays inside the rail: its left edge moves from 0 to (track - knob).
            fill.style.width = Length.Percent(t * 100f);
            knob.style.left = Length.Percent(t * 100f);
            knob.style.translate = new Translate(Length.Percent(-t * 100f), 0f);
            string text = Tk.Num(value, format);
            field.Show(text);
            pfield.Show(text);
        }

        void SetFromX(float localX) {
            float w = track.resolvedStyle.width, k = knob.resolvedStyle.width;
            if (float.IsNaN(k)) k = 0f;
            if (w - k <= 0f) return;
            float v = SliderScale.Value((localX - k * 0.5f) / (w - k), min, max, logarithmic);
            if (whole) v = Mathf.Round(v);
            if (Mathf.Approximately(v, value)) return;
            value = v;
            Draw();
            OnChange?.Invoke(v);
        }

        void Down(PointerDownEvent e) {
            // On a phone a screen reader sends a tap in the middle of a control that is activated: here it would be a new value.
            if (ToolkitShell.VoiceOn && Application.isMobilePlatform) return;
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
            Add(Tk.Text(Loc.T(label), "tk-lab"));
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
            Add(Tk.Text(Loc.T(label), "tk-lab"));
            var v = Tk.Pass("Value", "tk-val");
            value = Tk.Text("");
            v.Add(value);
            v.Add(ToolkitIcons.Icon("updown", "tk-s16"));
            Add(v);
            Tk.OnClick(this, open);
        }

        public string Shown { get { return value.text; } }

        public void SetValue(string text) {
            if (value.text != text) value.text = text;
        }
    }
    // A value field: a text field without the default look. Enter or focus out submits; Esc cancels.
    public class TkValueField : TextField {
        public Action<string> Submit;
        string shown = "";

        public TkValueField(string name) {
            this.name = name;
            isDelayed = true;
            selectAllOnFocus = true;
            selectAllOnMouseUp = true;   // a click selects the value: typing replaces it
            AddToClassList("tk-vfield");
            this.RegisterValueChangedCallback(e => Submit?.Invoke(e.newValue));
            RegisterCallback<KeyDownEvent>(e => {
                if (e.keyCode == KeyCode.Escape) { SetValueWithoutNotify(shown); Blur(); e.StopPropagation(); }
            }, TrickleDown.TrickleDown);
        }

        public bool Editing { get { return focusController != null && focusController.focusedElement == this; } }

        public void Show(string text) {
            shown = text;
            if (Editing || value == text) return;
            SetValueWithoutNotify(text);
        }
    }

    // Stepper row: label, the value and minus / plus buttons (44 pt high on touch).
    public class TkStepper : VisualElement {
        readonly Label value;
        readonly VisualElement minus, plus;
        public Action<int> OnStep;

        public TkStepper(string name, string label) {
            this.name = name;
            AddToClassList("tk-row");
            Add(Tk.Text(Loc.T(label), "tk-lab"));
            value = Tk.Text("", "tk-step-val");
            Add(value);
            var box = Tk.Pass("Stepper", "tk-stepper");
            minus = Tk.El(name + " Minus", "tk-step");
            minus.Add(ToolkitIcons.Icon("minus", "tk-s20"));
            minus.tooltip = Loc.T(label) + " −";
            Tk.OnClick(minus, () => { if (minus.ClassListContains("tk-disabled")) return; ShellHaptics.Selection(); OnStep?.Invoke(-1); });
            plus = Tk.El(name + " Plus", "tk-step", "tk-step-plus");
            plus.Add(ToolkitIcons.Icon("plus", "tk-s20"));
            plus.tooltip = Loc.T(label) + " +";
            Tk.OnClick(plus, () => { if (plus.ClassListContains("tk-disabled")) return; ShellHaptics.Selection(); OnStep?.Invoke(1); });
            box.Add(minus);
            box.Add(plus);
            Add(box);
        }

        public string Shown { get { return value.text; } }

        public void SetValue(string text) { if (value.text != text) value.text = text; }

        // The ends of the range: a button that can do nothing is dim.
        public void SetLimits(bool down, bool up) {
            minus.EnableInClassList("tk-disabled", !down);
            plus.EnableInClassList("tk-disabled", !up);
        }
    }

    // Choices as pictures: a horizontal strip of swatches (colour modes) or a grid of three per line (3D types).
    public class TkPictureChoice : VisualElement {
        readonly bool grid;
        readonly VisualElement items;
        readonly List<VisualElement> cells = new List<VisualElement>();
        readonly List<int> cellIndex = new List<int>();   // the choice index of each cell (display order)
        string signature;
        public Action<int> OnPick;
        ScrollView strip;
        int selected = -1;
        bool scrollPending;

        // wrap: swatches in wrapped lines (pointer) instead of one scrolling line (touch).
        public TkPictureChoice(string name, bool grid, bool wrap = false) {
            this.name = name;
            this.grid = grid;
            AddToClassList(grid ? "tk-grid" : "tk-strip-row");
            if (grid) {
                items = this;
                RegisterCallback<GeometryChangedEvent>(_ => SizeCells());
            } else if (wrap) {
                items = Tk.Pass(name + " Wrap", "tk-wrap");
                Add(items);
            } else {
                var sv = new ScrollView(ScrollViewMode.Horizontal) { name = name + " Strip" };
                sv.AddToClassList("tk-strip");
                sv.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
                sv.verticalScrollerVisibility = ScrollerVisibility.Hidden;
                sv.touchScrollBehavior = ScrollView.TouchScrollBehavior.Clamped;
                sv.RegisterCallback<GeometryChangedEvent>(_ => ScrollToSelected());
                strip = sv;
                Add(sv);
                items = sv.contentContainer;
                items.style.flexDirection = FlexDirection.Row;
            }
        }

        // Rebuilds the cells when the choices change. rank: the display rank of a choice (lower first, equal ranks
        // keep the list order); null keeps the list order. OnPick and Select use the choice index. pictures: another
        // number when the picture of a choice changed.
        public void SetChoices(IList<string> choices, Func<int, string, Texture> picture, Func<string, string> shortName, Func<string, int> rank = null, Func<string, string> display = null, int pictures = 0) {
            string sig = choices == null ? "" : pictures + "\n" + string.Join("\n", choices);
            if (sig == signature) return;
            signature = sig;
            items.Clear();
            cells.Clear();
            cellIndex.Clear();
            selected = -1;
            if (choices == null) return;
            var order = new List<int>();
            for (int i = 0; i < choices.Count; i++) order.Add(i);
            if (rank != null) {
                var keys = new long[choices.Count];
                for (int i = 0; i < choices.Count; i++) keys[i] = (long)rank(choices[i]) * 100000L + i;
                order.Sort((a, b) => keys[a].CompareTo(keys[b]));
            }
            foreach (int i in order) {
                int index = i;
                string text = shortName != null ? shortName(choices[i]) : choices[i];
                var cell = Tk.El(name + " " + text, grid ? "tk-type" : "tk-swatch");
                var pic = Tk.Pass("Picture", "tk-pic");
                var tex = picture != null ? picture(i, choices[i]) : null;
                if (tex != null) pic.style.backgroundImage = new StyleBackground(tex as Texture2D);
                else pic.AddToClassList("tk-pic-empty");
                cell.Add(pic);
                var l = Tk.Text(display != null ? display(choices[i]) : Loc.T(text), "tk-pic-label");
                cell.Add(l);
                Tk.OnClick(cell, () => { ShellHaptics.Selection(); OnPick?.Invoke(index); });
                items.Add(cell);
                cells.Add(cell);
                cellIndex.Add(index);
            }
            SizeCells();
        }

        // The choices in display order (tests and checks).
        public IList<int> DisplayOrder { get { return cellIndex; } }

        public void Select(int index) {
            int cell = cellIndex.IndexOf(index);
            for (int i = 0; i < cells.Count; i++) cells[i].EnableInClassList("tk-sel", i == cell);
            if (cell == selected) return;
            selected = cell;
            if (strip == null) return;
            // The strip shows the selected swatch (it may be past the right edge).
            scrollPending = true;
            strip.schedule.Execute(ScrollToSelected);
        }

        void ScrollToSelected() {
            if (!scrollPending || strip == null || selected < 0 || selected >= cells.Count) return;
            float w = strip.resolvedStyle.width;
            if (float.IsNaN(w) || w < 1f || float.IsNaN(cells[selected].layout.width)) return;
            scrollPending = false;
            strip.ScrollTo(cells[selected]);
        }

        void SizeCells() {
            if (!grid) return;
            float w = resolvedStyle.width;
            if (float.IsNaN(w) || w < 10f) return;
            const float gap = 8f;
            float cw = Mathf.Floor((w - 2f * gap) / 3f);
            for (int i = 0; i < cells.Count; i++) {
                var c = cells[i];
                if (!Mathf.Approximately(c.style.width.value.value, cw)) c.style.width = cw;
                c.style.marginRight = i % 3 == 2 ? 0f : gap;
                var pic = c.Q("Picture");
                if (pic != null && !Mathf.Approximately(pic.style.height.value.value, cw)) pic.style.height = cw;
            }
        }
    }

    // Segmented row: the label above a segmented control of the choices.
    public class TkSegmentRow : VisualElement {
        TkSegmented seg;
        string signature;
        public Action<int> OnPick;

        public TkSegmentRow(string name, string label) {
            this.name = name;
            AddToClassList("tk-row");
            AddToClassList("tk-segrow");
            Add(Tk.Text(Loc.T(label), "tk-lab"));
        }

        // display: the shown text of a choice; null uses the choice as the key.
        public void SetChoices(IList<string> choices, Func<string, string> display = null) {
            string sig = choices == null ? "" : string.Join("\n", choices);
            if (sig == signature) return;
            signature = sig;
            if (seg != null) seg.RemoveFromHierarchy();
            if (choices == null) return;
            // The element names have the first word of the choice; the label is the whole text.
            var names = new List<string>();
            foreach (var c in choices) { int sp = c.IndexOf(' '); names.Add(sp > 0 ? c.Substring(0, sp) : c); }
            seg = new TkSegmented(name + " Choices", names, null, name, i => display != null ? display(choices[i]) : Loc.T(choices[i]));
            seg.AddToClassList("tk-seg-grow");
            seg.Changed += i => OnPick?.Invoke(i);
            Add(seg);
        }

        public void Select(int i) { if (seg != null) seg.Select(i, false); }
    }

    // A row that opens another screen: the label and a chevron.
    public class TkNavRow : VisualElement {
        public TkNavRow(string name, string label, Action click) {
            this.name = name;
            AddToClassList("tk-row");
            AddToClassList("tk-nav");
            Add(Tk.Text(Loc.T(label), "tk-lab"));
            Add(ToolkitIcons.Icon("chevr", "tk-s18"));
            Tk.OnClick(this, click);
        }
    }
}
