// Interface helpers of the YAFE UI.
var YAFEUILib = {

  // Canvas pixels per CSS pixel (the page caps devicePixelRatio at 2). ResponsiveCanvas converts points with it.
  YAFE_UI_PixelRatio: function () {
    try {
      var c = Module['canvas'];
      if (c && c.clientWidth > 0 && c.width > 0) return c.width / c.clientWidth;
    } catch (e) {}
    return window.devicePixelRatio || 1;
  }
};

mergeInto(LibraryManager.library, YAFEUILib);
