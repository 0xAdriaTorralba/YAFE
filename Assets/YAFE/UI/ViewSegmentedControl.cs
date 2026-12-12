using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace YAFE.UI {

    // "Mandelbrot | Julia" segmented control for the 2D pages in Portrait mode.
    // The choice is stored in PlayerPrefs per page (ViewSwitch.PrefKey).
    // Track: Surface. Selected segment: AccentStrong (a Primary button); the other one is a Quiet button.
    public class ViewSegmentedControl : MonoBehaviour {

        public ViewChoice Choice { get; private set; }
        public event Action<ViewChoice> Changed;

        private string prefKey;
        private UIStyle style;
        private RectTransform rt;
        private Image[] backgrounds = new Image[2];
        private TextMeshProUGUI[] labels = new TextMeshProUGUI[2];
        private YafeButton[] buttons = new YafeButton[2];
        private float fontSize = 16f;
        private float pulseUntil = -1f;
        const float PulseTime = 0.9f;
        public const float Inset = 3f;

        public static ViewSegmentedControl Create(Transform parent, UIStyle style, bool cpu) {
            var rt = UIFactory.CreateRect("YAFE View Switch", parent);
            var c = rt.gameObject.AddComponent<ViewSegmentedControl>();
            c.rt = rt;
            c.style = style;
            c.prefKey = ViewSwitch.PrefKey(cpu);
            c.Choice = ViewSwitch.FromPref(PlayerPrefs.GetInt(c.prefKey, 0));
            UIFactory.AddImage(rt, UIStyle.Surface, style != null ? style.uiSprite : null, false);
            string[] names = { "Mandelbrot", "Julia" };
            for (int i = 0; i < 2; i++) {
                int index = i;
                var seg = UIFactory.CreateRect(names[i] + " Segment", rt);
                var bg = UIFactory.AddImage(seg, UIStyle.Clear, style != null ? style.uiSprite : null, true);
                var button = seg.gameObject.AddComponent<YafeButton>();
                var label = UIFactory.CreateText("Label", seg, names[i], style, 16f, UIStyle.TextPrimary, TextAlignmentOptions.Center);
                UIFactory.Stretch(label.rectTransform);
                label.textWrappingMode = TextWrappingModes.NoWrap;
                button.Setup(bg, label, YafeButton.Kind.Quiet, style);
                button.onClick.AddListener(() => c.Select((ViewChoice)index, true));
                Tooltip.Attach(seg.gameObject, "Show the " + names[i] + " view");
                c.backgrounds[i] = bg;
                c.labels[i] = label;
                c.buttons[i] = button;
            }
            c.Refresh();
            return c;
        }

        public void Select(ViewChoice choice, bool save) {
            bool changed = choice != Choice;
            Choice = choice;
            if (save) {
                PlayerPrefs.SetInt(prefKey, ViewSwitch.ToPref(choice));
                PlayerPrefs.Save();
            }
            Refresh();
            if (changed) Changed?.Invoke(choice);
        }

        // Briefly highlights the Julia segment (a new seed was picked while the Mandelbrot view is shown).
        public void PulseJulia() {
            pulseUntil = Time.unscaledTime + PulseTime;
        }

        public void Layout(Rect r, float font) {
            UIFactory.Place(rt, r);
            for (int i = 0; i < 2; i++) {
                Rect s = ViewSwitch.Segment(new Rect(0f, 0f, r.width, r.height), i, 2);
                var seg = (RectTransform)backgrounds[i].transform;
                // Inset so the selected segment reads as a pill inside the track.
                UIFactory.Place(seg, new Rect(s.xMin + Inset, s.yMin + Inset, s.width - 2f * Inset, s.height - 2f * Inset));
            }
            fontSize = font;
            Refresh();
        }

        void Update() {
            if (pulseUntil > 0f) {
                Refresh();
                if (Time.unscaledTime > pulseUntil) {
                    pulseUntil = -1f;
                    Refresh();
                }
            }
        }

        void Refresh() {
            for (int i = 0; i < 2; i++) {
                bool selected = (int)Choice == i;
                UIStyle.Type(labels[i], style, fontSize, labels[i].color, selected);
                buttons[i].kind = selected ? YafeButton.Kind.Primary : YafeButton.Kind.Quiet;
                buttons[i].Repaint();
                if (i == (int)ViewChoice.Julia && !selected && pulseUntil > 0f) {
                    // A new Julia constant while the Mandelbrot view is shown: the Julia segment glows once.
                    float t = Mathf.Clamp01((pulseUntil - Time.unscaledTime) / PulseTime);
                    backgrounds[i].color = Color.Lerp(UIStyle.Clear, UIStyle.AccentStrong, Mathf.Sin(t * Mathf.PI));
                }
            }
        }
    }
}
