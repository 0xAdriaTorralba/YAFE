// Browser helpers of the UI Toolkit shell ([43] phase 2b).
var YafeToolkitLib = {

  // 1 when the page has a touch screen (navigator.maxTouchPoints or touch events), else 0. The shell picks the touch
  // or pointer sizes with it; Input.touchSupported can be true in a desktop browser without a touch screen.
  YAFE_TK_HasTouch: function () {
    try {
      if ((navigator.maxTouchPoints || 0) > 0) return 1;
      if ('ontouchstart' in window) return 1;
    } catch (e) {}
    return 0;
  }
};
mergeInto(LibraryManager.library, YafeToolkitLib);
