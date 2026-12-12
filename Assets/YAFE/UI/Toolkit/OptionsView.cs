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
            public abstract void Sync(bool force);
            public bool Visible { get { return d.visible == null || d.visible(); } }
        }

        sealed class SliderRow : Row {
            public TkSlider slider;
            public override void Sync(bool force) {
                var o = (SliderOption)d;
                if (slider.Dragging) return;
                float min = o.getMin != null ? o.getMin() : o.min, max = o.getMax != null ? o.getMax() : o.max;
                slider.SetRange(min, max, o.wholeNumbers, o.format);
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
            foreach (var d in list) {
                if (d == null) continue;
                if (d is SectionOption so) { section = so.section; continue; }
                if (d is HeaderOption) continue;
                var row = Create(d);
                if (row == null) continue;
                row.section = section;
                rows.Add(row);
                Scroll.Add(row.e);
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

        string Label(OptionDescriptor d) { return OptionSections.DisplayLabel(d.id, d.label); }

        static string ElementName(OptionDescriptor d) {
            return "Tk Row " + (d.id ?? d.label);
        }

        Row Create(OptionDescriptor d) {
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
            Row last = null;
            foreach (var r in rows) {
                bool show = InShown(r.section) && r.Visible;
                Tk.SetShown(r.e, show);
                r.e.RemoveFromClassList("tk-last");
                if (show) last = r;
            }
            if (last != null) last.e.AddToClassList("tk-last");
            Scroll.scrollOffset = Vector2.zero;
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
            if (changed) {
                Row last = null;
                foreach (var r in rows) { r.e.RemoveFromClassList("tk-last"); if (r.e.style.display == DisplayStyle.Flex) last = r; }
                if (last != null) last.e.AddToClassList("tk-last");
            }
        }

        public bool ExportOnly { get { return exportOnly; } }

        // The descriptor of a row by id (the shell uses the 3D camera toggle for its rotate button).
        public OptionDescriptor Find(string id) {
            foreach (var r in rows) if (r.d.id == id) return r.d;
            return null;
        }
    }
}
