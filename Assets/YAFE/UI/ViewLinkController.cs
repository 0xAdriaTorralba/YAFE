using System;
using System.Collections;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace YAFE.UI {

    // Shared-view links (#v=1&t=...; format in ViewLink).
    //  - At start, a valid link in the URL hash selects its tab and restores its options and views. It wins over the
    //    saved tab and options of RememberSettings.
    //  - While the user explores, the hash follows the visible view (history.replaceState, at most twice a second),
    //    so the address bar always holds a link to the current view.
    //  - A link pasted into the address bar of the open page is applied at once (hashchange).
    //  - "Copy link to this view" in the options panel shares or copies the link.
    // The options are set through the original page controls (dropdowns and sliders), the same way the options panel
    // sets them, so the page listeners, the panel and RememberSettings stay in step.
    public class ViewLinkController : MonoBehaviour {

        public const string ObjectName = "YAFE View Link";
        const float TrackInterval = 0.5f;
        const float PageTimeout = 15f;

        public static ViewLinkController Instance { get; private set; }

        // The link the page opened with, or null. RememberSettings keeps the tab and options of this page.
        public static ViewLinkState StartupLink { get; private set; }

        public bool Applying { get; private set; }
        public string LastHash { get; private set; } = "";
        // Increases after every applied link (tests wait for it).
        public int AppliedCount { get; private set; }

        float nextTrack;
        string openedMessage;
        static bool rowsRegistered;

        // ---- creation ----

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Hook() {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        static void OnSceneLoaded(Scene scene, LoadSceneMode mode) {
            if (Instance != null) return;
            if (FindFirstObjectByType<TabGroupMain>(FindObjectsInactive.Include) == null) return; // only the app scene
            RegisterRows();
            new GameObject(ObjectName).AddComponent<ViewLinkController>();
        }

        // After the BeforeSceneLoad registrations, so the Share rows come last in each panel.
        static void RegisterRows() {
            if (rowsRegistered) return;
            rowsRegistered = true;
            foreach (var page in new[] { YafePage.Cpu2D, YafePage.Gpu2D, YafePage.Gpu3D }) {
                OptionsPanelRegistry.Register(page, root => Options.Header("Share"));
                OptionsPanelRegistry.Register(page, root => Options.Button("share:view", "Copy link to this view",
                    () => { if (Instance != null) Instance.FinishShare(); },
                    () => { if (Instance != null) Instance.BeginShare(); }));
            }
        }

        void Awake() {
            Instance = this;
            StartupLink = null;
            if (ViewLink.TryDecode(ViewLinkBridge.TakeStartupHash(), out var link)) {
                StartupLink = link;
                Applying = true; // no hash tracking until the link is applied
            }
            ViewLinkBridge.ListenHashChange(ObjectName, nameof(OnHashChanged));
        }

        void Start() {
            if (StartupLink != null) StartCoroutine(Apply(StartupLink));
        }

        void OnDestroy() {
            if (Instance == this) Instance = null;
        }

        public static bool OverridesSavedOptions(YafePage page) {
            return StartupLink != null && StartupLink.page == (int)page;
        }

        // ---- applying a link ----

        // Called by the browser when the hash changes outside the app (a pasted or edited link).
        public void OnHashChanged(string hash) {
            if (hash == LastHash) return;
            if (ViewLink.TryDecode(hash, out var link)) ApplyLink(link);
        }

        public void ApplyLink(ViewLinkState link) {
            ApplyLink(link, null);
        }

        // The same, with the text of the log line when the view is open (bookmarks and gallery places).
        // A null message gives the text of a shared link.
        public void ApplyLink(ViewLinkState link, string openedMessage) {
            if (link == null) return;
            StopAllCoroutines();
            this.openedMessage = openedMessage;
            StartCoroutine(Apply(link));
        }

        public IEnumerator Apply(ViewLinkState link) {
            Applying = true;
            var page = (YafePage)link.page;
            // TabGroupMain shows the welcome page in its Start; select the tab after that.
            yield return null;
            yield return null;
            yield return null;
            SelectTab(link.page);

            float start = Time.unscaledTime;
            var layout = ResponsiveLayout.Instance;
            while (layout == null || !layout.IsPageReady(page)) {
                if (Time.unscaledTime - start > PageTimeout) {
                    Debug.LogWarning("[ViewLink] page " + page + " did not get ready; link not applied");
                    Applying = false;
                    yield break;
                }
                yield return null;
                layout = ResponsiveLayout.Instance;
            }
            // InterfaceController.OnEnable redraws both CPU views 0.1 s after the page opens.
            yield return new WaitForSecondsRealtime(0.3f);

            var root = layout.GetPage(page);
            if (page == YafePage.Gpu3D) {
                // The 3D page has two cameras; Fractal3D.Start of the one that renders resets the pose and turns
                // automatic rotation on, so wait until that camera is active and started.
                while (!IsActive3DCamera(root)) {
                    if (Time.unscaledTime - start > PageTimeout) break;
                    yield return null;
                }
                yield return null;
                yield return null;
            }
            bool ok = true;
            // A custom palette of the link: the palette is added to the palettes of this device, so the colormap
            // list has it. Without a usable palette the colormap of the page does not change (see PaletteRuntime).
            string paletteNote = null;
            try {
                paletteNote = PaletteRuntime.PrepareLink(link);
            } catch (Exception e) { ok = false; Debug.LogWarning("[ViewLink] palette: " + e); }
            try {
                ApplyDropdowns(link, root);
            } catch (Exception e) { ok = false; Debug.LogWarning("[ViewLink] options: " + e); }
            yield return null; // the GPU family changes the degree range
            try {
                ApplySliders(link, root);
            } catch (Exception e) { ok = false; Debug.LogWarning("[ViewLink] sliders: " + e); }
            yield return null;
            try {
                if (page == YafePage.Cpu2D) ApplyCpuViews(link);
                else if (page == YafePage.Gpu2D) ApplyGpuViews(link);
                else ApplyCamera(link, root);
                if (link.Is2D) {
                    var segmented = layout.ViewSwitchFor(page);
                    if (segmented != null) segmented.Select(link.juliaView ? ViewChoice.Julia : ViewChoice.Mandelbrot, false);
                    var shell = YAFE.UI.Toolkit.ToolkitShell.Instance;
                    if (shell != null) shell.ApplyLinkView(link.juliaView);
                }
            } catch (Exception e) { ok = false; Debug.LogWarning("[ViewLink] views: " + e); }

            yield return null;
            LastHash = ViewLink.Encode(Read()) ?? "";
            ViewLinkBridge.ReplaceHash(LastHash);
            Applying = false;
            AppliedCount++;
            Debug.Log("[ViewLink] applied link for " + page + (ok ? "" : " (with errors)") + ": " + LastHash);
            string opened = openedMessage ?? "Opened the shared view.";
            openedMessage = null;
            string message = ok ? opened : opened.TrimEnd('.') + " (some values were not applied).";
            if (!string.IsNullOrEmpty(paletteNote)) message += " " + paletteNote;
            Log(message, ok ? "#75FF00" : "#FFA600");
        }

        static void SelectTab(int tab) {
            var group = FindFirstObjectByType<TabGroupMain>();
            if (group == null || group.tabButtons == null) return;
            var buttons = group.tabButtons.OrderBy(b => b.transform.GetSiblingIndex()).ToList();
            if (tab >= 1 && tab - 1 < buttons.Count && group.selectedTab != buttons[tab - 1]) group.OnTabSelected(buttons[tab - 1]);
        }

        static void ApplyDropdowns(ViewLinkState s, Transform root) {
            if (s.Is2D) {
                SetDropdown(root, "Family Dropdown", s.family);
                SetDropdown(root, "Rendering Algorithm Dropdown", s.algorithm);
                SetDropdown(root, "Colormap Dropdown", s.colormap);
            } else {
                SetDropdown(root, "Type Dropdown", s.type3D);
            }
        }

        static void ApplySliders(ViewLinkState s, Transform root) {
            Slider changed = null;
            if (s.Is2D) {
                changed = SetSlider(root, "Max Iterations Slider", s.iterations) ?? changed;
                changed = SetSlider(root, "Threshold Slider", s.threshold) ?? changed;
                changed = SetSlider(root, "Degree Slider", s.degree) ?? changed;
            } else {
                changed = SetSlider(root, "Max Iters Slider", s.iterations) ?? changed;
                changed = SetSlider(root, "Degree Slider", s.degree) ?? changed;
            }
            // The CPU page redraws when a slider is released (EventTrigger on the original slider).
            var trigger = changed != null ? changed.GetComponent<EventTrigger>() : null;
            if (trigger != null && EventSystem.current != null) trigger.OnPointerUp(new PointerEventData(EventSystem.current));
        }

        static void SetDropdown(Transform root, string name, string text) {
            if (string.IsNullOrEmpty(text)) return;
            var d = Find<TMP_Dropdown>(root, name);
            if (d == null) return;
            int index = d.options.FindIndex(o => o.text == text);
            if (index < 0) {
                Debug.LogWarning("[ViewLink] " + name + " has no option '" + text + "'");
                return;
            }
            if (index != d.value) d.value = index; // runs the page listener
        }

        // Returns the slider when its value changed.
        static Slider SetSlider(Transform root, string name, int? value) {
            if (!value.HasValue) return null;
            var s = Find<Slider>(root, name);
            if (s == null) return null;
            float v = Mathf.Clamp(value.Value, s.minValue, s.maxValue);
            if (Mathf.Approximately(v, s.value)) return null;
            s.value = v; // runs the page listener
            return s;
        }

        static void ApplyCpuViews(ViewLinkState s) {
            var controller = FindFirstObjectByType<InterfaceController>(FindObjectsInactive.Include);
            var m = FindFirstObjectByType<MandelbrotCPU>(FindObjectsInactive.Include);
            var j = FindFirstObjectByType<JuliaCPU>(FindObjectsInactive.Include);
            if (controller == null || m == null || j == null) return;
            if (s.cr.HasValue && s.ci.HasValue) controller.SelectJuliaSeed(s.cr.Value, s.ci.Value); // resets the Julia view
            if (s.mx.HasValue || s.my.HasValue || s.mz.HasValue) {
                double z = s.mz ?? m.rp.xmax;
                controller.SetViewWindow(m, s.mx ?? m.rp.panX, s.my ?? m.rp.panY, z, z);
            }
            if (s.jx.HasValue || s.jy.HasValue || s.jz.HasValue) {
                double z = s.jz ?? j.rp.xmax;
                controller.SetViewWindow(j, s.jx ?? j.rp.panX, s.jy ?? j.rp.panY, z, z);
            }
        }

        static void ApplyGpuViews(ViewLinkState s) {
            var controller = FindFirstObjectByType<InterfaceControllerGPU>(FindObjectsInactive.Include);
            var m = FindFirstObjectByType<MandelbrotGPU>(FindObjectsInactive.Include);
            var j = FindFirstObjectByType<JuliaGPU>(FindObjectsInactive.Include);
            if (controller == null || m == null || j == null) return;
            var camM = m.GetComponent<CameraMovementController>();
            var camJ = j.GetComponent<CameraMovementController>();
            if (s.cr.HasValue && s.ci.HasValue) controller.SelectJuliaSeed(s.cr.Value, s.ci.Value); // resets the Julia view
            SetGpuWindow(camM, s.mx, s.my, s.mz);
            SetGpuWindow(camJ, s.jx, s.jy, s.jz);
        }

        // The GPU shader subtracts the camera position: the view centre is -position.
        static void SetGpuWindow(CameraMovementController cam, double? x, double? y, double? z) {
            if (cam == null || !(x.HasValue || y.HasValue || z.HasValue)) return;
            if (z.HasValue) cam.SetZoom(z.Value);
            cam.SetPosition(x.HasValue ? -x.Value : cam.GetPositionX(), y.HasValue ? -y.Value : cam.GetPositionY());
            cam.SnapToTarget();
        }

        static void ApplyCamera(ViewLinkState s, Transform root) {
            if (s.position == null || s.rotation == null) return;
            var cam = Camera3D(root);
            if (cam == null) return;
            var toggle = Find<Toggle>(root, "Automatic Cam Toggle");
            if (toggle != null && toggle.isOn) toggle.isOn = false;
            cam.SetAutomaticRotation(false);
            cam.ResetTo(new Vector3(s.position[0], s.position[1], s.position[2]),
                        new Quaternion(s.rotation[0], s.rotation[1], s.rotation[2], s.rotation[3]));
        }

        static bool IsActive3DCamera(Transform root) {
            var raymarch = GpuCatalogOptions.ActiveRaymarch(root);
            return raymarch != null && raymarch.isActiveAndEnabled;
        }

        static SimpleCameraController Camera3D(Transform root) {
            var raymarch = GpuCatalogOptions.ActiveRaymarch(root);
            if (raymarch == null) return null;
            var cam = raymarch.GetComponent<SimpleCameraController>();
            return cam != null ? cam : raymarch.GetComponentInParent<SimpleCameraController>();
        }

        // ---- reading the current view ----

        // State of the visible page, or null on the welcome page.
        public static ViewLinkState Read() {
            var layout = ResponsiveLayout.Instance;
            if (layout == null) return null;
            var page = layout.ActivePage;
            if (page == YafePage.Welcome || !layout.IsPageReady(page)) return null;
            var root = layout.GetPage(page);
            var s = new ViewLinkState { page = (int)page };
            if (s.Is2D) {
                s.family = Caption(root, "Family Dropdown");
                s.algorithm = Caption(root, "Rendering Algorithm Dropdown");
                s.colormap = Caption(root, "Colormap Dropdown");
                s.palette = PaletteRuntime.LinkCodeFor(s.colormap); // null for a built-in colormap
                s.iterations = SliderValue(root, "Max Iterations Slider");
                s.threshold = SliderValue(root, "Threshold Slider");
                s.degree = SliderValue(root, "Degree Slider");
                var segmented = layout.ViewSwitchFor(page);
                var shell = YAFE.UI.Toolkit.ToolkitShell.Instance;
                s.juliaView = shell != null ? shell.JuliaShown : segmented != null && segmented.Choice == ViewChoice.Julia;
                if (page == YafePage.Cpu2D) ReadCpuViews(s); else ReadGpuViews(s);
            } else {
                s.type3D = Caption(root, "Type Dropdown");
                s.iterations = SliderValue(root, "Max Iters Slider");
                s.degree = SliderValue(root, "Degree Slider");
                var cam = Camera3D(root);
                if (cam != null) {
                    var p = cam.transform.position;
                    var q = cam.transform.rotation;
                    s.position = new[] { Round(p.x, 4), Round(p.y, 4), Round(p.z, 4) };
                    s.rotation = new[] { Round(q.x, 5), Round(q.y, 5), Round(q.z, 5), Round(q.w, 5) };
                }
            }
            return s;
        }

        static void ReadCpuViews(ViewLinkState s) {
            var m = FindFirstObjectByType<MandelbrotCPU>(FindObjectsInactive.Include);
            var j = FindFirstObjectByType<JuliaCPU>(FindObjectsInactive.Include);
            if (m != null) { s.mx = m.rp.panX; s.my = m.rp.panY; s.mz = m.rp.xmax; }
            if (j != null) { s.jx = j.rp.panX; s.jy = j.rp.panY; s.jz = j.rp.xmax; s.cr = j.reZ; s.ci = j.imZ; }
        }

        static void ReadGpuViews(ViewLinkState s) {
            var m = FindFirstObjectByType<MandelbrotGPU>(FindObjectsInactive.Include);
            var j = FindFirstObjectByType<JuliaGPU>(FindObjectsInactive.Include);
            var camM = m != null ? m.GetComponent<CameraMovementController>() : null;
            var camJ = j != null ? j.GetComponent<CameraMovementController>() : null;
            if (camM != null) { s.mx = -camM.GetPositionX(); s.my = -camM.GetPositionY(); s.mz = camM.GetZoom(); }
            if (camJ != null) { s.jx = -camJ.GetPositionX(); s.jy = -camJ.GetPositionY(); s.jz = camJ.GetZoom(); }
            if (j != null) { var seed = j.GetSeed(); s.cr = seed.x; s.ci = seed.y; }
        }

        static float Round(float v, int digits) { return (float)Math.Round(v, digits); }

        static string Caption(Transform root, string name) {
            var d = Find<TMP_Dropdown>(root, name);
            return d != null && d.value >= 0 && d.value < d.options.Count ? d.options[d.value].text : null;
        }

        static int? SliderValue(Transform root, string name) {
            var s = Find<Slider>(root, name);
            return s != null ? Mathf.RoundToInt(s.value) : (int?)null;
        }

        static T Find<T>(Transform root, string name) where T : Component {
            var t = OptionsPanelBindings.FindDeep(root, name);
            return t != null ? t.GetComponent<T>() : null;
        }

        // ---- tracking and sharing ----

        void Update() {
            if (Applying || Time.unscaledTime < nextTrack) return;
            nextTrack = Time.unscaledTime + TrackInterval;
            var state = Read();
            string hash = state != null ? ViewLink.Encode(state) : "";
            if (hash == LastHash) return;
            LastHash = hash;
            ViewLinkBridge.ReplaceHash(hash);
        }

        public string CurrentHash() {
            var state = Read();
            return state != null ? ViewLink.Encode(state) : "";
        }

        public void BeginShare() {
            ViewLinkBridge.BeginShare(CurrentHash(), ObjectName, nameof(OnShareResult));
        }

        public void FinishShare() {
            ViewLinkBridge.FinishShare(CurrentHash(), ObjectName, nameof(OnShareResult));
        }

        // "shared", "copied", "prompt" or "cancelled" (from the browser or ViewLinkBridge).
        public void OnShareResult(string result) {
            switch (result) {
                case "copied": Log("Link to this view copied to the clipboard.", "#75FF00"); break;
                case "shared": Log("Link to this view shared.", "#75FF00"); break;
                case "prompt": Log("Copy the link to this view from the dialog.", "#FFA600"); break;
            }
        }

        // The log line of the page. A page without a log line (the 3D page) shows the message in its readout chip.
        static void Log(string message, string color) {
            var layout = ResponsiveLayout.Instance;
            if (layout != null && layout.Notify(message, color)) return;
            try { LogsController.UpdateLogs(new[] { message }, color); }
            catch (Exception) { Debug.Log("[ViewLink] " + message + " (this page has no log line)"); }
        }
    }
}
