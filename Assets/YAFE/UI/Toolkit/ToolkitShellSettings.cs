using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using YAFE.Localization;

namespace YAFE.UI.Toolkit {

    // The settings of the app: the language, the text size, and on touch screens the haptic feedback. Phones: the bottom sheet (side
    // panel in landscape), from the more menu. iPad and desktop: a card in the middle of the screen, from the left island.
    // Every setting is saved at once; there is no button to save.
    public partial class ToolkitShell {

        VisualElement settingsCard, settingsButton;
        ScrollView settingsScroll;
        TkSwitchRow settingsHaptics;
        TkStepper settingsTextSize;
        readonly List<VisualElement> languageRows = new List<VisualElement>();

        void BuildSettings() {
            settingsScroll = new ScrollView(ScrollViewMode.Vertical) { name = "Tk Settings Scroll" };
            settingsScroll.AddToClassList("tk-scroll");
            settingsScroll.AddToClassList("tk-help-scroll");
            settingsScroll.verticalScrollerVisibility = ScrollerVisibility.Hidden;
            settingsScroll.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            settingsScroll.touchScrollBehavior = ScrollView.TouchScrollBehavior.Clamped;

            var cap = Tk.Cap("Tk Settings Section Language", "Language");
            cap.style.marginTop = 4f;
            settingsScroll.Add(cap);
            languageRows.Clear();
            // The names of the languages are in their own language, so everybody finds theirs.
            AddLanguage(null, Loc.T("Device language ({0})", Loc.NameOf(Loc.System)));
            foreach (var l in new[] { Language.Catalan, Language.Spanish, Language.English }) AddLanguage(l, Loc.NameOf(l));

            var access = Tk.Cap("Tk Settings Section Accessibility", "Accessibility");
            access.style.marginTop = 16f;
            settingsScroll.Add(access);
            settingsTextSize = new TkStepper("Tk Settings Text Size", "Text size");
            settingsTextSize.OnStep = d => { ShellTextSize.Step(d, FullPt.x, FullPt.y); SyncSettings(); };
            settingsScroll.Add(settingsTextSize);

            settingsHaptics = new TkSwitchRow("Tk Settings Haptics", "Haptic feedback");
            settingsHaptics.AddToClassList("tk-help-switch");
            settingsHaptics.OnChange = SetHaptics;
            settingsScroll.Add(settingsHaptics);

            settingsCard = Tk.El("Tk Settings Card", "tk-helpcard", "tk-setcard");
            var head = Tk.Pass("Head", "tk-helphead");
            head.Add(Tk.Text(Loc.T("Settings"), "tk-ttl"));
            head.Add(Tk.IconButton("Tk Settings Close", "close", "Close (Esc)", ClosePanel));
            settingsCard.Add(head);
            panelLayer.Add(settingsCard);
            Tk.SetShown(settingsCard, false);
        }

        void AddLanguage(Language? choice, string text) {
            var row = Tk.El("Tk Language " + (choice.HasValue ? Loc.Code(choice.Value) : "system"), "tk-radio");
            row.Add(Tk.Pass("Check", "tk-ck"));
            row.Add(Tk.Text(text, "tk-rname"));
            row.userData = choice;
            Tk.OnClick(row, () => {
                if (Loc.Choice != choice) ShellHaptics.Selection();
                Loc.Choice = choice;   // OnLanguageChanged builds the controls again when the language is another one
                SyncSettings();
            });
            settingsScroll.Add(row);
            languageRows.Add(row);
        }

        void SyncSettings() {
            foreach (var row in languageRows) {
                bool on = Loc.Choice == (Language?)row.userData;
                var ck = row.Q("Check");
                if (on && ck.childCount == 0) ck.Add(ToolkitIcons.Icon("check", "tk-s20"));
                if (!on && ck.childCount > 0) ck.Clear();
                row.EnableInClassList("tk-sel", on);
            }
            int size = ShellTextSize.Effective(FullPt.x, FullPt.y), limit = ShellTextSize.Limit(FullPt.x, FullPt.y);
            settingsTextSize.SetValue(size + " %");
            settingsTextSize.SetLimits(size > ShellTextSize.Steps[0], size < limit);
            // Only touch screens can have haptics.
            Tk.SetShown(settingsHaptics, Touch);
            settingsHaptics.Set(ShellHaptics.Enabled);
        }

        // The haptics setting (saved in PlayerPrefs). Turning it on plays one feedback, so the user feels it.
        void SetHaptics(bool on) {
            ShellHaptics.Enabled = on;
            settingsHaptics.Set(on);
            if (on) ShellHaptics.Selection();
        }

        public void ToggleSettings() {
            if (Panel == ShellPanel.Settings) ClosePanel();
            else OpenSettings();
        }

        public void OpenSettings() {
            if (Panel == ShellPanel.Palette && !ClosePaletteEditor(false)) return;   // unsaved changes: the editor warns first
            if (Panel == ShellPanel.Welcome) MarkWelcomeSeen();
            Panel = ShellPanel.Settings;
            toastUntil = 0f;   // a message of the last panel does not cover the title
            SheetDetent = Detent.Medium;
            Immersive = false;
            CloseMenu();
            settingsScroll.scrollOffset = Vector2.zero;
            Debug.Log("[Toolkit] settings open");
        }

        // The sheet is as high as its rows, up to the large detent.
        float SettingsHeight(float large, float sab) {
            float rows = languageRows.Count * 48f + (Touch ? 96f : 48f) + 28f + 36f;
            return Mathf.Min(large, 16f + 52f + rows + 20f + sab);
        }

        // compact: in the sheet body (the sheet head has the title and the close button). Regular: the card.
        void LayoutSettings(bool compact, bool on, float W, float H, float sat, float sab, float sal, float sar) {
            Tk.SetShown(settingsCard, on && !compact);
            if (!on) {
                if (settingsScroll.parent != null) settingsScroll.RemoveFromHierarchy();
                return;
            }
            SyncSettings();
            if (compact) {
                if (settingsScroll.parent != sheetBody) sheetBody.Add(settingsScroll);
                settingsScroll.contentContainer.style.paddingLeft = 16f;
                settingsScroll.contentContainer.style.paddingBottom = sab + 12f;
                return;
            }
            if (settingsScroll.parent != settingsCard) settingsCard.Add(settingsScroll);
            float w = Mathf.Min(420f, W - sal - sar - 48f);
            Tk.Place(settingsCard, sal + (W - sal - sar - w) * 0.5f, sat + 72f, null, null, w, null);
            settingsCard.style.maxHeight = Mathf.Max(200f, H - sat - sab - 144f);
            settingsScroll.contentContainer.style.paddingLeft = 20f;
            settingsScroll.contentContainer.style.paddingRight = 20f;
            settingsScroll.contentContainer.style.paddingBottom = 16f;
        }
    }
}
