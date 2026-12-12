using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace YAFE.UI.Toolkit {

    // The options of a page as UI Toolkit rows, generated from the OptionsPanelRegistry descriptors
    // (OptionsPanelBindings.Build): the data and the bindings to the original controls are reused, only the renderer is
    // new. The rows are grouped by OptionSections; the shell shows one group set at a time (a tab of the sheet or the
    // inspector, or the export sheet).
    public class OptionsView {

        // Tabs of the options panel. View, Colour, Compute (the 3D page names them Shape, Light, Quality). Share and
        // More go with Compute; Export has its own sheet.
        public static readonly OptionSection[] Tabs = { OptionSection.View, OptionSection.Colour, OptionSection.Compute };

        public static string TabTitle(OptionSection s, YafePage page) {
            bool d3 = page == YafePage.Gpu3D;
            switch (s) {
                case OptionSection.View: return d3 ? "Shape" : "View";
                case OptionSection.Colour: return d3 ? "Light" : "Colour";
                case OptionSection.Compute: return d3 ? "Quality" : "Compute";
                default: return OptionSections.Title(s);
            }
        }

        public static OptionSection TabOf(OptionSection s) {
            switch (s) {
                case OptionSection.Share:
                case OptionSection.More: return OptionSection.Compute;
                default: return s;
            }
        }

        abstract class Row {
            public OptionDescriptor d;
            public VisualElement e;
            public OptionSection section;
            public Label subhead;          // shown over the first shown row of its group
            public int order;
            public string Group { get { return d.hints != null ? d.hints.group : null; } }
            public abstract void Sync(bool force);
            public bool Visible { get { return d.visible == null || d.visible(); } }
            // The number format: the hint's, else the descriptor's.
            public string Format(SliderOption o) { return d.hints != null && !string.IsNullOrEmpty(d.hints.format) ? d.hints.format : o.format; }
        }

        sealed class StepperRow : Row {
            public TkStepper stepper;
            public override void Sync(bool force) {
                var o = (SliderOption)d;
                if (o.get != null) stepper.SetValue(Tk.Num(o.get(), Format(o)));
            }
        }

        sealed class PictureRow : Row {
            public TkPictureChoice choice;
            public override void Sync(bool force) {
                var o = (DropdownOption)d;
                choice.SetChoices(o.options != null ? o.options() : null, d.hints.thumbnail, d.hints.shortName, d.hints.rank);
                choice.Select(o.get != null ? o.get() : -1);
            }
        }

        sealed class SegmentRow : Row {
            public TkSegmentRow seg;
            public override void Sync(bool force) {
                var o = (DropdownOption)d;
                seg.SetChoices(o.options != null ? o.options() : null);
                seg.Select(o.get != null ? o.get() : -1);
            }
        }

        sealed class PlayPauseRow : Row {
            public TkSlider slider;
            public VisualElement icon;
            public float resume;
            public override void Sync(bool force) {
                var o = (SliderOption)d;
                if (!slider.Dragging) {
                    float min = o.getMin != null ? o.getMin() : o.min, max = o.getMax != null ? o.getMax() : o.max;
                    slider.SetRange(min, max, o.wholeNumbers, Format(o));
                    if (o.get != null) slider.SetValue(o.get());
                }
                ToolkitIcons.SetIcon(icon, slider.Value > 0f ? "pause" : "play");
            }
        }

        sealed class SliderRow : Row {
            public TkSlider slider;
            public override void Sync(bool force) {
                var o = (SliderOption)d;
                if (slider.Dragging) return;
                float min = o.getMin != null ? o.getMin() : o.min, max = o.getMax != null ? o.getMax() : o.max;
                slider.SetRange(min, max, o.wholeNumbers, Format(o));
                if (o.get != null) slider.SetValue(o.get());
            }
        }

        sealed class ToggleRow : Row {
            public TkSwitchRow row;
            public override void Sync(bool force) {
                var o = (ToggleOption)d;
                if (o.get != null) row.Set(o.get());
                row.EnableInClassList("tk-disabled", o.interactable != null && !o.interactable());
            }
        }

        sealed class MenuRow : Row {
            public TkMenuRow row;
            public override void Sync(bool force) {
                var o = (DropdownOption)d;
                var list = o.options != null ? o.options() : null;
                int i = o.get != null ? o.get() : -1;
                row.SetValue(list != null && i >= 0 && i < list.Count ? list[i] : "");
            }
        }

        sealed class ButtonRow : Row {
            public override void Sync(bool force) { }
        }

        readonly List<Row> rows = new List<Row>();
        readonly Func<VisualElement, IList<string>, int, Action<int>, bool> openMenu;
        public ScrollView Scroll { get; private set; }
        public YafePage Page { get; private set; }
        public int RowCount { get { return rows.Count; } }
        public bool Built { get; private set; }
        // Touch or pointer layout of the rows that differ (swatch strip or wrapped swatches). Set before Build.
        public bool Touch { get; set; } = true;
        OptionSection[] shown = { OptionSection.View };
        bool exportOnly;

        // openMenu(anchor, choices, selected, onPick) shows the shell menu.
        public OptionsView(Func<VisualElement, IList<string>, int, Action<int>, bool> openMenu) {
            this.openMenu = openMenu;
            Scroll = new ScrollView(ScrollViewMode.Vertical) { name = "Tk Options Scroll" };
            Scroll.AddToClassList("tk-scroll");
            Scroll.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            Scroll.verticalScrollerVisibility = ScrollerVisibility.Hidden;
            Scroll.touchScrollBehavior = ScrollView.TouchScrollBehavior.Clamped;
        }

        public bool Has(OptionSection s) {
            foreach (var r in rows) if (r.section == s) return true;
            return false;
        }

        public void Build(YafePage page, List<OptionDescriptor> list) {
            Scroll.Clear();
            rows.Clear();
            Page = page;
            OptionSection section = OptionSection.View;
            int index = 0;
            foreach (var d in list) {
                if (d == null) continue;
                if (d is SectionOption so) { section = so.section; continue; }
                if (d is HeaderOption) continue;
                var row = Create(d);
                if (row == null) continue;
                var h = d.hints;
                row.section = h != null && h.tab.HasValue ? h.tab.Value : section;
                row.order = h != null && h.order != 0 ? h.order : 1000 + index;
                index++;
                if (h != null && !string.IsNullOrEmpty(h.group)) {
                    row.subhead = Tk.Cap("Tk Subhead " + h.group, h.group);
                    if (h.inset) row.subhead.AddToClassList("tk-inset");
                }
                if (h != null && h.inset) row.e.AddToClassList("tk-inset");
                rows.Add(row);
            }
            // The hinted order (mockup layout); a stable sort keeps the rest as built.
            var sorted = new List<Row>(rows);
            for (int i = 0; i < sorted.Count; i++) sorted[i].order = sorted[i].order * 4096 + i;
            sorted.Sort((x, y) => x.order.CompareTo(y.order));
            rows.Clear();
            rows.AddRange(sorted);
            foreach (var r in rows) {
                if (r.subhead != null) Scroll.Add(r.subhead);
                Scroll.Add(r.e);
            }
            Built = true;
            Apply();
            Sync(true);
        }

        public void Clear() {
            Scroll.Clear();
            rows.Clear();
            Built = false;
        }

        string Label(OptionDescriptor d) {
            if (d.hints != null && !string.IsNullOrEmpty(d.hints.label)) return d.hints.label;
            return OptionSections.DisplayLabel(d.id, d.label);
        }

        static string ElementName(OptionDescriptor d) {
            return "Tk Row " + (d.id ?? d.label);
        }

        Row Create(OptionDescriptor d) {
            var style = d.hints != null ? d.hints.style : OptionStyle.Default;
            if (d is SliderOption st && style == OptionStyle.Stepper) {
                var stepper = new TkStepper(ElementName(d), Label(d));
                float step = d.hints.step > 0f ? d.hints.step : 1f;
                stepper.OnStep = dir => {
                    if (st.get == null || st.set == null) return;
                    float min = st.getMin != null ? st.getMin() : st.min, max = st.getMax != null ? st.getMax() : st.max;
                    float v = Mathf.Clamp(st.get() + dir * step, Mathf.Min(min, max), Mathf.Max(min, max));
                    st.set(v);
                    st.commit?.Invoke();
                    Sync(true);
                };
                return new StepperRow { d = d, e = stepper, stepper = stepper };
            }
            if (d is SliderOption sp && style == OptionStyle.PlayPause) {
                var icon = ToolkitIcons.Icon("pause", "tk-s20");
                var button = Tk.El(ElementName(d) + " Play", "tk-ib", "tk-play");
                button.Add(icon);
                var slider = new TkSlider(ElementName(d), Label(d), button);
                var row = new PlayPauseRow { d = d, e = slider, slider = slider, icon = icon, resume = 0f };
                Tk.OnClick(button, () => {
                    if (slider.Value > 0f) { row.resume = slider.Value; slider.Set(0f); }
                    else slider.Set(row.resume > 0f ? row.resume : Mathf.Min(0.12f, slider.Max));
                    row.Sync(true);
                });
                slider.OnChange = v => sp.set?.Invoke(v);
                slider.OnCommit = () => sp.commit?.Invoke();
                return row;
            }
            if (d is DropdownOption dp && (style == OptionStyle.Swatches || style == OptionStyle.Grid)) {
                var choice = new TkPictureChoice(ElementName(d), style == OptionStyle.Grid, !Touch);
                choice.OnPick = i => { dp.set?.Invoke(i); Sync(true); };
                var h = d.hints;
                if (!string.IsNullOrEmpty(h.note) && (Touch || !h.noteTouchOnly)) choice.Add(Tk.Text(h.note, "tk-note"));
                return new PictureRow { d = d, e = choice, choice = choice };
            }
            if (d is DropdownOption dg && style == OptionStyle.Segmented) {
                var seg = new TkSegmentRow(ElementName(d), Label(d));
                seg.OnPick = i => { dg.set?.Invoke(i); Sync(true); };
                return new SegmentRow { d = d, e = seg, seg = seg };
            }
            if (d is ButtonOption bn && style == OptionStyle.Nav) {
                var nav = new TkNavRow(ElementName(d), Label(d), () => bn.click?.Invoke());
                return new ButtonRow { d = d, e = nav };
            }
            if (d is SliderOption s) {
                var slider = new TkSlider(ElementName(d), Label(d));
                slider.OnChange = v => s.set?.Invoke(v);
                slider.OnCommit = () => s.commit?.Invoke();
                return new SliderRow { d = d, e = slider, slider = slider };
            }
            if (d is ToggleOption t) {
                var row = new TkSwitchRow(ElementName(d), Label(d));
                row.OnChange = v => t.set?.Invoke(v);
                return new ToggleRow { d = d, e = row, row = row };
            }
            if (d is DropdownOption dd) {
                TkMenuRow row = null;
                row = new TkMenuRow(ElementName(d), Label(d), () => {
                    var choices = dd.options != null ? dd.options() : null;
                    if (choices == null || choices.Count == 0) return;
                    openMenu(row, choices, dd.get != null ? dd.get() : -1, i => { dd.set?.Invoke(i); Sync(true); });
                });
                return new MenuRow { d = d, e = row, row = row };
            }
            if (d is ButtonOption b) {
                var wrap = Tk.El(ElementName(d), "tk-row");
                wrap.style.paddingTop = 8;
                wrap.style.paddingBottom = 8;
                var btn = Tk.Button(ElementName(d) + " Button", Label(d), () => b.click?.Invoke(), false, b.pointerDown);
                btn.style.flexGrow = 1;
                wrap.pickingMode = PickingMode.Ignore;
                wrap.RemoveFromClassList(Tk.Hit);
                wrap.Add(btn);
                return new ButtonRow { d = d, e = wrap };
            }
            return null;
        }

        // Shows the rows of one tab (View, Colour or Compute with Share and More), or the export rows only.
        public void ShowTab(OptionSection tab) {
            exportOnly = false;
            shown = tab == OptionSection.Compute
                ? new[] { OptionSection.Compute, OptionSection.Share, OptionSection.More }
                : new[] { tab };
            Apply();
        }

        public void ShowExport() {
            exportOnly = true;
            shown = new[] { OptionSection.Export };
            Apply();
        }

        bool InShown(OptionSection s) {
            return Array.IndexOf(shown, s) >= 0;
        }

        void Apply() {
            foreach (var r in rows) Tk.SetShown(r.e, InShown(r.section) && r.Visible);
            Decorate();
            Scroll.scrollOffset = Vector2.zero;
        }

        // Subheads over the first shown row of each group; the last shown row has no separator; a row before a
        // subhead has none either.
        void Decorate() {
            Row last = null;
            string group = null;
            foreach (var r in rows) {
                bool show = r.e.style.display == DisplayStyle.Flex;
                r.e.RemoveFromClassList("tk-last");
                if (!show) { if (r.subhead != null) Tk.SetShown(r.subhead, false); continue; }
                string g = r.Group;
                bool head = r.subhead != null && g != group;
                Tk.SetShown(r.subhead ?? r.e, head || r.subhead == null);
                if (r.subhead == null) Tk.SetShown(r.e, true);
                if (head && last != null) last.e.AddToClassList("tk-last");
                group = g;
                last = r;
            }
            if (last != null) last.e.AddToClassList("tk-last");
        }

        public void Sync(bool force) {
            bool changed = false;
            foreach (var r in rows) {
                bool show = InShown(r.section) && r.Visible;
                if ((r.e.style.display == DisplayStyle.Flex) != show) { Tk.SetShown(r.e, show); changed = true; }
                if (show) {
                    try { r.Sync(force); } catch (Exception ex) { Debug.LogWarning("[Toolkit] row " + r.d.id + ": " + ex.Message); }
                }
            }
            if (changed) Decorate();
        }

        public bool ExportOnly { get { return exportOnly; } }

        // The descriptor of a row by id (the shell uses the 3D camera toggle for its rotate button).
        public OptionDescriptor Find(string id) {
            foreach (var r in rows) if (r.d.id == id) return r.d;
            return null;
        }
    }
}
