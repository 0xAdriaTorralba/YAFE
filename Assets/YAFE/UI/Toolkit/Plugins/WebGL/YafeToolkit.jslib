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
  },

  // Wheel events on the canvas for the 2D views of the shell ([43] task D). The first call starts to listen; then
  // each call returns the deltaY sum since the last call in pixels and resets it: kind 0 = wheel and trackpad scroll,
  // kind 1 = trackpad pinch (ctrlKey; each event limited to +-50 px). A ctrl+wheel does not zoom the page. Events
  // that nobody took for 1.5 s (no 2D view on screen) are dropped, so they do not zoom a view later.
  YAFE_TK_WheelTake: function (kind) {
    var st = window.__yafeTkWheel;
    if (!st) {
      st = window.__yafeTkWheel = { scroll: 0, pinch: 0, lastTake: 0 };
      window.addEventListener('wheel', function (e) {
        var canvas = Module['canvas'];
        if (canvas && e.target !== canvas) return;
        var d = e.deltaY || 0;
        if (e.deltaMode === 1) d *= 40; else if (e.deltaMode === 2) d *= 800;
        if (e.ctrlKey) {
          st.pinch += Math.max(-50, Math.min(50, d));
          if (e.cancelable) e.preventDefault();
        } else {
          st.scroll += d;
        }
      }, { capture: true, passive: false });
    }
    var now = (typeof performance !== 'undefined') ? performance.now() : Date.now();
    if (now - st.lastTake > 1500) { st.scroll = 0; st.pinch = 0; }
    st.lastTake = now;
    var v;
    if (kind === 1) { v = st.pinch; st.pinch = 0; } else { v = st.scroll; st.scroll = 0; }
    return v;
  }
};
mergeInto(LibraryManager.library, YafeToolkitLib);
