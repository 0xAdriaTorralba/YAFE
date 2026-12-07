using System;
using System.Collections;

namespace YAFE.Export {

    /// Renders one export image, tile by tile, into an RGB24 buffer (Width * Height * 3 bytes, bottom row first).
    /// Render is a coroutine body: it yields between tiles so the app keeps drawing frames. Only one tile (plus the
    /// image buffer) is in memory at a time, whatever the export size.
    public interface ITiledRenderer : IDisposable {
        int Width { get; }
        int Height { get; }

        /// Short description for the logs ("GPU, 40 tiles of up to 1024x1024").
        string Description { get; }

        /// 0..1.
        float Progress { get; }

        /// Null while all is well; otherwise why the render stopped.
        string Error { get; }

        IEnumerator Render(byte[] rgb);
    }
}
