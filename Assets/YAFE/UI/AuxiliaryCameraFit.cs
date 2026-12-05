using UnityEngine;

namespace YAFE.UI {

    // The 2D export cameras ("... Auxiliar Renderer") render a quad that sits under the Canvas. A camera ignores its
    // transform scale, so a fixed orthographic size only frames the quad for one canvas scale. With the responsive
    // Screen Space Camera canvas the scale changes with the screen, so this fits the camera to the quad's world size
    // (and the clip planes to its distance) before every render.
    [RequireComponent(typeof(Camera))]
    public class AuxiliaryCameraFit : MonoBehaviour {

        public Transform quad;
        private Camera cam;

        // Adds the fit to every camera that renders into a texture under the given root, paired with the quad
        // (MeshRenderer) under the same parent.
        public static int AttachAll(Transform root) {
            if (root == null) return 0;
            int n = 0;
            foreach (var c in root.GetComponentsInChildren<Camera>(true)) {
                if (c.targetTexture == null || c.transform.parent == null) continue;
                var renderer = c.transform.parent.GetComponentInChildren<MeshRenderer>(true);
                if (renderer == null) continue;
                var fit = c.GetComponent<AuxiliaryCameraFit>();
                if (fit == null) fit = c.gameObject.AddComponent<AuxiliaryCameraFit>();
                fit.quad = renderer.transform;
                n++;
            }
            return n;
        }

        void Awake() { cam = GetComponent<Camera>(); }

        void OnPreCull() { Fit(); }
        void LateUpdate() { Fit(); }

        public void Fit() {
            if (cam == null || quad == null || !cam.orthographic) return;
            // Unity quad: 1 x 1 in local units.
            float half = Mathf.Abs(quad.lossyScale.y) * 0.5f;
            if (half <= 0f) return;
            cam.orthographicSize = half;
            float d = Vector3.Dot(quad.position - cam.transform.position, cam.transform.forward);
            if (d > 0f) {
                cam.nearClipPlane = d * 0.5f;
                cam.farClipPlane = d * 2f;
            }
        }
    }
}
