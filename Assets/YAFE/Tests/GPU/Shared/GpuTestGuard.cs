using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;

namespace YAFE.GPU.TestShared {

    /// Shared guard for tests that render on the GPU (Graphics.Blit, Camera.Render, ReadPixels).
    /// With -nographics Unity has no graphics device (GraphicsDeviceType.Null): such tests are
    /// reported as Ignored instead of failing. Tests that only build materials or read catalogs run anyway.
    public static class GpuTestGuard {

        public static bool HasGraphicsDevice {
            get { return SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null; }
        }

        public static void RequireGraphicsDevice() {
            if (!HasGraphicsDevice) {
                Assert.Ignore("No graphics device (-nographics): this test renders on the GPU.");
            }
        }
    }
}
