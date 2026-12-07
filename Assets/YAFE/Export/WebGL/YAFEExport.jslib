// Downloads for the tiled export of the WebGL build. C# side: Assets/YAFE/Export/Core/WebDownload.cs.
//
// The export finishes frames after the click, so the download starts at once from a Blob (no wait for a pointer-up,
// unlike StandaloneFileBrowser's DownloadFile). The Blob copies the bytes out of the wasm heap before the call returns.
var YAFEExportLib = {

  // Returns 1 when the download was started, 0 when the browser refused it.
  YAFE_Export_Download: function (fileNamePtr, mimeTypePtr, dataPtr, length) {
    try {
      var name = UTF8ToString(fileNamePtr);
      var mime = UTF8ToString(mimeTypePtr) || "application/octet-stream";
      var blob = new Blob([HEAPU8.subarray(dataPtr, dataPtr + length)], { type: mime });
      var url = URL.createObjectURL(blob);
      var a = document.createElement("a");
      a.href = url;
      a.download = name;
      a.style.display = "none";
      document.body.appendChild(a);
      a.click();
      document.body.removeChild(a);
      // Keep the URL alive while the browser saves the file.
      setTimeout(function () { URL.revokeObjectURL(url); }, 120000);
      return 1;
    } catch (e) {
      console.warn("[YAFE-Export] download failed: " + e);
      return 0;
    }
  },

  // Current size of the wasm heap in bytes.
  YAFE_Export_HeapBytes: function () {
    return HEAPU8.length;
  }
};

mergeInto(LibraryManager.library, YAFEExportLib);
