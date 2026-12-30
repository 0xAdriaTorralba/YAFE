using System;
using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;
using YAFE.Numerics;
using YAFE.Localization;

namespace YAFE.UI {

    // Shared-view links (#v=1&t=...; format in ViewLink).
    //  - At start, a valid link in the URL hash selects its tab and restores its options and views. It wins over the
    //    saved tab and options of RememberSettings.
    //  - While the user explores, the hash follows the visible view (history.replaceState, at most twice a second),
    //    so the address bar always holds a link to the current view.
    //  - A link pasted into the address bar of the open page is applied at once (hashchange).
    //  - "Copy link to this view" in the options panel shares or copies the link.
    // The options are set in the option model of the page (PageOptions), the same way the options panel sets them, so
    // the page and the panel stay in step. RememberSettings does not save the tab and the options of a shared link: they
    // are not a choice of the user (SettingFromLink, IsLinkTab).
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

        // True while a shared link sets the options of its page. False for a bookmark or a place of the gallery: the user
        // chose those in the app.
        public static bool SettingFromLink { get; private set; }

        // The page of the shared link that is applied now; null for a bookmark or a gallery place, and when it is done.
        YafePage? sharedPage;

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
            if (PageSwitcher.Find() == null) return; // only the app scene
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
                sharedPage = (YafePage)link.page;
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

        // True when the page is shown because of the shared link that is applied now: its own page, or the welcome page
        // before it at start.
        public static bool IsLinkTab(YafePage page) {
            return Instance != null && Instance.sharedPage.HasValue && (page == Instance.sharedPage.Value || page == YafePage.Welcome);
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
            sharedPage = openedMessage == null ? page : (YafePage?)null;
            // Wait a few frames after the scene start, then select the page of the link.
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
                    sharedPage = null;
                    yield break;
                }
                yield return null;
                layout = ResponsiveLayout.Instance;
            }
            // The page of a bookmark or of a place of the gallery is the page of the next start. A page change saves
            // it (RememberSettings.LateUpdate); there is no page change when a shared link shows that page already
            // (local issue 60). With a page change, the first of the two saves the page; the other then has nothing to save.
            if (!sharedPage.HasValue) RememberSettings.RememberPage(page);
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
            // A custom palette of the link: the colormap list gets it as a temporary palette. Without a usable palette
            // the colormap of the page does not change (see PaletteRuntime).
            string paletteNote = null;
            try {
                paletteNote = PaletteRuntime.PrepareLink(link);
            } catch (Exception e) { ok = false; Debug.LogWarning("[ViewLink] palette: " + e); }
            try {
                SetOptions(() => ApplyChoices(link, root));
                // A bookmark or a place of the gallery is a choice of the user, a shared link is not.
                if (!sharedPage.HasValue) RememberOpenedColormap(page, link, root);
            } catch (Exception e) { ok = false; Debug.LogWarning("[ViewLink] options: " + e); }
            yield return null;
            try {
                SetOptions(() => ApplyNumbers(link, root));
                if (!sharedPage.HasValue) RememberOpenedIterations(page, link, root);
            } catch (Exception e) { ok = false; Debug.LogWarning("[ViewLink] numbers: " + e); }
            yield return null;
            try {
                if (page == YafePage.Cpu2D) ApplyCpuViews(link);
                else if (page == YafePage.Gpu2D) ApplyGpuViews(link);
                else ApplyCamera(link, root);
                if (link.Is2D) {
                    var shell = YAFE.UI.Toolkit.ToolkitShell.Instance;
                    if (shell != null) shell.ApplyLinkView(link.juliaView);
                }
            } catch (Exception e) { ok = false; Debug.LogWarning("[ViewLink] views: " + e); }

            yield return null;
            LastHash = ViewLink.Encode(Read()) ?? "";
            ViewLinkBridge.ReplaceHash(LastHash);
            Applying = false;
            sharedPage = null;
            AppliedCount++;
            Debug.Log("[ViewLink] applied link for " + page + (ok ? "" : " (with errors)") + ": " + LastHash);
            string opened = openedMessage ?? Loc.T("Opened the shared view.");
            openedMessage = null;
            string message = ok ? opened : Loc.T("{0} (some values were not applied).", opened.TrimEnd('.'));
            if (!string.IsNullOrEmpty(paletteNote)) message += " " + paletteNote;
            Log(message, ok ? "#75FF00" : "#FFA600");
        }

        void SetOptions(Action set) {
            SettingFromLink = sharedPage.HasValue;
            try { set(); } finally { SettingFromLink = false; }
        }

        static void SelectTab(int tab) {
            if (tab >= 1 && tab <= 3) PageSwitcher.SelectPage((YafePage)tab);
        }

        static void ApplyChoices(ViewLinkState s, Transform root) {
            if (s.Is2D) {
                var o = PageOptions.For2D(root);
                if (o == null) return;
                Choose(o.Family, "family", s.family);
                Choose(o.Algorithm, "algorithm", s.algorithm);
                Choose(o.Colormap, "colormap", s.colormap);
            } else {
                var o = PageOptions.For3D(root);
                if (o != null) Choose(o.Type, "type", s.type3D);
            }
        }

        // The colormap of an opened bookmark or place becomes the setting of the page through the change event of
        // the choice. There is no event when the page shows that colormap already, as the colormap of a shared link
        // (local issue 57): then this saves it. A colormap that the page does not have is not saved.
        static void RememberOpenedColormap(YafePage page, ViewLinkState s, Transform root) {
            if (!s.Is2D || string.IsNullOrEmpty(s.colormap)) return;
            var o = PageOptions.For2D(root);
            if (o == null || !string.Equals(o.Colormap.Selected, s.colormap, StringComparison.Ordinal)) return;
            RememberSettings.RememberColormap(page, o.Colormap.Selected);
        }

        static void Choose(ChoiceParameter p, string what, string name) {
            if (string.IsNullOrEmpty(name)) return;
            if (!p.Select(name)) Debug.LogWarning("[ViewLink] no " + what + " '" + name + "' on this page");
        }

        static void ApplyNumbers(ViewLinkState s, Transform root) {
            if (s.Is2D) {
                var o = PageOptions.For2D(root);
                if (o != null) SetNumbers((o.Iterations, s.iterations), (o.Threshold, s.threshold), (o.Degree, s.degree));
            } else {
                var o = PageOptions.For3D(root);
                if (o != null) SetNumbers((o.Iterations, s.iterations), (o.Power, s.degree));
            }
        }

        // The same for the iterations of an opened bookmark or place (local issue 60): the change event saves them,
        // and there is no event when the page shows that count already, as the count of a shared link. The page has
        // the count of the bookmark now, in the range of the page.
        static void RememberOpenedIterations(YafePage page, ViewLinkState s, Transform root) {
            if (!s.iterations.HasValue) return;
            NumberParameter iterations = s.Is2D ? PageOptions.For2D(root)?.Iterations : PageOptions.For3D(root)?.Iterations;
            if (iterations != null) RememberSettings.RememberIterations(page, iterations.Value);
        }

        // One release after all changes: the CPU page draws its views again on a release, and once is enough.
        static void SetNumbers(params (NumberParameter parameter, int? value)[] numbers) {
            NumberParameter changed = null;
            foreach (var n in numbers) {
                if (n.value.HasValue && n.parameter.Set(n.value.Value)) changed = n.parameter;
            }
            changed?.Release();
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
            SetGpuWindow(camM, s.mx, s.my, s.mz, s.mxDeep, s.myDeep);
            SetGpuWindow(camJ, s.jx, s.jy, s.jz, s.jxDeep, s.jyDeep);
        }

        // The GPU shader subtracts the camera position: the view centre is -position.
        // deepX, deepY: the centre with all its digits, when the link has them (a deep view).
        static void SetGpuWindow(CameraMovementController cam, double? x, double? y, double? z, DeepNumber deepX, DeepNumber deepY) {
            if (cam == null || !(x.HasValue || y.HasValue || z.HasValue)) return;
            if (z.HasValue) cam.SetZoom(z.Value);
            // A deep view (the camera has an origin) keeps the digits of a part of the centre that the link does
            // not have ("mz" only, or "mx" without "my"). SetZoom only stores the size, so this is the origin of
            // before the link. A link that makes the view wide takes this branch too: SnapToTarget then gives the
            // view without an origin, at the centre rounded to a double.
            bool keepsDeepPart = (!x.HasValue || !y.HasValue)
                                 && (!ReferenceEquals(cam.OriginX, null) || !ReferenceEquals(cam.OriginY, null));
            if (!ReferenceEquals(deepX, null) || !ReferenceEquals(deepY, null) || keepsDeepPart) {
                // A part without more digits than a double is that double; a part that is not in the link stays.
                DeepNumber cx = !ReferenceEquals(deepX, null) ? deepX : x.HasValue ? DeepNumber.FromDouble(x.Value) : cam.GetCentreX();
                DeepNumber cy = !ReferenceEquals(deepY, null) ? deepY : y.HasValue ? DeepNumber.FromDouble(y.Value) : cam.GetCentreY();
                cam.SetCentre(cx, cy);
            } else {
                cam.SetPosition(x.HasValue ? -x.Value : cam.GetPositionX(), y.HasValue ? -y.Value : cam.GetPositionY());
            }
            cam.SnapToTarget();
        }

        static void ApplyCamera(ViewLinkState s, Transform root) {
            if (s.position == null || s.rotation == null) return;
            var cam = Camera3D(root);
            if (cam == null) return;
            PageOptions.For3D(root)?.Rotation.Set(false);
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
                var o = PageOptions.For2D(root);
                if (o == null) return null;
                s.family = o.Family.Selected;
                s.algorithm = o.Algorithm.Selected;
                s.colormap = o.Colormap.Selected;
                s.palette = PaletteRuntime.LinkCodeFor(s.colormap); // null for a built-in colormap
                s.iterations = o.Iterations.Value;
                s.threshold = o.Threshold.Value;
                s.degree = o.Degree.Value;
                var shell = YAFE.UI.Toolkit.ToolkitShell.Instance;
                s.juliaView = shell != null && shell.JuliaShown;
                if (page == YafePage.Cpu2D) ReadCpuViews(s); else ReadGpuViews(s);
            } else {
                var o = PageOptions.For3D(root);
                if (o == null) return null;
                s.type3D = o.Type.Selected;
                s.iterations = o.Iterations.Value;
                s.degree = o.Power.Value;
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
            if (camM != null) {
                s.mx = -camM.GetPositionX(); s.my = -camM.GetPositionY(); s.mz = camM.GetZoom();
                // A deep view: the camera has an origin, and the link gets the centre with all its digits.
                if (!ReferenceEquals(camM.OriginX, null) || !ReferenceEquals(camM.OriginY, null)) {
                    s.mxDeep = camM.GetCentreX();
                    s.myDeep = camM.GetCentreY();
                }
            }
            if (camJ != null) {
                s.jx = -camJ.GetPositionX(); s.jy = -camJ.GetPositionY(); s.jz = camJ.GetZoom();
                if (!ReferenceEquals(camJ.OriginX, null) || !ReferenceEquals(camJ.OriginY, null)) {
                    s.jxDeep = camJ.GetCentreX();
                    s.jyDeep = camJ.GetCentreY();
                }
            }
            if (j != null) { var seed = j.GetSeed(); s.cr = seed.x; s.ci = seed.y; }
        }

        static float Round(float v, int digits) { return (float)Math.Round(v, digits); }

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
                case "copied": Log(Loc.T("Link to this view copied to the clipboard."), "#75FF00"); break;
                case "shared": Log(Loc.T("Link to this view shared."), "#75FF00"); break;
                case "prompt": Log(Loc.T("Copy the link to this view from the dialog."), "#FFA600"); break;
            }
        }

        // The message line (LogsController): the shell shows it as a toast.
        static void Log(string message, string color) {
            LogsController.UpdateLogs(new[] { message }, color);
        }
    }
}
