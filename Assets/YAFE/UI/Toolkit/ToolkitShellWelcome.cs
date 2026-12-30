using UnityEngine;
using UnityEngine.UIElements;
using YAFE.Localization;

namespace YAFE.UI.Toolkit {

    // The welcome sheet (decision 4 of G1, mockup state i): on the first open the app shows the 2D GPU page on the
    // Seahorse view and a short welcome: how to move, zoom and pick the Julia seed, with "Open the gallery" and
    // "Start exploring". Compact screens show it in the bottom sheet, regular screens in a popover at the bottom left.
    // It shows once: closing it (either button, the close of the sheet, a tap on the fractal) saves WelcomeKey.
    // A visit through a shared link opens that link and does not show the welcome.
    public partial class ToolkitShell {

        public const string WelcomeKey = "yafe.welcome.seen";
        // The Seahorse view of the welcome (the mockup's first-run view, gpu-seahorse-ultra).
        public const string SeahorseLink = "v=1&t=gpu2d&w=m&mx=-0.743644&my=0.131826&mz=0.0035&cr=-0.8&ci=0.156&jx=0&jy=0&jz=1.6&it=800&cm=Smooth%20Ultra%20(gradient)";

        VisualElement welcome, welcomePopover;
        Label welcomeLine1, welcomeLine2, welcomeLine3;
        VisualElement welcomeIcon1, welcomeIcon2, welcomeIcon3;
        bool welcomeTouch = true;

        public static bool WelcomeSeen { get { return PlayerPrefs.GetInt(WelcomeKey, 0) == 1; } }

        void BuildWelcome() {
            welcome = Tk.Pass("Tk Welcome", "tk-welcome");
            welcome.Add(Tk.Text(Loc.T("Welcome to YAFE"), "tk-wtitle"));
            welcome.Add(Tk.Text(Loc.T("Explore the Mandelbrot set, its Julia sets and 3D fractals."), "tk-wsub"));
            welcome.Add(WelcomeItem(out welcomeIcon1, out welcomeLine1));
            welcome.Add(WelcomeItem(out welcomeIcon2, out welcomeLine2));
            welcome.Add(WelcomeItem(out welcomeIcon3, out welcomeLine3));
            var buttons = Tk.Pass("Buttons", "tk-wbuttons");
            var gallery = Tk.Button("Tk Welcome Gallery", "Open the gallery", () => CloseWelcome(true));
            gallery.style.flexGrow = 1;
            gallery.style.flexBasis = 0;
            var start = Tk.Button("Tk Welcome Start", "Start exploring", () => CloseWelcome(false), true);
            start.style.flexGrow = 1;
            start.style.flexBasis = 0;
            start.style.marginLeft = 8;
            buttons.Add(gallery);
            buttons.Add(start);
            welcome.Add(buttons);
            welcomePopover = Tk.El("Tk Welcome Popover", "tk-menu", "tk-wpop");
            panelLayer.Add(welcomePopover);
            Tk.SetShown(welcomePopover, false);
            SetWelcomeText(true);
        }

        static VisualElement WelcomeItem(out VisualElement icon, out Label line) {
            var row = Tk.Pass("Item", "tk-witem");
            icon = ToolkitIcons.Icon("move");
            row.Add(icon);
            line = Tk.Text("", "tk-wline");
            row.Add(line);
            return row;
        }

        // Touch and pointer give different hints (mockups: onboardBody).
        void SetWelcomeText(bool touch) {
            welcomeTouch = touch;
            if (touch) {
                ToolkitIcons.SetIcon(welcomeIcon1, "move"); welcomeLine1.text = Loc.T("Drag to move. Pinch to zoom.");
                ToolkitIcons.SetIcon(welcomeIcon2, "hold"); welcomeLine2.text = Loc.T("Hold on the Mandelbrot set to pick the Julia seed.");
                ToolkitIcons.SetIcon(welcomeIcon3, "tap"); welcomeLine3.text = Loc.T("Tap the fractal to hide or show the controls.");
            } else {
                ToolkitIcons.SetIcon(welcomeIcon1, "move"); welcomeLine1.text = Loc.T("Drag to move. Scroll to zoom.");
                ToolkitIcons.SetIcon(welcomeIcon2, "tap"); welcomeLine2.text = Loc.T("Click the Mandelbrot set to pick the Julia seed.");
                ToolkitIcons.SetIcon(welcomeIcon3, "fullscreen"); welcomeLine3.text = Loc.T("Press F to hide the controls. Press H for all keys.");
            }
        }

        // First open: the 2D GPU page on the Seahorse view, with the welcome.
        bool StartWithWelcome() {
            if (WelcomeSeen || ViewLinkController.StartupLink != null) return false;
            var links = ViewLinkController.Instance;
            if (links == null || !ViewLink.TryDecode(SeahorseLink, out var link)) return false;
            links.ApplyLink(link, Loc.T("Seahorse Valley"));
            OpenWelcome();
            return true;
        }

        public void OpenWelcome() {
            Panel = ShellPanel.Welcome;
            Immersive = false;
            CloseMenu();
            Debug.Log("[Toolkit] welcome open");
        }

        void CloseWelcome(bool gallery) {
            if (Panel == ShellPanel.Welcome) ClosePanel();
            else MarkWelcomeSeen();
            if (gallery) OpenGallery();
        }

        static void MarkWelcomeSeen() {
            PlayerPrefs.SetInt(WelcomeKey, 1);
            PlayerPrefs.Save();
            Debug.Log("[Toolkit] welcome seen");
        }

        // Height of the welcome sheet (mockup: max(medium, 380 + bottom inset)).
        float WelcomeHeight(float H, float sab) {
            return Mathf.Max(ShellLayout.MediumHeight(H), 380f + sab);
        }

        // Compact: the welcome fills the sheet body. Regular: the popover at the bottom left.
        void LayoutWelcome(bool compact, float H, float sab, float sat = 0f, float sar = 0f, bool land = false) {
            bool on = Panel == ShellPanel.Welcome;
            if (on && welcomeTouch != Touch) SetWelcomeText(Touch);
            if (!on) {
                if (welcome.parent != null) welcome.RemoveFromHierarchy();
                Tk.SetShown(welcomePopover, false);
                return;
            }
            if (compact) {
                Tk.SetShown(welcomePopover, false);
                if (welcome.parent != sheetBody) sheetBody.Add(welcome);
                welcome.style.paddingBottom = sab + 12f;
                // Landscape: a side panel without the head row; keep clear of the top and right insets.
                welcome.style.paddingTop = land ? sat + 20f : 4f;
                welcome.style.paddingRight = 16f + (land ? sar : 0f);
            } else {
                if (welcome.parent != welcomePopover) welcomePopover.Add(welcome);
                welcome.style.paddingBottom = 0f;
                welcome.style.paddingTop = 0f;
                welcome.style.paddingRight = 0f;
                Tk.SetShown(welcomePopover, true);
                Tk.Place(welcomePopover, SafePt.xMin + 12f, null, null, sab + 12f, Touch ? 420f : 380f, null);
            }
        }
    }
}
